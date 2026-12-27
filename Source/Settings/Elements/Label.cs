using Sandbox.Graphics.GUI;
using System;
using System.Collections.Generic;
using System.Text;
using VRage.Utils;
using VRageMath;

namespace ClientPlugin.Settings.Elements
{
    // A read-only block of wrapped text in the settings dialog (no value, no interaction).
    // Attach it to a dummy get-only string property; the getter/setter are ignored. Used for
    // the intro/description paragraph at the top of the GXIMapBridge settings screen.
    internal class LabelAttribute : Attribute, IElement
    {
        public readonly string Text;
        public readonly float Height;

        public LabelAttribute(string text, float height = 0.12f)
        {
            Text = text;
            Height = height;
        }

        public List<Control> GetControls(string name, Func<object> propertyGetter, Action<object> propertySetter)
        {
            var block = new MyGuiControlMultilineText(
                size: new Vector2(0.46f, Height),
                contents: new StringBuilder(Text),
                textAlign: MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_TOP,
                textBoxAlign: MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_TOP)
            {
                BorderEnabled = false,
                CanHaveFocus = false,
            };

            return new List<Control>()
            {
                new Control(block, fillFactor: 1f, minWidth: 0.46f,
                    originAlign: MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_TOP),
            };
        }

        public List<Type> SupportedTypes { get; } = new List<Type>()
        {
            typeof(string),
        };
    }
}
