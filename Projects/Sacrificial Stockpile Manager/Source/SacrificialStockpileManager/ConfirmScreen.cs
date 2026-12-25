using System;
using System.Text;
using Sandbox.Graphics.GUI;
using VRage.Game;
using VRage.Utils;
using VRageMath;

namespace SacrificialStockpileManager;

/// <summary>
/// Asks before something is done. The game's own message box has one fixed size and centres its text, so a longer text
/// runs over its title and buttons. This one is as tall as its text, and scrolls when that's more than fits on screen.
/// </summary>
public class ConfirmScreen : MyGuiScreenBase
{
	private const float Width = 0.62f;

	private const float TextWidth = 0.54f;

	/// <summary>From the top edge to the text: the title and the line under it.</summary>
	private const float Header = 0.1f;

	/// <summary>From the text to the bottom edge: the buttons.</summary>
	private const float Footer = 0.12f;

	private const float MaxTextHeight = 0.6f;

	private readonly string _title;

	private readonly string _text;

	private readonly string _yes;

	private readonly Action _onYes;

	private ConfirmScreen(string title, string text, string yes, Action onYes)
		: base(new Vector2(0.5f, 0.5f), MyGuiConstants.SCREEN_BACKGROUND_COLOR, new Vector2(Width, 0.5f), isTopMostScreen: true)
	{
		_title = title;
		_text = text;
		_yes = yes;
		_onYes = onYes;
		EnabledBackgroundFade = true;
		m_closeOnEsc = true;
		// The window it was opened from stays in view behind it.
		CanHideOthers = false;
		Size = new Vector2(Width, Header + TextHeight(MakeText(0f, MaxTextHeight)) + Footer);
		RecreateControls(constructor: true);
	}

	/// <param name="yes">What the button does, as a verb: "Share", "Remove".</param>
	public static void Ask(string title, string text, string yes, Action onYes)
	{
		MyGuiSandbox.AddScreen(new ConfirmScreen(title, text, yes, onYes));
	}

	public override string GetFriendlyName()
	{
		return "SacrificialStockpileManagerConfirm";
	}

	public override void RecreateControls(bool constructor)
	{
		base.RecreateControls(constructor);
		float top = -Size.Value.Y / 2f, bottom = Size.Value.Y / 2f;
		AddCaption(_title);
		MyGuiControlSeparatorList line = new MyGuiControlSeparatorList();
		line.AddHorizontal(new Vector2(-TextWidth / 2f, top + 0.075f), TextWidth);
		Controls.Add(line);
		Controls.Add(MakeText(top + Header, Size.Value.Y - Header - Footer));
		MyGuiControlButton yes = MakeButton(-0.0125f, bottom - 0.035f, _yes, MyGuiDrawAlignEnum.HORISONTAL_RIGHT_AND_VERTICAL_BOTTOM, () =>
		{
			CloseScreen();
			_onYes();
		});
		Controls.Add(yes);
		Controls.Add(MakeButton(0.0125f, bottom - 0.035f, "Cancel", MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_BOTTOM, () => CloseScreen()));
		FocusedControl = yes;
	}

	private MyGuiControlMultilineText MakeText(float y, float height)
	{
		return new MyGuiControlMultilineText(new Vector2(0f, y), new Vector2(TextWidth, height), null, "Blue", 0.8f, MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_TOP, new StringBuilder(_text), drawScrollbarV: true, drawScrollbarH: false, MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_TOP)
		{
			OriginAlign = MyGuiDrawAlignEnum.HORISONTAL_CENTER_AND_VERTICAL_TOP
		};
	}

	private static float TextHeight(MyGuiControlMultilineText text)
	{
		// A little more than the text itself, so a scroll bar only shows when it's needed.
		return Math.Min(text.TextSize.Y + 0.01f, MaxTextHeight);
	}

	private static MyGuiControlButton MakeButton(float x, float y, string text, MyGuiDrawAlignEnum align, Action onClick)
	{
		return new MyGuiControlButton(new Vector2(x, y), MyGuiControlButtonStyleEnum.Default, null, null, align, null, new StringBuilder(text), 0.8f, MyGuiDrawAlignEnum.HORISONTAL_CENTER_AND_VERTICAL_CENTER, MyGuiControlHighlightType.WHEN_CURSOR_OVER, _ =>
		{
			try
			{
				onClick();
			}
			catch (Exception ex)
			{
				MyLog.Default.WriteLineAndConsole($"[SSM] Button '{text}': {ex}");
			}
		});
	}
}
