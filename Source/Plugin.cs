using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using VRage.Plugins;
using VRage.Utils;

namespace ModelPathFix
{
    // The renderer shows an empty placeholder while a model loads, then gives the real model to every object whose
    // model path is exactly the loaded one (OnReloadModels). Model paths are lowercased by the game and put back into
    // their real case by the Linux plugin, but now and then one side keeps the lowercase path. Nothing matches then,
    // and the objects stay invisible. Just before that search, this gives such objects the loaded path, so the game's
    // own code finds them and does the rest.
    //
    // That only helps when the two paths differ in case or slashes. Mods can hand over other forms (a Windows path, no
    // extension), and a patched method can be skipped for a moment while a world loads. So once a second, anything
    // still on the placeholder has its model asked for again by its own path, the same way the game asked at first.
    public class Plugin : IPlugin
    {
        private const string Render = "VRage.Render11";
        private static Pool s_instances, s_groups;
        private static int s_repaired, s_reported, s_quiet;
        private static bool s_failed;

        private class Pool
        {
            public FieldInfo Items;
            public PropertyInfo Active; // null when Items is the collection itself
            public AccessTools.FieldRef<object, string> Path;
        }

        public void Init(object gameInstance)
        {
            try
            {
                var harmony = new Harmony("ModelPathFix");
                s_instances = Hook(harmony, "MyInstanceManager", "m_instances", "MyInstance", nameof(BeforeInstances));
                s_groups = Hook(harmony, "MyStaticGroupManager", "m_registeredStaticGroups", "MyStaticGroupComponent", nameof(BeforeGroups));
                HookSweep(harmony);
                Log("loaded, version 2");
            }
            catch (Exception e)
            {
                Log("not active, the game's renderer looks different: " + e.Message);
            }
        }

        public void Update()
        {
            // One line once things have been quiet for a few seconds, instead of one per model.
            int repaired = s_repaired;
            if (repaired == s_reported) { s_quiet = 0; return; }
            if (++s_quiet < 300) return;
            Log($"corrected {repaired - s_reported} model path(s) that could have left objects invisible");
            s_reported = repaired;
            s_quiet = 0;
        }

        public void Dispose()
        {
        }

        private static Pool Hook(Harmony harmony, string manager, string items, string item, string prefix)
        {
            Type managerType = Find(manager), itemType = Find(item);
            var pool = new Pool
            {
                Items = AccessTools.Field(managerType, items) ?? throw new MissingFieldException(manager, items),
                Path = AccessTools.FieldRefAccess<object, string>(AccessTools.Field(itemType, "<ModelFilepath>k__BackingField") ?? throw new MissingFieldException(item, "ModelFilepath")),
            };
            if (!typeof(IEnumerable).IsAssignableFrom(pool.Items.FieldType))
                pool.Active = AccessTools.Property(pool.Items.FieldType, "Active") ?? throw new MissingMemberException(items, "Active");
            MethodInfo search = AccessTools.Method(managerType, "OnReloadModels") ?? throw new MissingMethodException(manager, "OnReloadModels");
            harmony.Patch(search, prefix: new HarmonyMethod(typeof(Plugin), prefix));
            return pool;
        }

        // ---- the sweep: runs on the render thread, just before the game hands out newly loaded models ----

        private const string Token = "ModelPathFix\n"; // no real path looks like this
        private static FieldInfo s_models, s_unloading, s_groupDummy;
        private static PropertyInfo s_instanceDummy;
        private static MethodInfo s_getModel, s_isDummy, s_reloadInstances, s_reloadGroups;
        private static object s_instanceManager, s_groupManager;
        private static FieldInfo s_entryPath, s_entryModel;
        private static long s_nextSweep;
        private static readonly Dictionary<string, int> s_waiting = new Dictionary<string, int>(); // path -> sweeps seen
        private static readonly List<string> s_gone = new List<string>();

        private static void HookSweep(Harmony harmony)
        {
            Type factory = Find("MyModelFactory"), entry = AccessTools.Inner(factory, "ModelData") ?? throw new TypeLoadException("ModelData");
            s_models = Field(factory, "m_models");
            s_unloading = Field(factory, "m_skipOutstandingTasks");
            s_entryPath = Field(entry, "FilePath");
            s_entryModel = Field(entry, "Model");
            s_getModel = Method(factory, "GetOrCreateModels");
            s_isDummy = Method(factory, "IsDummyModel");
            s_reloadInstances = Method(Find("MyInstanceManager"), "OnReloadModels");
            s_reloadGroups = Method(Find("MyStaticGroupManager"), "OnReloadModels");
            s_instanceDummy = AccessTools.Property(Find("MyInstance"), "IsDummyModel") ?? throw new MissingMemberException("IsDummyModel");
            s_groupDummy = Field(Find("MyStaticGroupComponent"), "m_isDummyModel");
            harmony.Patch(Method(factory, "CompleteAsyncTasks"), prefix: new HarmonyMethod(typeof(Plugin), nameof(Sweep)));
        }

        private static FieldInfo Field(Type type, string name) => AccessTools.Field(type, name) ?? throw new MissingFieldException(type.Name, name);

        private static MethodInfo Method(Type type, string name) => AccessTools.Method(type, name) ?? throw new MissingMethodException(type.Name, name);

        private static object Manager(string field)
        {
            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (assembly.GetName().Name != Render) continue;
                foreach (Type type in AccessTools.GetTypesFromAssembly(assembly))
                    if (type.Name == "MyManagers") return Field(type, field).GetValue(null);
            }
            throw new TypeLoadException("MyManagers");
        }

        private static void Sweep(object __instance)
        {
            long now = Environment.TickCount64;
            if (s_failed || now < s_nextSweep) return;
            s_nextSweep = now + 1000;
            try
            {
                // While a world unloads the game drops loads in progress; asking for a model would restart them.
                if ((bool)s_unloading.GetValue(__instance)) { s_waiting.Clear(); return; }
                s_instanceManager ??= Manager("Instances");
                s_groupManager ??= Manager("StaticGroups");

                Dictionary<string, List<object>> stuck = null;
                Collect(s_instances, s_instanceManager, item => (bool)s_instanceDummy.GetValue(item), ref stuck);
                Collect(s_groups, s_groupManager, item => (bool)s_groupDummy.GetValue(item), ref stuck);

                s_gone.Clear();
                foreach (string path in s_waiting.Keys)
                    if (stuck == null || !stuck.ContainsKey(path)) s_gone.Add(path);
                foreach (string path in s_gone) s_waiting.Remove(path);
                if (stuck == null) return;

                foreach (KeyValuePair<string, List<object>> pair in stuck)
                {
                    s_waiting.TryGetValue(pair.Key, out int seen);
                    s_waiting[pair.Key] = ++seen;
                    if (seen < 2) continue; // normal: it's still loading
                    // A model that is loaded comes straight back; one that isn't starts loading.
                    object model = s_getModel.Invoke(__instance, new object[] { pair.Key, false });
                    if (model == null || (bool)s_isDummy.Invoke(__instance, new[] { model }))
                    {
                        if (seen == 30) Log($"still waiting for the model of {pair.Value.Count} object(s): {pair.Key}");
                        continue;
                    }
                    Give(pair.Value, LoadedPath(__instance, model) ?? pair.Key, model);
                    s_waiting.Remove(pair.Key);
                    Log($"gave {pair.Value.Count} stuck object(s) their model: {pair.Key}");
                }
            }
            catch (Exception e)
            {
                s_failed = true;
                Log("stopped after an error: " + e);
            }
        }

        private static void Collect(Pool pool, object manager, Func<object, bool> dummy, ref Dictionary<string, List<object>> stuck)
        {
            object items = pool.Items.GetValue(manager);
            if (pool.Active != null) items = pool.Active.GetValue(items);
            foreach (object item in (IEnumerable)items)
            {
                if (!dummy(item)) continue;
                string path = pool.Path(item);
                if (string.IsNullOrEmpty(path)) continue;
                stuck ??= new Dictionary<string, List<object>>();
                if (!stuck.TryGetValue(path, out List<object> list)) stuck[path] = list = new List<object>();
                list.Add(item);
            }
        }

        private static string LoadedPath(object factory, object model)
        {
            foreach (object entry in ((IDictionary)s_models.GetValue(factory)).Values)
                if (ReferenceEquals(s_entryModel.GetValue(entry), model)) return (string)s_entryPath.GetValue(entry);
            return null;
        }

        // The game's own swap, for these objects only: they get a path nothing else has, and the real one afterwards.
        private static void Give(List<object> items, string path, object model)
        {
            foreach (object item in items) PathOf(item) = Token;
            try
            {
                object[] args = { Token, model, true, true };
                s_reloadInstances.Invoke(s_instanceManager, args);
                s_reloadGroups.Invoke(s_groupManager, args);
            }
            finally
            {
                foreach (object item in items)
                    if (PathOf(item) == Token) PathOf(item) = path;
            }
        }

        private static ref string PathOf(object item) => ref (item.GetType().Name == "MyInstance" ? s_instances : s_groups).Path(item);

        private static Type Find(string name)
        {
            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (assembly.GetName().Name != Render) continue;
                foreach (Type type in AccessTools.GetTypesFromAssembly(assembly))
                    if (type.Name == name && type.Namespace != null && type.Namespace.Contains("GeometryStage2")) return type;
            }
            throw new TypeLoadException(name);
        }

        private static void BeforeInstances(object __instance, string filePath, object model) => Repair(s_instances, __instance, filePath, model);

        private static void BeforeGroups(object __instance, string filePath, object model) => Repair(s_groups, __instance, filePath, model);

        private static void Repair(Pool pool, object manager, string loaded, object model)
        {
            // Without a path or a model it's a full reload, which doesn't search by path.
            if (pool == null || loaded == null || model == null || s_failed) return;
            try
            {
                object items = pool.Items.GetValue(manager);
                if (pool.Active != null) items = pool.Active.GetValue(items);
                foreach (object item in (IEnumerable)items)
                {
                    ref string path = ref pool.Path(item);
                    if (path == null || path.Length != loaded.Length || path == loaded || !Same(path, loaded)) continue;
                    path = loaded;
                    s_repaired++;
                }
            }
            catch (Exception e)
            {
                s_failed = true;
                Log("stopped after an error: " + e);
            }
        }

        // Compared from the end: the start (the game's folder) is the same for nearly all of them.
        private static bool Same(string a, string b)
        {
            for (int i = a.Length - 1; i >= 0; i--)
            {
                char x = a[i], y = b[i];
                if (x == y) continue;
                if (x == '\\') x = '/';
                if (y == '\\') y = '/';
                if (char.ToLowerInvariant(x) != char.ToLowerInvariant(y)) return false;
            }
            return true;
        }

        private static void Log(string message) => MyLog.Default.WriteLineAndConsole("ModelPathFix: " + message);
    }
}
