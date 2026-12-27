using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Sandbox.Game.Entities;
using Sandbox.Game.Gui;
using Sandbox.Game.World;
using Sandbox.Graphics;
using Sandbox.Graphics.GUI;
using Sandbox.ModAPI;
using VRage.FileSystem;
using VRage.Game.ModAPI;
using VRage.Input;
using VRage.Plugins;
using VRage.Utils;
using VRageMath;

namespace HudCoords
{
    // Live coordinates on the HUD. Ctrl+' shows or hides them, Ctrl+Shift+' copies the position as a GPS line.
    // Chat: /coords, /coords copy | alt | pos X Y | size N | reset. Everything is client-side; nothing is sent.
    public class Plugin : IPlugin
    {
        private const MyKeys Key = MyKeys.OemQuotes;
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        private static bool s_visible, s_altitude;
        private static float s_x, s_y, s_size;
        private static string s_text;
        private static int s_frame;
        private IMyUtilities _chat;

        private static string ConfigPath => Path.Combine(MyFileSystem.UserDataPath, "Storage", "HudCoords.cfg");

        public void Init(object gameInstance)
        {
            Load();
            MethodInfo draw = AccessTools.Method("Sandbox.Game.Gui.MyGuiScreenHudSpace:Draw");
            if (draw == null)
            {
                MyLog.Default.WriteLineAndConsole("HudCoords: the HUD's Draw method was not found, nothing will show");
                return;
            }
            new Harmony("HudCoords").Patch(draw, postfix: new HarmonyMethod(typeof(Plugin), nameof(AfterHudDraw)));
            MyLog.Default.WriteLineAndConsole("HudCoords: loaded");
        }

        public void Update()
        {
            IMyUtilities chat = MySession.Static != null ? MyAPIGateway.Utilities : null;
            if (chat != _chat)
            {
                if (_chat != null) _chat.MessageEntered -= OnChat;
                _chat = chat;
                if (_chat != null) _chat.MessageEntered += OnChat;
                s_text = null;
            }
            if (_chat == null) return;

            IMyInput input = MyInput.Static;
            // Only while playing: with a menu, chat or the terminal open, the keys belong to that screen.
            if (input != null && input.IsNewKeyPressed(Key) && input.IsAnyCtrlKeyPressed() && !input.IsAnyAltKeyPressed()
                && MyScreenManager.GetScreenWithFocus() is MyGuiScreenGamePlay)
            {
                if (input.IsAnyShiftKeyPressed()) Copy();
                else Toggle();
            }
            // Six times a second: readable while moving fast, and next to no work.
            if (s_visible && (s_text == null || ++s_frame % 10 == 0)) s_text = Text();
        }

        public void Dispose()
        {
            if (_chat != null) _chat.MessageEntered -= OnChat;
            _chat = null;
        }

        /// <summary>What the player controls: the character, the ship's seat, or the remote control block.</summary>
        private static Vector3D? Position()
        {
            var entity = MySession.Static?.ControlledEntity?.Entity ?? MySession.Static?.LocalCharacter;
            return entity?.PositionComp?.GetPosition();
        }

        private static string Text()
        {
            if (!(Position() is Vector3D p)) return null;
            string text = string.Format(Inv, "X: {0:N0}   Y: {1:N0}   Z: {2:N0}", p.X, p.Y, p.Z);
            if (s_altitude && MyGamePruningStructure.GetClosestPlanet(p) is MyPlanet planet)
            {
                Vector3D center = planet.PositionComp.GetPosition();
                if (Vector3D.Distance(p, center) < planet.MaximumRadius * 2.0)
                {
                    Vector3D at = p;
                    Vector3D ground = planet.GetClosestSurfacePointGlobal(ref at);
                    double height = Vector3D.Distance(p, center) - Vector3D.Distance(ground, center);
                    text += string.Format(Inv, "   Alt: {0:N0} m", height);
                }
            }
            return text;
        }

        private static void AfterHudDraw()
        {
            if (!s_visible || s_text == null || MyHud.HudState == 0 || MyHud.CutsceneHud) return;
            // A dark copy just behind keeps it readable against bright ground and clouds.
            Vector2 at = new Vector2(s_x, s_y);
            MyGuiManager.DrawString("White", s_text, at + new Vector2(0.001f, 0.0014f), s_size, Color.Black * 0.8f, MyGuiDrawAlignEnum.HORISONTAL_CENTER_AND_VERTICAL_TOP, ignoreBounds: true);
            MyGuiManager.DrawString("White", s_text, at, s_size, Color.White, MyGuiDrawAlignEnum.HORISONTAL_CENTER_AND_VERTICAL_TOP, ignoreBounds: true);
        }

        private static void Toggle()
        {
            s_visible = !s_visible;
            s_text = null;
            Save();
        }

        private static void Copy()
        {
            if (!(Position() is Vector3D p))
            {
                Say("No position to copy right now.");
                return;
            }
            string gps = string.Format(Inv, "GPS:My position:{0:0.##}:{1:0.##}:{2:0.##}:#FF75C9F1:", p.X, p.Y, p.Z);
            MyClipboardHelper.SetClipboard(gps);
            MyAPIGateway.Utilities?.ShowNotification("Position copied as a GPS", 2000);
        }

        private static void OnChat(string text, ref bool sendToOthers)
        {
            string[] parts = (text ?? "").Trim().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0 || !parts[0].Equals("/coords", StringComparison.OrdinalIgnoreCase)) return;
            sendToOthers = false;
            string what = parts.Length > 1 ? parts[1].ToLowerInvariant() : "";
            float a = 0, b = 0;
            bool one = parts.Length > 2 && Number(parts[2], out a), two = one && parts.Length > 3 && Number(parts[3], out b);
            switch (what)
            {
                case "":
                    Toggle();
                    Say(s_visible ? "Coordinates on. Ctrl+' turns them off." : "Coordinates off. Ctrl+' turns them on.");
                    return;
                case "copy":
                    Copy();
                    return;
                case "alt":
                    s_altitude = !s_altitude;
                    Say(s_altitude ? "Height above the ground is shown near planets." : "Height is hidden.");
                    break;
                case "pos" when two && a >= 0 && a <= 1 && b >= 0 && b <= 1:
                    s_x = a;
                    s_y = b;
                    break;
                case "size" when one && a >= 0.3f && a <= 3:
                    s_size = a;
                    break;
                case "reset":
                    Defaults();
                    break;
                default:
                    Say("/coords: on or off. /coords copy: copy as a GPS. /coords alt: height above the ground. /coords pos 0.5 0.08: where it is (0 0 is top left, 1 1 is bottom right). /coords size 0.8: text size (0.3 to 3). /coords reset: default place and size.");
                    return;
            }
            s_text = null;
            Save();
        }

        private static bool Number(string text, out float value) => float.TryParse(text, NumberStyles.Float, Inv, out value);

        private static void Say(string message) => MyAPIGateway.Utilities?.ShowMessage("Coordinates", message);

        private static void Defaults()
        {
            s_x = 0.5f;
            s_y = 0.08f;
            s_size = 0.8f;
        }

        private static void Load()
        {
            s_visible = true;
            Defaults();
            try
            {
                if (!File.Exists(ConfigPath)) return;
                var values = File.ReadAllLines(ConfigPath).Select(l => l.Split('=')).Where(l => l.Length == 2).GroupBy(l => l[0].Trim()).ToDictionary(g => g.Key, g => g.Last()[1].Trim());
                if (values.TryGetValue("visible", out string v)) s_visible = v == "1";
                if (values.TryGetValue("altitude", out v)) s_altitude = v == "1";
                if (values.TryGetValue("x", out v) && Number(v, out float n) && n >= 0 && n <= 1) s_x = n;
                if (values.TryGetValue("y", out v) && Number(v, out n) && n >= 0 && n <= 1) s_y = n;
                if (values.TryGetValue("size", out v) && Number(v, out n) && n >= 0.3f && n <= 3) s_size = n;
            }
            catch (Exception e)
            {
                MyLog.Default.WriteLineAndConsole("HudCoords: settings not read: " + e.Message);
            }
        }

        private static void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(ConfigPath));
                File.WriteAllText(ConfigPath, string.Format(Inv, "visible={0}\naltitude={1}\nx={2}\ny={3}\nsize={4}\n", s_visible ? 1 : 0, s_altitude ? 1 : 0, s_x, s_y, s_size));
            }
            catch (Exception e)
            {
                MyLog.Default.WriteLineAndConsole("HudCoords: settings not saved: " + e.Message);
            }
        }
    }
}
