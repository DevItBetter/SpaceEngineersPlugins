using ClientPlugin.Settings.Elements;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using VRageMath;

namespace ClientPlugin
{
    public class Config : INotifyPropertyChanged
    {
        #region Options

        // Intro shown at the TOP of the settings dialog (read-only text).
        [Label(
            "GX Compass — client-side compass + clock\n\n" +
            "Draws its own planetary compass and clock straight onto the HUD, so it works on any " +
            "server without a world mod (and without the Text HUD API mod). Recolor the text and " +
            "move it anywhere — handy for placing it clear of a server's own compass mod.\n\n" +
            "Position is in normalized screen coords: X 0 = left, 1 = right; Y 0 = top, 1 = bottom.",
            height: 0.44f)]
        public string Info => "";

        // ---- master toggle ------------------------------------------------
        private bool enabled = true;
        [Checkbox(description: "Master on/off for the whole compass overlay.")]
        public bool Enabled
        {
            get => enabled;
            set => SetField(ref enabled, value);
        }

        // ---- color (the whole point) --------------------------------------
        private Color textColor = Color.White;
        [Color(hasAlpha: false, description: "Color of the compass text (and clock). Hex RGB, e.g. FF8800.")]
        public Color TextColor
        {
            get => textColor;
            set => SetField(ref textColor, value);
        }

        // RGB picker sliders — drive the same TextColor, with the live compass preview as the swatch.
        [System.Xml.Serialization.XmlIgnore]
        [Slider(0f, 255f, 1f, SliderAttribute.SliderType.Integer, description: "Red channel of the text color.")]
        public int TextR
        {
            get => textColor.R;
            set => TextColor = new Color((byte)value, textColor.G, textColor.B, textColor.A);
        }

        [System.Xml.Serialization.XmlIgnore]
        [Slider(0f, 255f, 1f, SliderAttribute.SliderType.Integer, description: "Green channel of the text color.")]
        public int TextG
        {
            get => textColor.G;
            set => TextColor = new Color(textColor.R, (byte)value, textColor.B, textColor.A);
        }

        [System.Xml.Serialization.XmlIgnore]
        [Slider(0f, 255f, 1f, SliderAttribute.SliderType.Integer, description: "Blue channel of the text color.")]
        public int TextB
        {
            get => textColor.B;
            set => TextColor = new Color(textColor.R, textColor.G, (byte)value, textColor.A);
        }

        // ---- position -----------------------------------------------------
        private float positionX = 0.5f;
        [Slider(0f, 1f, 0.005f, SliderAttribute.SliderType.Float, description: "Horizontal center of the compass. 0.5 = middle of screen.")]
        public float PositionX
        {
            get => positionX;
            set => SetField(ref positionX, value);
        }

        private float positionY = 0.05f;
        [Slider(0f, 1f, 0.005f, SliderAttribute.SliderType.Float, description: "Vertical position of the compass. Small = near the top.")]
        public float PositionY
        {
            get => positionY;
            set => SetField(ref positionY, value);
        }

        // ---- size / spread ------------------------------------------------
        private float width = 1.0f;
        [Slider(0.2f, 2f, 0.01f, SliderAttribute.SliderType.Float, description: "How wide the compass strip spreads across the screen.")]
        public float Width
        {
            get => width;
            set => SetField(ref width, value);
        }

        private float textScale = 1.0f;
        [Slider(0.4f, 2.5f, 0.01f, SliderAttribute.SliderType.Float, description: "Text size of the compass labels and clock.")]
        public float TextScale
        {
            get => textScale;
            set => SetField(ref textScale, value);
        }

        // ---- background plate ---------------------------------------------
        private bool showBackground = true;
        [Checkbox(description: "Draw the backing image behind the compass so the text stays readable.")]
        public bool ShowBackground
        {
            get => showBackground;
            set => SetField(ref showBackground, value);
        }

        private float bgWidth = 1.4f;
        [Slider(0.2f, 3f, 0.01f, SliderAttribute.SliderType.Float, description: "Width of the backing plate (relative to the compass).")]
        public float BgWidth
        {
            get => bgWidth;
            set => SetField(ref bgWidth, value);
        }

        private float bgHeight = 0.06f;
        [Slider(0.01f, 0.2f, 0.005f, SliderAttribute.SliderType.Float, description: "Height of the backing plate.")]
        public float BgHeight
        {
            get => bgHeight;
            set => SetField(ref bgHeight, value);
        }

        private float bgOffsetY = 0.012f;
        [Slider(-0.1f, 0.2f, 0.002f, SliderAttribute.SliderType.Float, description: "Vertical offset of the plate from the compass. Increase to drop it down over the clock line.")]
        public float BgOffsetY
        {
            get => bgOffsetY;
            set => SetField(ref bgOffsetY, value);
        }

        private Color bgColor = new Color(20, 20, 20, 200);
        [Color(hasAlpha: true, description: "Backing plate tint + opacity. Hex RGBA (8 digits), e.g. 212121FF solid dark, 21212180 half-transparent.")]
        public Color BgColor
        {
            get => bgColor;
            set => SetField(ref bgColor, value);
        }

        // ---- modes --------------------------------------------------------
        public enum CompassStyle
        {
            Letters,
            Degrees,
            DegreesWithLetters,
        }

        private CompassStyle style = CompassStyle.DegreesWithLetters;
        [Dropdown(description: "Letters = N/NE/E... Degrees = 0/90/180/270. Degrees With Letters = degrees, with N/E/S/W in place of 0/90/180/270.")]
        public CompassStyle Style
        {
            get => style;
            set => SetField(ref style, value);
        }

        // Older config files saved only this on/off setting; reading it maps onto Style
        // (off = Letters). Newer files save both, and they always agree, so load order does not matter.
        public bool UseDegrees
        {
            get => style != CompassStyle.Letters;
            set
            {
                if (!value) Style = CompassStyle.Letters;
                else if (style == CompassStyle.Letters) Style = CompassStyle.Degrees;
            }
        }

        private bool cameraFacing = false;
        [Checkbox(description: "On = the compass follows your view camera (V third-person chase cam + ALT free-look). Off = it tracks your body/vehicle and ignores the view. Suggested by Shadowpheonix.")]
        public bool CameraFacing
        {
            get => cameraFacing;
            set => SetField(ref cameraFacing, value);
        }

        private bool showClock = true;
        [Checkbox(description: "Show the UTC + Local clock under the compass.")]
        public bool ShowClock
        {
            get => showClock;
            set => SetField(ref showClock, value);
        }

        private bool showCenterMarker = true;
        [Checkbox(description: "Show a marker at the compass center (between the UTC and Local times).")]
        public bool ShowCenterMarker
        {
            get => showCenterMarker;
            set => SetField(ref showCenterMarker, value);
        }

        private string centerMarker = "|";
        [Textbox(description: "The character(s) drawn at the compass center. E.g. | or ^ or +.")]
        public string CenterMarker
        {
            get => centerMarker;
            set => SetField(ref centerMarker, value);
        }

        private bool use24Hour = false;
        [Checkbox(description: "On = 24-hour clock (13:05). Off = 12-hour (01:05 PM).")]
        public bool Use24Hour
        {
            get => use24Hour;
            set => SetField(ref use24Hour, value);
        }

        private bool showDate = true;
        [Checkbox(description: "Show the in-game survival date (advances one day per day/night cycle) next to the UTC time.")]
        public bool ShowDate
        {
            get => showDate;
            set => SetField(ref showDate, value);
        }

        private bool usDateFormat = false;
        [Checkbox(description: "On = US date order MM.DD.YY. Off = UK/European order DD.MM.YY (matches SE's in-world calendar).")]
        public bool UsDateFormat
        {
            get => usDateFormat;
            set => SetField(ref usDateFormat, value);
        }

        // OK button at the BOTTOM (methods render after properties). Changes are already saved
        // live and again on close.
        [Button("OK", description: "Close the settings. Your changes are saved automatically.")]
        public static void Ok()
        {
            Plugin.Instance?.CloseConfigDialog();
        }

        #endregion

        #region User interface

        public readonly string Title = "GXCompass";

        #endregion

        #region Property change notification boilerplate

        public static readonly Config Default = new Config();
        public static readonly Config Current = Settings.ConfigStorage.Load();

        public event PropertyChangedEventHandler PropertyChanged;

        protected virtual void OnPropertyChanged(string propertyName)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
            // Persist on every change so edits survive even if the game is killed.
            try { Settings.ConfigStorage.Save(this); } catch { }
        }

        private bool SetField<T>(ref T field, T value, [CallerMemberName] string propertyName = null)
        {
            if (EqualityComparer<T>.Default.Equals(field, value)) return false;
            field = value;
            OnPropertyChanged(propertyName);
            return true;
        }

        #endregion
    }
}
