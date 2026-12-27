using System;
using System.Collections.Generic;
using System.Globalization;
using ClientPlugin.Settings;
using ClientPlugin.Settings.Layouts;
using HarmonyLib;
using Sandbox.Game.Entities;
using Sandbox.Graphics;
using Sandbox.Graphics.GUI;
using Sandbox.ModAPI;
using VRage.Game;
using VRage.Game.ModAPI;
using VRage.Plugins;
using VRage.Utils;
using VRageMath;

namespace ClientPlugin
{
    // GX Compass — a standalone, client-side planetary compass + clock drawn straight onto the HUD.
    //
    // Original implementation (no code taken from any mod): the heading comes from a direct
    // tangent-plane projection (local up, world-north projected onto the horizon, ENU basis, one
    // atan2); ticks are placed by a true perspective term (tan(angle)/tan(fov/2)); the tick tables
    // are generated procedurally; and the clock is derived from the game's live sun vector and the
    // player's longitude. Rendering is via MyGuiManager on a Harmony HUD hook, so it needs no world
    // mod and no Text HUD API, and works on any server.
    //
    // ReSharper disable once UnusedType.Global
    public class Plugin : IPlugin, IDisposable
    {
        public const string Name = "GXCompass";
        public static Plugin Instance { get; private set; }
        private SettingsGenerator settingsGenerator;

        // Flip to -1 if the in-game compass reads mirrored (E/W swapped, or bearings count the wrong
        // way as you turn). Accounts for world handedness without touching the rest of the math.
        private const int HeadingSign = 1;

        // Approximate display aspect ratio, used to turn the camera's vertical FOV into a horizontal
        // spread. The Width setting absorbs any small mismatch on non-16:9 displays.
        private const float Aspect = 16f / 9f;

        // Set true by the settings screen while it draws, so we render a demo strip even when not
        // near a planet — lets you size/position from anywhere.
        public static bool PreviewForce;

        // Built-in blank texture, tinted by BgColor to form the backing plate. Always loadable.
        private const string BlankTexture = @"Textures\GUI\Blank.dds";

        public void Init(object gameInstance)
        {
            Instance = this;
            settingsGenerator = new SettingsGenerator();

            var harmony = new Harmony(Name);
            var target = AccessTools.Method("Sandbox.Game.Gui.MyGuiScreenHudSpace:Draw")
                         ?? AccessTools.Method("Sandbox.Game.Gui.MyGuiScreenHudBase:Draw");
            if (target != null)
            {
                harmony.Patch(target, postfix: new HarmonyMethod(AccessTools.Method(typeof(Plugin), nameof(DrawHudPostfix))));
                MyLog.Default.WriteLineAndConsole("[GXCompass] HUD draw hook installed on " + target.DeclaringType.FullName);
            }
            else
            {
                MyLog.Default.WriteLineAndConsole("[GXCompass] ERROR: no HUD Draw method found — compass will not render.");
            }
        }

        public void Dispose()
        {
            Instance = null;
        }

        // Chat commands are optional sugar on top of the F2 settings dialog. We can only subscribe
        // while a session is live (MyAPIGateway.Utilities is null on the main menu), so (un)hook here.
        private bool chatHooked;

        public void Update()
        {
            bool inSession = MyAPIGateway.Session != null && MyAPIGateway.Utilities != null;
            if (inSession && !chatHooked)
            {
                MyAPIGateway.Utilities.MessageEntered += OnMessageEntered;
                chatHooked = true;
            }
            else if (!inSession && chatHooked)
            {
                // The Utilities instance (and its subscribers) drop with the session; just allow a
                // fresh hook next session.
                chatHooked = false;
            }
        }

        // ---- chat commands (/gxc) ----------------------------------------------------------
        //
        // Mirror of the mod edition's command surface, for players who'd rather type than open F2.
        // Each case just flips a Config property, which auto-saves and is reflected in the dialog.
        private void OnMessageEntered(string text, ref bool sendToOthers)
        {
            if (string.IsNullOrEmpty(text) || !text.StartsWith("/gxc", StringComparison.OrdinalIgnoreCase))
                return;

            sendToOthers = false;
            var cfg = Config.Current;
            if (cfg == null)
                return;

            string[] a = text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (a.Length == 1) { ShowChatHelp(); return; }

            string key = a[1].ToLowerInvariant();
            string val = a.Length >= 3 ? a[2] : "";

            switch (key)
            {
                case "on":    cfg.Enabled = true; break;
                case "off":   cfg.Enabled = false; break;
                case "cam":   cfg.CameraFacing = SetOrToggle(val, cfg.CameraFacing); break;
                case "deg":   cfg.UseDegrees = SetOrToggle(val, cfg.UseDegrees); break;
                case "style":
                    switch (val.ToLowerInvariant())
                    {
                        case "letters": cfg.Style = Config.CompassStyle.Letters; break;
                        case "degrees": cfg.Style = Config.CompassStyle.Degrees; break;
                        case "mixed":   cfg.Style = Config.CompassStyle.DegreesWithLetters; break;
                        case "":        cfg.Style = (Config.CompassStyle)(((int)cfg.Style + 1) % 3); break;
                        default: ShowChatHelp(); return;
                    }
                    break;
                case "clock": cfg.ShowClock = SetOrToggle(val, cfg.ShowClock); break;
                case "24":    cfg.Use24Hour = SetOrToggle(val, cfg.Use24Hour); break;
                default: ShowChatHelp(); return;
            }

            MyAPIGateway.Utilities.ShowMessage("GX Compass",
                "compass " + (cfg.Enabled ? "on" : "off") +
                " | facing " + (cfg.CameraFacing ? "camera (chase/free-look)" : "player/vehicle") +
                " | " + StyleName(cfg.Style) +
                " | clock " + (cfg.ShowClock ? "on" : "off"));
        }

        private static void ShowChatHelp()
        {
            MyAPIGateway.Utilities.ShowMessage("GX Compass",
                "/gxc on|off | cam on|off (follow V chase / ALT free-look view) | deg on|off | style letters|degrees|mixed | clock on|off | 24 on|off  — all also in the F2 settings dialog. Blank value toggles.");
        }

        private static string StyleName(Config.CompassStyle style)
        {
            switch (style)
            {
                case Config.CompassStyle.Letters: return "letters";
                case Config.CompassStyle.DegreesWithLetters: return "degrees with N/E/S/W";
                default: return "degrees";
            }
        }

        // Blank value toggles; otherwise on/off (true/1, false/0).
        private static bool SetOrToggle(string val, bool current)
        {
            if (string.IsNullOrEmpty(val)) return !current;
            val = val.ToLowerInvariant();
            if (val == "on" || val == "true" || val == "1") return true;
            if (val == "off" || val == "false" || val == "0") return false;
            return !current;
        }

        // ---- HUD draw hook -----------------------------------------------------------------

        public static void DrawHudPostfix()
        {
            try { Draw(); }
            catch (Exception ex) { MyLog.Default.WriteLine("[GXCompass] draw EX: " + ex.Message); }
        }

        private static void Draw()
        {
            var cfg = Config.Current;
            if (cfg == null || !cfg.Enabled)
                return;

            var session = MyAPIGateway.Session;
            if (session?.Player?.Character == null || session.Camera == null)
                return;

            Vector3D playerPos = session.Player.Character.GetPosition();

            // Determine whether we're close enough to a planet for a compass, and the local "up".
            MyPlanet planet = MyGamePruningStructure.GetClosestPlanet(playerPos);
            bool nearPlanet = false;
            Vector3D up = Vector3D.Up;
            if (planet != null)
            {
                Vector3D center = planet.PositionComp.GetPosition();
                double limit = planet.AtmosphereRadius > planet.AverageRadius
                    ? planet.AtmosphereRadius
                    : planet.AverageRadius * 1.5;
                Vector3D rel = playerPos - center;
                double d2 = rel.LengthSquared();
                if (d2 > 1e-6 && d2 < limit * limit)
                {
                    nearPlanet = true;
                    up = rel / Math.Sqrt(d2);
                }
            }

            Color color = cfg.TextColor;
            float scale = cfg.TextScale;
            float baseX = cfg.PositionX;
            float baseY = cfg.PositionY;
            float width = cfg.Width;
            float fov = session.Camera.FovWithZoom;

            bool showCompass = nearPlanet || PreviewForce;
            if (showCompass)
                DrawBackground(cfg, baseX, baseY, width, scale);

            Tick[] ticks = cfg.Style == Config.CompassStyle.Letters ? LetterTicks
                : cfg.Style == Config.CompassStyle.DegreesWithLetters ? MixedTicks
                : DegreeTicks;

            if (nearPlanet)
            {
                // Player-facing (default): heading of what you're piloting (rover/ship cockpit, or your
                // character on foot) — matches the vanilla compass and ignores the view. Camera-facing:
                // follow the active view instead (V chase cam / ALT free-look). Falls back to the camera
                // if nothing is controlled.
                var controlled = session.ControlledObject;
                Vector3D forward = (cfg.CameraFacing || controlled?.Entity == null)
                    ? session.Camera.WorldMatrix.Forward
                    : controlled.Entity.WorldMatrix.Forward;

                double heading;
                if (TryHeading(up, forward, out heading))
                    DrawTicks(ticks, heading, fov, color, scale, baseX, baseY, width);
            }
            else if (PreviewForce)
            {
                DrawTicks(ticks, 0.0, fov, color, scale, baseX, baseY, width); // static sample
            }

            if (cfg.ShowClock)
                DrawClock(up, nearPlanet, cfg, color, scale, baseX, baseY);

            if (showCompass && cfg.ShowCenterMarker && !string.IsNullOrEmpty(cfg.CenterMarker))
                DrawText(cfg.CenterMarker, baseX, baseY + 0.02f, scale, color);
        }

        // ---- heading: direct tangent-plane projection --------------------------------------
        //
        // up      = radial-out unit vector at the player.
        // north   = world +Y (the planet's spin/pole axis) projected onto the local horizon.
        // east    = north x up  (East-North-Up basis).
        // heading = atan2(forward.east, forward.north): 0 at north, increasing toward east.
        private static bool TryHeading(Vector3D up, Vector3D forward, out double heading)
        {
            heading = 0.0;

            Vector3D worldNorth = new Vector3D(0, -1, 0);   // SE's north pole is world -Y
            Vector3D north = worldNorth - Vector3D.Dot(worldNorth, up) * up;
            if (north.LengthSquared() < 1e-8)
                return false;                       // at/near a pole: north is undefined
            north = Vector3D.Normalize(north);

            Vector3D east = Vector3D.Normalize(Vector3D.Cross(north, up));

            Vector3D f = forward - Vector3D.Dot(forward, up) * up;
            if (f.LengthSquared() < 1e-9)
                return false;                       // looking straight up/down
            f = Vector3D.Normalize(f);

            heading = HeadingSign * Math.Atan2(Vector3D.Dot(f, east), Vector3D.Dot(f, north));
            return true;
        }

        // Place each tick by its angle from view center, mapped linearly to screen x so spacing is
        // uniform (a readable ribbon). x = angleFromCenter / horizontalHalfFov, in -1..1 at the edges.
        private static void DrawTicks(Tick[] ticks, double heading, float fov,
            Color color, float scale, float baseX, float baseY, float width)
        {
            double halfFovH = Math.Atan(Math.Tan(fov * 0.5) * Aspect);
            if (halfFovH < 1e-4) halfFovH = 1e-4;

            foreach (Tick t in ticks)
            {
                double d = WrapPi(t.AngleRad - heading);
                double x = d / halfFovH;
                if (x < -1.05 || x > 1.05)          // outside the view
                    continue;

                float sx = baseX + (float)x * 0.5f * width;
                DrawText(t.Label, sx, baseY, scale, color);
            }
        }

        // ---- clock: derived from the live sun vector + player longitude --------------------
        //
        // Sub-solar longitude drives global time of day; the player's longitude offsets it into
        // local solar time. All from the game's current sun direction — no save/rotation math.
        private static void DrawClock(Vector3D up, bool nearPlanet, Config cfg,
            Color color, float scale, float baseX, float baseY)
        {
            Vector3 sun = Sandbox.Game.MyVisualScriptLogicProvider.GetSunDirection();
            const double twoPi = Math.PI * 2.0;

            double sunLon = Math.Atan2(sun.Z, sun.X);
            double utcH = Wrap24(12.0 - sunLon / twoPi * 24.0);

            float clockY = baseY + 0.02f;

            // Justify UTC to the left edge and Local to the right edge of the backing plate,
            // with a small inset so the text doesn't touch the plate border.
            float half = 0.5f * cfg.BgWidth * cfg.Width;
            const float inset = 0.01f;
            float leftX = baseX - half + inset;
            float rightX = baseX + half - inset;

            string utcText = "UTC " + FormatTime(utcH, cfg.Use24Hour);
            if (cfg.ShowDate)
                utcText += "  " + FormatDate(cfg.UsDateFormat);

            if (nearPlanet)
            {
                double playerLon = Math.Atan2(up.Z, up.X);
                double localH = Wrap24(utcH + playerLon / twoPi * 24.0);
                DrawText(utcText, leftX, clockY, scale, color,
                    MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_CENTER);
                DrawText("Local " + FormatTime(localH, cfg.Use24Hour), rightX, clockY, scale, color,
                    MyGuiDrawAlignEnum.HORISONTAL_RIGHT_AND_VERTICAL_CENTER);
            }
            else
            {
                DrawText(utcText, leftX, clockY, scale, color,
                    MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_CENTER);
            }
        }

        // ---- in-game survival date ---------------------------------------------------------
        //
        // NOT the PC clock. Per Survival-Date-Spec: the SE in-world calendar advances one day per
        // day/night CYCLE, and a cycle = elapsed game-time / SunRotationIntervalMinutes. GameDateTime
        // alone is play-hours (the "day 1 forever" trap), so it must be divided by the sun interval.
        // Epoch = 2081-01-01 (SE's default new-world start), so cycle 1 = 01.01.81.
        private static readonly DateTime SurvivalEpoch = new DateTime(2081, 1, 1);

        private static int DayCycle()
        {
            var s = MyAPIGateway.Session;
            if (s == null) return 1;
            DateTime gt = s.GameDateTime;
            var ss = s.SessionSettings;
            if (ss == null || !ss.EnableSunRotation || ss.SunRotationIntervalMinutes <= 0)
                return gt.DayOfYear;                    // sun rotation off -> fallback
            double elapsedMin = (gt - new DateTime(gt.Year, 1, 1)).TotalMinutes;
            return (int)(elapsedMin / ss.SunRotationIntervalMinutes) + 1;
        }

        // The survival calendar date. UK (default) = dd.MM.yy to match SE's in-world calendar;
        // US = MM.dd.yy.
        private static string FormatDate(bool us)
        {
            DateTime d = SurvivalEpoch.AddDays(DayCycle() - 1);
            return us
                ? d.ToString("MM.dd.yy", CultureInfo.InvariantCulture)
                : d.ToString("dd.MM.yy", CultureInfo.InvariantCulture);
        }

        private static string FormatTime(double hours, bool use24)
        {
            int hh = (int)hours;
            int mm = (int)((hours - hh) * 60.0);
            if (mm >= 60) mm = 59;

            if (use24)
                return hh.ToString("00") + ":" + mm.ToString("00");

            string ap = hh < 12 ? "AM" : "PM";
            int h12 = hh % 12;
            if (h12 == 0) h12 = 12;
            return h12.ToString("00") + ":" + mm.ToString("00") + " " + ap;
        }

        private static double WrapPi(double a)
        {
            while (a > Math.PI) a -= Math.PI * 2.0;
            while (a < -Math.PI) a += Math.PI * 2.0;
            return a;
        }

        private static double Wrap24(double h)
        {
            h %= 24.0;
            if (h < 0) h += 24.0;
            return h;
        }

        // ---- background plate --------------------------------------------------------------
        private static void DrawBackground(Config cfg, float baseX, float baseY, float width, float scale)
        {
            if (!cfg.ShowBackground)
                return;

            float w = cfg.BgWidth * width;
            float h = cfg.BgHeight * scale;

            MyGuiManager.DrawSpriteBatch(
                BlankTexture,
                new Vector2(baseX, baseY + cfg.BgOffsetY),
                new Vector2(w, h),
                cfg.BgColor,
                MyGuiDrawAlignEnum.HORISONTAL_CENTER_AND_VERTICAL_CENTER,
                false, true, null, 0f, 0f, true);
        }

        // One text draw in normalized (0..1) screen space. Defaults to center-justified about (x,y);
        // pass a different align to left/right-justify (the x then acts as the left/right edge).
        private static void DrawText(string text, float x, float y, float scale, Color color,
            MyGuiDrawAlignEnum align = MyGuiDrawAlignEnum.HORISONTAL_CENTER_AND_VERTICAL_CENTER)
        {
            MyGuiManager.DrawString(
                MyFontEnum.White,
                text,
                new Vector2(x, y),
                scale,
                color,
                align,
                false,
                float.MaxValue,
                true);
        }

        // ---- settings dialog (Pulsar calls OpenConfigDialog by reflection) -----------------
        // ReSharper disable once UnusedMember.Global
        public void OpenConfigDialog()
        {
            Instance.settingsGenerator.SetLayout<Simple>();
            MyGuiSandbox.AddScreen(Instance.settingsGenerator.Dialog);
        }

        public void CloseConfigDialog()
        {
            settingsGenerator?.Dialog?.CloseScreen();
        }

        // ---- procedurally-generated tick tables --------------------------------------------

        private struct Tick
        {
            public readonly double AngleRad;
            public readonly string Label;
            public Tick(double angleRad, string label) { AngleRad = angleRad; Label = label; }
        }

        private const string Dot = "•";
        private static readonly double Deg2Rad = Math.PI / 180.0;

        private static readonly Tick[] DegreeTicks = BuildDegreeTicks(false);
        private static readonly Tick[] MixedTicks = BuildDegreeTicks(true);
        private static readonly Tick[] LetterTicks = BuildLetterTicks();

        // A numeric label every 5 degrees (0 = North, 90 = East, ...).
        // cardinals: N/E/S/W in place of 0/90/180/270.
        private static Tick[] BuildDegreeTicks(bool cardinals)
        {
            var list = new List<Tick>(72);
            for (int deg = 0; deg < 360; deg += 10)
            {
                string label = deg.ToString();
                if (cardinals && deg % 90 == 0)
                    label = "NESW".Substring(deg / 90, 1);
                list.Add(new Tick(deg * Deg2Rad, label));                // number every 10°
                list.Add(new Tick((deg + 5) * Deg2Rad, Dot));            // dot filling the 5° between
            }
            return list.ToArray();
        }

        // 16-point cardinal labels every 22.5 degrees, with dot ticks every 2.5 degrees between.
        private static Tick[] BuildLetterTicks()
        {
            string[] points = { "N", "NNE", "NE", "ENE", "E", "ESE", "SE", "SSE",
                                "S", "SSW", "SW", "WSW", "W", "WNW", "NW", "NNW" };

            var list = new List<Tick>(64);
            for (int i = 0; i < points.Length; i++)
            {
                double baseA = i * 22.5;
                list.Add(new Tick(baseA * Deg2Rad, points[i]));
                for (int k = 1; k < 4; k++)          // 3 evenly-spaced dots between labels
                    list.Add(new Tick((baseA + 22.5 * k / 4.0) * Deg2Rad, Dot));
            }
            return list.ToArray();
        }
    }
}
