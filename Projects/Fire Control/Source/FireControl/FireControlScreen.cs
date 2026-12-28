using System;
using System.Collections.Generic;
using System.Text;
using Sandbox.Graphics.GUI;
using Sandbox.ModAPI;
using TimShared;
using VRage.Game;
using VRage.Input;
using VRage.Utils;
using VRageMath;

namespace FireControl;

/// <summary>
/// The Fire Control window: one row per stick action with its button and Bind / Clear, the HUD line switch, the
/// joysticks the game is using, and what's selected on the ship you're in. Help explains it all.
/// </summary>
public class FireControlScreen : MyGuiScreenBase
{
	private static readonly MyJoystickButtonsEnum[] Buttons = BuildButtons();

	private readonly List<MyGuiControlBase> _mainControls = new List<MyGuiControlBase>();

	private readonly List<MyGuiControlBase> _helpControls = new List<MyGuiControlBase>();

	private readonly MyGuiControlLabel[] _bindLabels = new MyGuiControlLabel[Settings.Actions.Length];

	private MyGuiControlLabel _status;

	private MyGuiControlLabel _selection;

	private StickAction? _capturing;

	public FireControlScreen()
		: base(new Vector2(0.5f, 0.5f), MyGuiConstants.SCREEN_BACKGROUND_COLOR, new Vector2(0.7f, 0.72f))
	{
		EnabledBackgroundFade = true;
		m_closeOnEsc = true;
		CanHideOthers = true;
		RecreateControls(constructor: true);
	}

	public override string GetFriendlyName()
	{
		return "FireControlScreen";
	}

	private static MyJoystickButtonsEnum[] BuildButtons()
	{
		List<MyJoystickButtonsEnum> list = new List<MyJoystickButtonsEnum>();
		foreach (MyJoystickButtonsEnum b in Enum.GetValues(typeof(MyJoystickButtonsEnum)))
		{
			if (b != MyJoystickButtonsEnum.None)
			{
				list.Add(b);
			}
		}
		return list.ToArray();
	}

	public override void RecreateControls(bool constructor)
	{
		base.RecreateControls(constructor);
		PluginSwitcher.AddSwitcher(this, AddCaption("Fire Control"));
		_mainControls.Clear();
		_helpControls.Clear();

		float top = -0.25f;
		const float rowHeight = 0.05f;
		AddMain(new MyGuiControlLabel(new Vector2(-0.31f, top - 0.04f), null, "Stick action", null, 0.8f, "Blue", MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_CENTER));
		AddMain(new MyGuiControlLabel(new Vector2(-0.07f, top - 0.04f), null, "Button", null, 0.8f, "Blue", MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_CENTER));
		for (int i = 0; i < Settings.Actions.Length; i++)
		{
			StickAction action = Settings.Actions[i];
			float y = top + 0.01f + i * rowHeight;
			AddMain(new MyGuiControlLabel(new Vector2(-0.31f, y), null, Settings.Label(action), null, 0.8f, "White", MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_CENTER));
			_bindLabels[i] = new MyGuiControlLabel(new Vector2(-0.07f, y), null, "", null, 0.8f, "White", MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_CENTER);
			AddMain(_bindLabels[i]);
			AddButton(0.17f, y, 0.1f, "Bind", () => StartCapture(action)).SetToolTip("Click, then press the stick button or hat direction for this action. Click Bind again to cancel.");
			AddButton(0.27f, y, 0.08f, "Clear", () =>
			{
				Settings.Set(action, default);
				StopCapture();
			});
		}

		float below = top + Settings.Actions.Length * rowHeight + 0.02f;
		MyGuiControlCheckbox hud = new MyGuiControlCheckbox(new Vector2(-0.31f, below), null, null, Settings.Hud, MyGuiControlCheckboxStyleEnum.Default, MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_CENTER);
		hud.IsCheckedChanged = box =>
		{
			Settings.Hud = box.IsChecked;
			Settings.Save();
		};
		hud.SetToolTip("Shows a line at the top of the screen while seated: the selected group or gun and whether it's firing. Also /fc hud.");
		AddMain(hud);
		AddMain(new MyGuiControlLabel(new Vector2(-0.27f, below), null, "Show the HUD line while seated", null, 0.8f, "White", MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_CENTER));

		_status = new MyGuiControlLabel(new Vector2(-0.31f, below + 0.05f), null, "", null, 0.75f, "Blue", MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_CENTER);
		AddMain(_status);
		_selection = new MyGuiControlLabel(new Vector2(-0.31f, below + 0.09f), null, "", null, 0.75f, "Blue", MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_CENTER);
		AddMain(_selection);

		// Help / Back share the bottom-right spot, like the other plugins. Esc closes the window.
		AddButton(0.24f, 0.3f, 0.14f, "Help", () => SetHelp(true));
		MyGuiControlMultilineText help = new MyGuiControlMultilineText(new Vector2(0f, -0.28f), new Vector2(0.62f, 0.53f), null, "Blue", 0.8f, MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_TOP, null, drawScrollbarV: true, drawScrollbarH: false, MyGuiDrawAlignEnum.HORISONTAL_CENTER_AND_VERTICAL_TOP)
		{
			OriginAlign = MyGuiDrawAlignEnum.HORISONTAL_CENTER_AND_VERTICAL_TOP,
			Visible = false
		};
		help.AppendText(HelpText);
		Controls.Add(help);
		_helpControls.Add(help);
		MyGuiControlButton back = AddButton(0.24f, 0.3f, 0.14f, "Back", () => SetHelp(false));
		back.Visible = false;
		_mainControls.Remove(back);
		_helpControls.Add(back);

		RefreshTexts();
	}

	private void AddMain(MyGuiControlBase control)
	{
		Controls.Add(control);
		_mainControls.Add(control);
	}

	private MyGuiControlButton AddButton(float x, float y, float width, string text, Action onClick)
	{
		MyGuiControlButton button = new MyGuiControlButton(new Vector2(x, y), MyGuiControlButtonStyleEnum.Small, new Vector2(width, 0.04f), null, MyGuiDrawAlignEnum.HORISONTAL_CENTER_AND_VERTICAL_CENTER, null, new StringBuilder(text), 0.8f, MyGuiDrawAlignEnum.HORISONTAL_CENTER_AND_VERTICAL_CENTER, MyGuiControlHighlightType.WHEN_CURSOR_OVER, (MyGuiControlButton _) => onClick());
		AddMain(button);
		return button;
	}

	private void SetHelp(bool show)
	{
		StopCapture();
		foreach (MyGuiControlBase control in _mainControls)
		{
			control.Visible = !show;
		}
		foreach (MyGuiControlBase control in _helpControls)
		{
			control.Visible = show;
		}
	}

	private void StartCapture(StickAction action)
	{
		if (_capturing == action)
		{
			StopCapture();
			return;
		}
		_capturing = action;
		FireControlSession.Capturing = true;
		RefreshTexts();
	}

	private void StopCapture()
	{
		_capturing = null;
		FireControlSession.Capturing = false;
		RefreshTexts();
	}

	public override bool Update(bool hasFocus)
	{
		if (_capturing.HasValue)
		{
			VRage.ModAPI.IMyInput input = MyAPIGateway.Input;
			for (int device = 0; device <= 1; device++)
			{
				foreach (MyJoystickButtonsEnum b in Buttons)
				{
					if (input.IsJoystickButtonNewPressed(b, device))
					{
						Settings.Set(_capturing.Value, new StickButton { Device = device, Button = b });
						StopCapture();
						return base.Update(hasFocus);
					}
				}
			}
		}
		else if (_status != null && MyAPIGateway.Session != null && MyAPIGateway.Session.GameplayFrameCounter % 30 == 0)
		{
			RefreshTexts();
		}
		return base.Update(hasFocus);
	}

	protected override void OnClosed()
	{
		FireControlSession.Capturing = false;
		base.OnClosed();
	}

	private void RefreshTexts()
	{
		for (int i = 0; i < Settings.Actions.Length; i++)
		{
			StickAction action = Settings.Actions[i];
			bool waiting = _capturing == action;
			_bindLabels[i].Text = waiting ? "Press a stick button..." : Settings.Get(action).Text;
			_bindLabels[i].ColorMask = waiting ? new Vector4(1f, 0.85f, 0.3f, 1f) : Vector4.One;
		}
		_status.Text = Sticks();
		_selection.Text = Armory.Seat == null ? "Sit in a cockpit or control seat to see its weapon groups." : $"{Armory.Groups.Count} weapon group(s). {Armory.Status()}";
	}

	/// <summary>The joysticks the game is using (Options > Controls picks them); only those two can be bound.</summary>
	private static string Sticks()
	{
		VRage.ModAPI.IMyInput input = MyAPIGateway.Input;
		string first = input.IsJoystickConnected() ? input.JoystickInstanceName : null;
		string second = null;
		try
		{
			second = (MyInput.Static as MyVRageInput)?.JoystickInstanceNameSecondary;
		}
		catch (Exception ex)
		{
			MyLog.Default.WriteLineAndConsole($"[FireControl] Second joystick name: {ex.Message}");
		}
		if (string.IsNullOrEmpty(first) && string.IsNullOrEmpty(second))
		{
			return "No joystick in use: pick one in Options > Controls.";
		}
		return "Stick 1: " + (string.IsNullOrEmpty(first) ? "none" : first) + "    Stick 2: " + (string.IsNullOrEmpty(second) ? "none" : second);
	}

	private const string HelpText =
		"Fire Control lets you pick and fire your ship's weapon groups from joystick or HOTAS buttons while you fly. It works with the toolbar you already have and changes nothing on it.\n\n" +
		"WEAPON GROUPS\n" +
		"Make block groups in the terminal (K), as usual, for example \"Railguns\" or \"Missiles\". Every group on the ship you're seated in that holds at least one weapon you can use shows up, in name order. Only the weapons in it count; other blocks in the group are skipped. WeaponCore weapons and vanilla guns both work.\n\n" +
		"BUTTONS\n" +
		"Click Bind on a row, then press the stick button or hat direction for it. Click Bind again to cancel, Clear to unbind. One button does one thing: binding it again moves it.\n" +
		"- Next / Previous group: cycle through the weapon groups.\n" +
		"- Next / Previous gun: pick one gun of the group. In group mode the first press switches to single-gun mode on the gun shown; then it cycles.\n" +
		"- Fire (hold): fires the whole group, or the single gun, while held, and stops when you let go. Changing the selection while holding moves the fire to the new pick.\n" +
		"- Group / single gun: switches between firing the whole group and the one gun.\n\n" +
		"JOYSTICKS\n" +
		"The game reads two joysticks, the ones picked in Options > Controls (a HOTAS stick and throttle can be Stick 1 and Stick 2), with buttons 1 to 16 and one hat each. Fire Control uses the same two. A button that is also bound in the game's own Controls does both things, so use free buttons.\n\n" +
		"HUD LINE\n" +
		"While seated, a line at the top of the screen shows the group or gun selected and whether it's firing (red while firing). Turn it off here or with /fc hud; changes of selection still show for a moment.\n\n" +
		"WHAT IT DOES AND DOESN'T DO\n" +
		"Fire uses each weapon's own Shoot On / Shoot Off action, the same one a toolbar slot runs, so the server sees ordinary player fire. Fire Control never aims, picks targets or fires on its own, and fires no faster than the weapons allow. The stick does nothing while a window or chat is open, and held fire stops then. WeaponCore's own Shoot Mode on each weapon still applies.\n\n" +
		"CHAT\n" +
		"/fc opens this window. /fc hud turns the HUD line on or off.\n\n" +
		"FILES\n" +
		"FireControl_Settings.txt in the plugin's local storage holds the bindings and the HUD switch, the same in every world.";
}
