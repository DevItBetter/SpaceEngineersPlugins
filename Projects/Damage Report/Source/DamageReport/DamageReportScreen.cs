using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Sandbox.Game.Entities;
using Sandbox.Game.Entities.Blocks;
using Sandbox.Graphics.GUI;
using TimShared;
using VRage.Game;
using VRage.Utils;
using VRageMath;

namespace DamageReport;

/// <summary>
/// The window: pick a grid, line it up with a projector once, then read the Missing / Damaged / Changed / OK lists
/// and the parts total. A Help page takes the lists' place when opened.
/// </summary>
public partial class DamageReportScreen : MyGuiScreenBase
{
	/// <summary>Rows shown per list at most; the rest are counted.</summary>
	private const int MaxRows = 2000;

	private static readonly RowKind[] Kinds = { RowKind.Missing, RowKind.Damaged, RowKind.Changed, RowKind.Ok, RowKind.Extra };

	private static readonly string[] KindNames = { "Missing", "Damaged", "Changed", "OK", "Not in plan" };

	private static long s_gridId;

	private static int s_kind;

	private MyGuiControlCombobox _gridBox;

	private MyGuiControlCombobox _kindBox;

	private MyGuiControlCombobox _projectorBox;

	private MyGuiControlLabel _planLabel;

	private MyGuiControlLabel _warningLabel;

	private MyGuiControlLabel _status;

	private MyGuiControlTable _rows;

	private MyGuiControlTable _parts;

	private string _find = "";

	private List<MyCubeGrid> _grids = new List<MyCubeGrid>();

	private List<MyProjectorBase> _projectors = new List<MyProjectorBase>();

	private Survey _survey;

	/// <summary>A plan saved under another grid id with this grid's name, being tried; kept only if it fits.</summary>
	private Plan _candidate;

	private readonly List<MyGuiControlBase> _mainControls = new List<MyGuiControlBase>();

	private readonly List<MyGuiControlBase> _helpControls = new List<MyGuiControlBase>();

	public DamageReportScreen()
		: base(new Vector2(0.5f, 0.5f), MyGuiConstants.SCREEN_BACKGROUND_COLOR, new Vector2(0.9f, 0.86f))
	{
		EnabledBackgroundFade = true;
		m_closeOnEsc = true;
		CanHideOthers = true;
		IsOpen = true;
		RecreateControls(constructor: true);
	}

	/// <summary>True while the window is open (the HUD waits for it to close before placing).</summary>
	internal static bool IsOpen { get; private set; }

	/// <summary>The grid picked last in the window, for the HUD when you aren't piloting one with a plan.</summary>
	internal static long LastGridId => s_gridId;

	protected override void OnClosed()
	{
		IsOpen = false;
		base.OnClosed();
	}

	public override string GetFriendlyName()
	{
		return "DamageReportScreen";
	}

	public override void RecreateControls(bool constructor)
	{
		base.RecreateControls(constructor);
		MyGuiControlLabel caption = AddCaption("Damage Report");
		PluginSwitcher.AddSwitcher(this, caption);
		Personality.AddChatSetting(this, caption);
		_mainControls.Clear();
		_helpControls.Clear();

		AddLabel(-0.115f, -0.34f, "Grid:", _mainControls, MyGuiDrawAlignEnum.HORISONTAL_RIGHT_AND_VERTICAL_CENTER);
		_gridBox = new MyGuiControlCombobox(new Vector2(-0.105f, -0.34f), new Vector2(0.3f, 0.04f), originAlign: MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_CENTER, openAreaItemsCount: 12);
		_gridBox.SetToolTip("Your grids (or your faction's) within reach: 15 m, or connected by antenna. The one you're piloting comes first, then grids with a saved plan.");
		Add(_gridBox, _mainControls);
		AddLabel(0.245f, -0.34f, "List:", _mainControls, MyGuiDrawAlignEnum.HORISONTAL_RIGHT_AND_VERTICAL_CENTER);
		_kindBox = new MyGuiControlCombobox(new Vector2(0.255f, -0.34f), new Vector2(0.165f, 0.04f), originAlign: MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_CENTER);
		_kindBox.SetToolTip("Which blocks to list. Missing: in the plan, not on the grid. Damaged: in place but short of parts, integrity or shape. Changed: another block, variant, rotation or paint in that spot. Not in plan: blocks the plan doesn't have.");
		Add(_kindBox, _mainControls);

		_planLabel = AddLabel(-0.42f, -0.295f, "", _mainControls, MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_CENTER);
		_warningLabel = AddLabel(-0.42f, -0.26f, "", _mainControls, MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_CENTER);
		_warningLabel.ColorMask = Color.Yellow.ToVector4();

		_rows = new MyGuiControlTable
		{
			Position = new Vector2(-0.42f, -0.235f),
			Size = new Vector2(0.46f, 0.4f),
			OriginAlign = MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_TOP,
			ColumnsCount = 3,
			VisibleRowsCount = 10
		};
		_rows.SetCustomColumnWidths(new float[] { 0.4f, 0.22f, 0.38f });
		_rows.SetColumnName(0, new StringBuilder("Block"));
		_rows.SetColumnName(1, new StringBuilder("Position"));
		_rows.SetColumnName(2, new StringBuilder("Detail"));
		_rows.SetColumnComparison(0, (a, b) => string.Compare(a.Text.ToString(), b.Text.ToString(), StringComparison.OrdinalIgnoreCase));
		_rows.SetColumnComparison(1, (a, b) => string.Compare(a.Text.ToString(), b.Text.ToString(), StringComparison.Ordinal));
		_rows.SetColumnComparison(2, (a, b) => string.Compare(a.Text.ToString(), b.Text.ToString(), StringComparison.OrdinalIgnoreCase));
		Add(_rows, _mainControls);

		_parts = new MyGuiControlTable
		{
			Position = new Vector2(0.055f, -0.235f),
			Size = new Vector2(0.365f, 0.4f),
			OriginAlign = MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_TOP,
			ColumnsCount = 3,
			VisibleRowsCount = 10
		};
		_parts.SetCustomColumnWidths(new float[] { 0.5f, 0.22f, 0.28f });
		_parts.SetColumnName(0, new StringBuilder("Part"));
		_parts.SetColumnName(1, new StringBuilder("Repair"));
		_parts.SetColumnName(2, new StringBuilder("+Changed"));
		_parts.SetToolTip("Repair: parts to rebuild the missing blocks and finish the damaged ones. +Changed: extra parts to rebuild the changed blocks as planned (paint needs none).");
		Add(_parts, _mainControls);

		_status = AddLabel(-0.42f, 0.2f, "", _mainControls, MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_CENTER);

		AddButton(-0.315f, 0.255f, "Line Up", LineUp, _mainControls).SetToolTip("Saves the projection of the projector picked on the right as this grid's plan. Load the grid's blueprint in a projector on the grid and line it up first, as you would for welding.");
		_projectorBox = new MyGuiControlCombobox(new Vector2(-0.205f, 0.255f), new Vector2(0.29f, 0.04f), originAlign: MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_CENTER);
		_projectorBox.SetToolTip("Projectors on this grid that are showing a projection.");
		Add(_projectorBox, _mainControls);
		AddButton(0.315f, 0.255f, "Refresh", StartSurvey, _mainControls).SetToolTip("Checks the grid against its plan again.");
		AddButton(-0.315f, 0.315f, "Forget Plan", ForgetPlan, _mainControls).SetToolTip("Deletes this grid's saved plan after asking.");
		AddLabel(-0.21f, 0.315f, ListSearch.Label, _mainControls, MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_CENTER);
		MyGuiControlTextbox find = new MyGuiControlTextbox(new Vector2(-0.16f, 0.315f), _find, ListSearch.MaxLength)
		{
			Size = new Vector2(0.37f, 0.04f),
			OriginAlign = MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_CENTER
		};
		find.SetToolTip(ListSearch.ToolTip);
		find.TextChanged += box =>
		{
			_find = box.Text ?? "";
			FillRows();
		};
		Add(find, _mainControls);
		MyGuiControlCombobox changedBox = new MyGuiControlCombobox(new Vector2(-0.415f, 0.375f), new Vector2(0.215f, 0.04f), originAlign: MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_CENTER);
		changedBox.AddItem(0, "Changed: hidden", sort: false);
		changedBox.AddItem(1, "Changed: blocks", sort: false);
		changedBox.AddItem(2, "Changed: blocks + paint", sort: false);
		changedBox.SelectItemByKey(!Settings.ShowChanged ? 0 : Settings.CountPaint ? 2 : 1, sendEvent: false);
		changedBox.SetToolTip("Changed blocks: another block or variant in a planned spot, or the right block turned another way. Hidden: not listed, counted or highlighted (the parts list drops +Changed too). Blocks + paint: another colour or skin counts as changed as well.");
		changedBox.ItemSelected += () =>
		{
			long key = changedBox.GetSelectedKey();
			Settings.ShowChanged = key != 0;
			Settings.CountPaint = key == 2;
			Settings.Save();
			Hud.RefreshSoon();
			StartSurvey();
		};
		Add(changedBox, _mainControls);
		MyGuiControlCheckbox highlight = new MyGuiControlCheckbox(new Vector2(-0.17f, 0.375f), null, "Outlines the missing (red), damaged (yellow) and changed (blue) blocks in the world, through walls. Rechecked every ten seconds; a block drops out as soon as it's built or welded. Or /dr highlight in chat.", Settings.Highlight);
		highlight.IsCheckedChanged = box =>
		{
			if (box.IsChecked != Settings.Highlight)
			{
				Highlight.Toggle();
			}
			if (_survey != null && _survey.Done)
			{
				Highlight.Set(_survey);
			}
		};
		Add(highlight, _mainControls);
		AddLabel(-0.145f, 0.375f, "Highlight blocks", _mainControls, MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_CENTER);
		MyGuiControlButton hud = null;
		hud = AddButton(0.315f, 0.315f, HudText, () =>
		{
			Hud.Toggle();
			hud.Text = HudText;
		}, _mainControls);
		hud.SetToolTip($"Shows a short report on your HUD: the grid you're piloting, or the one picked here. Hotkey {Hud.KeyName}, or /dr hud in chat.");
		AddButton(0.09f, 0.375f, "Move HUD", () =>
		{
			Hud.RequestMove();
			CloseScreen();
		}, _mainControls).SetToolTip("Closes this window; then move the mouse to place the HUD and left click. Esc or right click keeps it where it was. Or /dr hud move in chat.");
		AddButton(0.315f, 0.375f, "Help", () => ShowPage(_helpControls), _mainControls);

		CreateHelp();
		ShowPage(_mainControls);
		FillGrids();
	}

	private static string HudText => Settings.Hud ? "HUD: on" : "HUD: off";

	public override bool Update(bool hasFocus)
	{
		try
		{
			if (_survey != null && !_survey.Done)
			{
				if (_survey.Step())
				{
					Finished();
				}
				else
				{
					SetStatus($"Checking {_survey.Grid.DisplayName}... {_survey.Progress * 100:0}%");
				}
			}
		}
		catch (Exception ex)
		{
			MyLog.Default.WriteLineAndConsole($"[DamageReport] Survey: {ex}");
			_survey = null;
		}
		return base.Update(hasFocus);
	}

	// ---------------------------------------------------------------- grid and plan

	private MyCubeGrid SelectedGrid => _grids.FirstOrDefault(g => g.EntityId == s_gridId);

	private void FillGrids()
	{
		_grids = Grids.Readable();
		if (_grids.Count > 0 && !_grids.Any(g => g.EntityId == s_gridId))
		{
			s_gridId = _grids[0].EntityId;
		}
		_gridBox.ItemSelected -= OnGridSelected;
		_gridBox.ClearItems();
		for (int i = 0; i < _grids.Count; i++)
		{
			MyCubeGrid grid = _grids[i];
			string size = grid.GridSizeEnum == MyCubeSize.Large ? "L" : "S";
			_gridBox.AddItem(i, $"{grid.DisplayName} ({size}, {grid.BlocksCount}){(PlanStore.Has(grid.EntityId) ? " *" : "")}", sort: false);
		}
		int index = _grids.FindIndex(g => g.EntityId == s_gridId);
		if (index >= 0)
		{
			_gridBox.SelectItemByKey(index, sendEvent: false);
		}
		_gridBox.ItemSelected += OnGridSelected;
		GridChanged();
	}

	private void OnGridSelected()
	{
		int index = (int)_gridBox.GetSelectedKey();
		if (index >= 0 && index < _grids.Count)
		{
			s_gridId = _grids[index].EntityId;
			GridChanged();
		}
	}

	private void GridChanged()
	{
		MyCubeGrid grid = SelectedGrid;
		_projectors = Lineup.Projectors(grid);
		_projectorBox.ClearItems();
		for (int i = 0; i < _projectors.Count; i++)
		{
			_projectorBox.AddItem(i, _projectors[i].DisplayNameText ?? "Projector", sort: false);
		}
		if (_projectors.Count > 0)
		{
			_projectorBox.SelectItemByKey(0, sendEvent: false);
		}
		else
		{
			_projectorBox.AddItem(-1, "No projection on this grid", sort: false);
			_projectorBox.SelectItemByKey(-1, sendEvent: false);
		}
		StartSurvey();
	}

	private void StartSurvey()
	{
		_survey = null;
		_candidate = null;
		MyCubeGrid grid = SelectedGrid;
		if (grid == null)
		{
			ShowNoReport(_grids.Count == 0 ? "No grid of yours is within reach (15 m, or connected by antenna)." : "Pick a grid.");
			return;
		}
		if (!Grids.CanRead(grid, out string why))
		{
			ShowNoReport(why);
			return;
		}
		Plan plan = PlanStore.Get(grid.EntityId);
		if (plan == null)
		{
			// The same ship may be back with a new id (unverified whether Nexus keeps ids): try a plan saved under its name.
			PlanIndexEntry same = PlanStore.ByName(grid.DisplayName ?? "", grid.GridSizeEnum == MyCubeSize.Large, grid.EntityId).FirstOrDefault();
			_candidate = same == null ? null : PlanStore.Get(same.GridId);
			plan = _candidate;
		}
		if (plan == null)
		{
			ShowNoReport("No plan for this grid yet. Load its blueprint in a projector on the grid, line it up, pick the projector below and press Line Up.");
			return;
		}
		ShowPlan(plan);
		_survey = new Survey(plan, grid);
		ClearTables();
	}

	private void ShowPlan(Plan plan)
	{
		string subgrids = plan.SubgridsIgnored > 0 ? $", {plan.SubgridsIgnored} subgrid(s) left out" : "";
		_planLabel.Text = $"Plan: {plan.Blocks.Count} blocks, lined up {plan.Captured:yyyy-MM-dd HH:mm} with {plan.Projector}{subgrids}.";
		_warningLabel.Text = _candidate != null ? $"Trying the plan saved for a grid called {plan.GridName}." : plan.Warning ?? "";
	}

	private void ShowNoReport(string text)
	{
		_planLabel.Text = "";
		_warningLabel.Text = "";
		ClearTables();
		FillKinds();
		SetStatus(text);
	}

	private void Finished()
	{
		Survey survey = _survey;
		if (_candidate != null)
		{
			if (survey.Failed == null)
			{
				PlanStore.Rekey(_candidate, survey.Grid.EntityId, survey.Grid.DisplayName);
				Watch.Add(survey.Grid);
				_warningLabel.Text = $"Found the plan saved for {_candidate.GridName} and moved it to this grid.";
				_candidate = null;
			}
			else
			{
				_candidate = null;
				ShowNoReport("No plan for this grid yet (a plan saved under its name doesn't fit it). Line it up with a projector.");
				_survey = null;
				return;
			}
		}
		Highlight.Set(survey);
		if (survey.Failed != null && !survey.Lost)
		{
			ShowNoReport(survey.Failed);
			return;
		}
		FillKinds();
		FillRows();
		FillParts();
		if (survey.Lost)
		{
			ClearTables();
			_warningLabel.Text = "Alignment lost: line up again.";
			SetStatus(survey.Failed);
			Personality.Say("alignment_lost", "grid", survey.Grid.DisplayName ?? "");
			return;
		}
		int missing = survey.Count(RowKind.Missing);
		int damaged = survey.Count(RowKind.Damaged);
		int changed = survey.Count(RowKind.Changed);
		SetStatus($"{missing} missing, {damaged} damaged, {(Settings.ShowChanged ? $"{changed} changed, " : "")}{survey.Count(RowKind.Ok)} OK, {survey.Count(RowKind.Extra)} not in the plan.");
		if (missing + damaged == 0)
		{
			Personality.Say("all_clear", "grid", survey.Grid.DisplayName ?? "");
		}
		else
		{
			Personality.Say("damage_found", "grid", survey.Grid.DisplayName ?? "", "missing", missing.ToString(), "damaged", damaged.ToString());
		}
	}

	// ---------------------------------------------------------------- tables

	private void FillKinds()
	{
		_kindBox.ItemSelected -= OnKindSelected;
		_kindBox.ClearItems();
		bool counted = _survey != null && _survey.Done && !_survey.Lost;
		for (int i = 0; i < Kinds.Length; i++)
		{
			if (Kinds[i] == RowKind.Changed && !Settings.ShowChanged)
			{
				continue;
			}
			_kindBox.AddItem(i, counted ? $"{KindNames[i]} ({_survey.Count(Kinds[i])})" : KindNames[i], sort: false);
		}
		if (Kinds[s_kind] == RowKind.Changed && !Settings.ShowChanged)
		{
			s_kind = 0;
		}
		_kindBox.SelectItemByKey(s_kind, sendEvent: false);
		_kindBox.ItemSelected += OnKindSelected;
	}

	private void OnKindSelected()
	{
		s_kind = (int)_kindBox.GetSelectedKey();
		FillRows();
	}

	private void ClearTables()
	{
		_rows.Clear();
		_parts.Clear();
	}

	private void FillRows()
	{
		_rows.Clear();
		if (_survey == null || !_survey.Done || _survey.Lost)
		{
			return;
		}
		RowKind kind = Kinds[Math.Max(0, Math.Min(Kinds.Length - 1, s_kind))];
		if (kind == RowKind.Changed && !Settings.ShowChanged)
		{
			return;
		}
		IEnumerable<Row> rows = _survey.Rows.Where(r => r.Kind == kind && ListSearch.Matches(_find, r.Name, r.CellText, r.Detail));
		if (kind == RowKind.Ok || kind == RowKind.Extra)
		{
			// Thousands of armor blocks: one line per block type.
			foreach (IGrouping<string, Row> group in rows.GroupBy(r => r.Name).OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
			{
				AddRow(group.Key, group.Count() == 1 ? group.First().CellText : "", group.Count() == 1 ? group.First().Detail : $"{group.Count()} blocks");
			}
		}
		else
		{
			int shown = 0;
			foreach (Row row in rows.OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ThenBy(r => r.Cell.X).ThenBy(r => r.Cell.Y).ThenBy(r => r.Cell.Z))
			{
				if (++shown > MaxRows)
				{
					AddRow($"... and {rows.Count() - MaxRows} more", "", "use Find to narrow the list");
					break;
				}
				AddRow(row.Name, row.CellText, row.Detail);
			}
		}
		_rows.Sort(switchSort: false);
	}

	private void AddRow(string name, string cell, string detail)
	{
		MyGuiControlTable.Row row = new MyGuiControlTable.Row();
		row.AddCell(new MyGuiControlTable.Cell(name, null, name));
		row.AddCell(new MyGuiControlTable.Cell(cell, null, "Block position in the grid's own coordinates"));
		row.AddCell(new MyGuiControlTable.Cell(detail, null, detail));
		_rows.Add(row);
	}

	private void FillParts()
	{
		_parts.Clear();
		if (_survey == null || _survey.Lost)
		{
			return;
		}
		_parts.SetColumnName(2, new StringBuilder(Settings.ShowChanged ? "+Changed" : ""));
		IEnumerable<string> keys = Settings.ShowChanged ? _survey.Parts.Keys.Union(_survey.ChangedParts.Keys) : _survey.Parts.Keys;
		foreach (string key in keys.OrderByDescending(k => _survey.Parts.TryGetValue(k, out int n) ? n : 0).ThenBy(k => k))
		{
			_survey.Parts.TryGetValue(key, out int repair);
			_survey.ChangedParts.TryGetValue(key, out int changed);
			if (!Settings.ShowChanged)
			{
				changed = 0;
			}
			MyGuiControlTable.Row row = new MyGuiControlTable.Row();
			string name = Survey.ComponentName(key);
			row.AddCell(new MyGuiControlTable.Cell(name, null, name));
			row.AddCell(new MyGuiControlTable.Cell(repair > 0 ? repair.ToString() : ""));
			row.AddCell(new MyGuiControlTable.Cell(changed > 0 ? changed.ToString() : ""));
			_parts.Add(row);
		}
	}

	// ---------------------------------------------------------------- buttons

	private void LineUp()
	{
		MyCubeGrid grid = SelectedGrid;
		if (!Grids.CanRead(grid, out string why))
		{
			SetStatus(why ?? "Pick a grid.");
			return;
		}
		int index = (int)_projectorBox.GetSelectedKey();
		MyProjectorBase projector = index >= 0 && index < _projectors.Count ? _projectors[index] : null;
		if (projector == null)
		{
			SetStatus("No projector on this grid is showing a projection. Load the blueprint in one and line it up first.");
			return;
		}
		if (PlanStore.Get(grid.EntityId) == null)
		{
			DoLineUp(grid, projector);
			return;
		}
		MyGuiSandbox.AddScreen(MyGuiSandbox.CreateMessageBox(MyMessageBoxStyleEnum.Info, MyMessageBoxButtonsType.YES_NO, messageCaption: new StringBuilder("Line up again"), messageText: new StringBuilder($"Replace the saved plan for {grid.DisplayName} with what {projector.DisplayNameText} shows now?"), callback: answer =>
		{
			if (answer == MyGuiScreenMessageBox.ResultEnum.YES)
			{
				DoLineUp(grid, projector);
			}
		}));
	}

	private void DoLineUp(MyCubeGrid grid, MyProjectorBase projector)
	{
		// Checked again: reach and the projection can change while the question is open.
		if (!Grids.CanRead(grid, out string why))
		{
			SetStatus(why);
			return;
		}
		Plan plan = Lineup.Capture(grid, projector, out string message);
		if (plan == null)
		{
			SetStatus(message);
			return;
		}
		PlanStore.Save(plan);
		Watch.Add(grid);
		Personality.Say("lined_up", "grid", grid.DisplayName ?? "");
		FillGrids();
		SetStatus(message);
	}

	private void ForgetPlan()
	{
		MyCubeGrid grid = SelectedGrid;
		if (grid == null || !PlanStore.Has(grid.EntityId))
		{
			SetStatus("This grid has no saved plan.");
			return;
		}
		MyGuiSandbox.AddScreen(MyGuiSandbox.CreateMessageBox(MyMessageBoxStyleEnum.Info, MyMessageBoxButtonsType.YES_NO, messageCaption: new StringBuilder("Forget plan"), messageText: new StringBuilder($"Delete the saved plan for {grid.DisplayName}? You'd need a projector to line it up again."), callback: answer =>
		{
			if (answer == MyGuiScreenMessageBox.ResultEnum.YES)
			{
				PlanStore.Forget(grid.EntityId);
				FillGrids();
			}
		}));
	}

	// ---------------------------------------------------------------- helpers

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
