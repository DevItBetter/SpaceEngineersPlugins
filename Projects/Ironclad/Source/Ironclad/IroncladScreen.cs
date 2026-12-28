using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Sandbox.Graphics.GUI;
using Sandbox.ModAPI;
using TimShared;
using VRage.Game;
using VRage.Utils;
using VRageMath;

namespace Ironclad;

/// <summary>
/// The window: pick a local blueprint, read what would change (checked as soon as it's picked, nothing written),
/// then press Make Heavy Copy to write the copy. A Help page takes the lists' place when opened.
/// </summary>
public partial class IroncladScreen : MyGuiScreenBase
{
	private static string s_selected;

	private MyGuiControlCombobox _blueprintBox;

	private MyGuiControlLabel _summary;

	private MyGuiControlLabel _massLabel;

	private MyGuiControlLabel _status;

	private MyGuiControlTable _rows;

	private MyGuiControlTable _parts;

	private MyGuiControlButton _makeButton;

	private List<Blueprint> _blueprints = new List<Blueprint>();

	private Report _report;

	/// <summary>Counts checks, so a late result for a blueprint no longer picked is dropped.</summary>
	private int _job;

	private bool _closed;

	private readonly List<MyGuiControlBase> _mainControls = new List<MyGuiControlBase>();

	private readonly List<MyGuiControlBase> _helpControls = new List<MyGuiControlBase>();

	public IroncladScreen()
		: base(new Vector2(0.5f, 0.5f), MyGuiConstants.SCREEN_BACKGROUND_COLOR, new Vector2(0.9f, 0.86f))
	{
		EnabledBackgroundFade = true;
		m_closeOnEsc = true;
		CanHideOthers = true;
		RecreateControls(constructor: true);
	}

	public override string GetFriendlyName()
	{
		return "IroncladScreen";
	}

	protected override void OnClosed()
	{
		_closed = true;
		base.OnClosed();
	}

	public override void RecreateControls(bool constructor)
	{
		base.RecreateControls(constructor);
		MyGuiControlLabel caption = AddCaption("Ironclad");
		PluginSwitcher.AddSwitcher(this, caption);
		Personality.AddChatSetting(this, caption);
		_mainControls.Clear();
		_helpControls.Clear();

		AddLabel(-0.3f, -0.34f, "Blueprint:", _mainControls, MyGuiDrawAlignEnum.HORISONTAL_RIGHT_AND_VERTICAL_CENTER);
		_blueprintBox = new MyGuiControlCombobox(new Vector2(-0.29f, -0.34f), new Vector2(0.5f, 0.04f), originAlign: MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_CENTER, openAreaItemsCount: 15);
		_blueprintBox.SetToolTip("Your local blueprints, newest first. Picking one checks it straight away; nothing is written until you press Make Heavy Copy.");
		Add(_blueprintBox, _mainControls);
		AddButton(0.315f, -0.34f, "Refresh", FillBlueprints, _mainControls).SetToolTip("Reads the blueprint folder again.");

		_summary = AddLabel(-0.42f, -0.295f, "", _mainControls, MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_CENTER);
		_massLabel = AddLabel(-0.42f, -0.26f, "", _mainControls, MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_CENTER);

		_rows = new MyGuiControlTable
		{
			Position = new Vector2(-0.42f, -0.235f),
			Size = new Vector2(0.53f, 0.4f),
			OriginAlign = MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_TOP,
			ColumnsCount = 3,
			VisibleRowsCount = 10
		};
		_rows.SetCustomColumnWidths(new float[] { 0.44f, 0.44f, 0.12f });
		_rows.SetColumnName(0, new StringBuilder("Block"));
		_rows.SetColumnName(1, new StringBuilder("Becomes"));
		_rows.SetColumnName(2, new StringBuilder("Count"));
		_rows.SetColumnComparison(0, (a, b) => string.Compare(a.Text.ToString(), b.Text.ToString(), StringComparison.OrdinalIgnoreCase));
		_rows.SetColumnComparison(1, (a, b) => string.Compare(a.Text.ToString(), b.Text.ToString(), StringComparison.OrdinalIgnoreCase));
		_rows.SetColumnComparison(2, (a, b) => ((int)a.UserData).CompareTo((int)b.UserData));
		Add(_rows, _mainControls);

		_parts = new MyGuiControlTable
		{
			Position = new Vector2(0.125f, -0.235f),
			Size = new Vector2(0.295f, 0.4f),
			OriginAlign = MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_TOP,
			ColumnsCount = 2,
			VisibleRowsCount = 10
		};
		_parts.SetCustomColumnWidths(new float[] { 0.65f, 0.35f });
		_parts.SetColumnName(0, new StringBuilder("Part"));
		_parts.SetColumnName(1, new StringBuilder("Extra"));
		_parts.SetToolTip("How many more parts the heavy copy takes to build than the original (a minus means fewer).");
		Add(_parts, _mainControls);

		_status = AddLabel(-0.42f, 0.2f, "", _mainControls, MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_CENTER);

		_makeButton = AddButton(-0.315f, 0.255f, "Make Heavy Copy", MakeCopy, _mainControls);
		_makeButton.SetToolTip("Writes the heavy copy as a new local blueprint, \"<name> (heavy)\". The original is never changed.");
		AddButton(-0.1f, 0.255f, "Check Again", Check, _mainControls).SetToolTip("Reads the blueprint again. Checking never writes anything.");
		AddButton(0.315f, 0.375f, "Help", () => ShowPage(_helpControls), _mainControls);

		CreateHelp();
		ShowPage(_mainControls);
		FillBlueprints();
	}

	// ---------------------------------------------------------------- blueprints

	private Blueprint Selected => _blueprints.FirstOrDefault(b => b.Name == s_selected);

	private void FillBlueprints()
	{
		_blueprints = HeavyCopy.List();
		_blueprintBox.ItemSelected -= OnBlueprintPicked;
		_blueprintBox.ClearItems();
		for (int i = 0; i < _blueprints.Count; i++)
		{
			_blueprintBox.AddItem(i, _blueprints[i].Name);
		}
		if (_blueprints.Count == 0)
		{
			SetStatus("No local blueprints found.");
			_blueprintBox.ItemSelected += OnBlueprintPicked;
			return;
		}
		int index = Math.Max(0, _blueprints.FindIndex(b => b.Name == s_selected));
		s_selected = _blueprints[index].Name;
		_blueprintBox.SelectItemByKey(index);
		_blueprintBox.ItemSelected += OnBlueprintPicked;
		Check();
	}

	private void OnBlueprintPicked()
	{
		int index = (int)_blueprintBox.GetSelectedKey();
		if (index >= 0 && index < _blueprints.Count)
		{
			s_selected = _blueprints[index].Name;
			Check();
		}
	}

	// ---------------------------------------------------------------- check and write

	private void Check()
	{
		Blueprint bp = Selected;
		if (bp == null)
		{
			return;
		}
		Run(bp, write: false);
	}

	private void MakeCopy()
	{
		Blueprint bp = Selected;
		if (bp == null || _report == null || _report.Source != bp || _report.SwappedCount == 0)
		{
			return;
		}
		Run(bp, write: true);
	}

	private void Run(Blueprint bp, bool write)
	{
		int job = ++_job;
		ArmorMatcher matcher = ArmorMatcher.Current;
		Report report = null;
		_makeButton.Enabled = false;
		SetStatus((write ? "Writing " : "Checking ") + bp.Name + "...");
		MyAPIGateway.Parallel.StartBackground(() =>
		{
			report = HeavyCopy.Check(bp, matcher);
			if (write)
			{
				HeavyCopy.Write(report);
			}
		}, () =>
		{
			try
			{
				if (write)
				{
					IroncladSession.Tell(report, write: true);
				}
				if (_closed || job != _job)
				{
					return;
				}
				Show(report);
				if (report?.Written != null)
				{
					s_selected = bp.Name;
					FillBlueprints();
				}
			}
			catch (Exception ex)
			{
				MyLog.Default.WriteLineAndConsole($"[Ironclad] {ex}");
			}
		});
	}

	private void Show(Report r)
	{
		_report = r;
		_rows.Clear();
		_parts.Clear();
		_massLabel.Text = "";
		if (r == null)
		{
			return;
		}
		if (r.Error != null && r.Written == null && r.Blocks == 0)
		{
			_summary.Text = "";
			SetStatus(r.Error);
			return;
		}
		_summary.Text = $"{r.Blocks} blocks: {r.SwappedCount} become heavy, {r.LeftCount} light armor left as it is" + (r.SkippedProjected > 0 ? $", {r.SkippedProjected} in saved projections skipped" : "");
		if (r.SwappedCount > 0)
		{
			_massLabel.Text = $"The copy is {HeavyCopy.FormatMass(r.MassDelta)} heavier. Check its thrust in a test world before you build it.";
		}
		foreach (KeyValuePair<Pair, int> kv in r.Swapped.OrderByDescending(kv => kv.Value))
		{
			AddRow(kv.Key.LightName, kv.Key.HeavyName, kv.Value, kv.Key.Light + " -> " + kv.Key.Heavy, null);
		}
		foreach (KeyValuePair<string, int> kv in r.Left.OrderByDescending(kv => kv.Value))
		{
			AddRow(ArmorMatcher.Current.NameOf(kv.Key), "(left as it is: no heavy match)", kv.Value, kv.Key, Color.Yellow);
		}
		foreach (KeyValuePair<string, int> kv in r.PartDelta.OrderByDescending(kv => kv.Value))
		{
			MyGuiControlTable.Row row = new MyGuiControlTable.Row();
			row.AddCell(new MyGuiControlTable.Cell(kv.Key));
			row.AddCell(new MyGuiControlTable.Cell((kv.Value > 0 ? "+" : "") + kv.Value.ToString("#,0")));
			_parts.Add(row);
		}
		bool exists = Directory.Exists(r.Destination);
		_makeButton.Enabled = r.Error == null && r.SwappedCount > 0 && !exists;
		if (r.Error != null)
		{
			SetStatus(r.Error);
		}
		else if (r.Written != null)
		{
			SetStatus($"Written: {Path.GetFileName(r.Written)}. The original is unchanged.");
		}
		else if (r.SwappedCount == 0)
		{
			SetStatus("Nothing to swap.");
		}
		else if (exists)
		{
			SetStatus($"\"{Path.GetFileName(r.Destination)}\" already exists. Rename or delete it to make a new copy.");
		}
		else
		{
			SetStatus("Checked: nothing written yet.");
		}
	}

	private void AddRow(string block, string becomes, int count, string toolTip, Color? color)
	{
		MyGuiControlTable.Row row = new MyGuiControlTable.Row();
		row.AddCell(new MyGuiControlTable.Cell(block, null, toolTip, color));
		row.AddCell(new MyGuiControlTable.Cell(becomes, null, toolTip, color));
		row.AddCell(new MyGuiControlTable.Cell(count.ToString("#,0"), count, toolTip, color));
		_rows.Add(row);
	}

	// ---------------------------------------------------------------- layout helpers

	private void ShowPage(List<MyGuiControlBase> page)
	{
		foreach (MyGuiControlBase control in _mainControls.Concat(_helpControls))
		{
			control.Visible = false;
		}
		foreach (MyGuiControlBase control in page)
		{
			control.Visible = true;
		}
	}

	private void SetStatus(string text)
	{
		_status.Text = text ?? "";
	}

	private void Add(MyGuiControlBase control, List<MyGuiControlBase> page)
	{
		Controls.Add(control);
		page.Add(control);
	}

	private MyGuiControlLabel AddLabel(float x, float y, string text, List<MyGuiControlBase> page, MyGuiDrawAlignEnum align)
	{
		MyGuiControlLabel label = new MyGuiControlLabel(new Vector2(x, y), null, text, null, 0.8f, "Blue", align);
		Add(label, page);
		return label;
	}

	private MyGuiControlButton AddButton(float x, float y, string text, Action onClick, List<MyGuiControlBase> page)
	{
		MyGuiControlButton button = new MyGuiControlButton(new Vector2(x, y), MyGuiControlButtonStyleEnum.Default, null, null, MyGuiDrawAlignEnum.HORISONTAL_CENTER_AND_VERTICAL_CENTER, null, new StringBuilder(text), 0.8f, MyGuiDrawAlignEnum.HORISONTAL_CENTER_AND_VERTICAL_CENTER, MyGuiControlHighlightType.WHEN_CURSOR_OVER, (MyGuiControlButton _) => onClick());
		Add(button, page);
		return button;
	}
}
