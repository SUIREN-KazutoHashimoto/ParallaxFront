using System.Collections.Immutable;
using Godot;
using Parallax.Adapters.Fields;
using Parallax.App;
using Parallax.App.Fields;
using Parallax.Core.Fields;
using static Parallax.Client.Ui;
using static Godot.HorizontalAlignment;

namespace Parallax.Client;

internal partial class FieldDesk
{
    private FieldEditor? work;
    private FieldContent source = null!;
    private FieldScenario Editing => work!.Draft;
    private bool EditingMap => work != null;
    private Button enterEditor = null!, undo = null!, redo = null!, createMap = null!, loadDraft = null!,
        saveAs = null!, export = null!, applyEditor = null!, issues = null!, grid = null!;
    private Label coordinates = null!, editorTip = null!, mapInfo = null!;
    private LineEdit inputX = null!, inputZ = null!;
    private int editX, editZ, editTab;
    private string currentName = "";
    private long savedRevision;
    private static readonly string[] EditTabs = ["地形", "駒", "課題", "陣営", "条件"];

    private void EnterEditor(FieldContent origin, FieldScenario? draft = null, string name = "")
    {
        GetViewport().GuiReleaseFocus();
        source = origin;
        work = new FieldEditor(draft ?? origin.Draft);
        savedRevision = work.Revision;
        currentName = name;
        editX = Editing.Map.Width / 2;
        editZ = Editing.Map.Depth / 2;
        editTab = 0;
        currentKind = "";
        slotMode = false;
        brush = "select";
        brushRadius = 0;
        brushValue = 2;
        indexEntity = 0;
        if (expanded) Expand(false);
        if (dialog != null) CloseDialog();
        Clear(side);
        Clear(lower);
        pages.Clear();
        board.Painting = true;
        board.ShowTags = true;
        board.ShowGrid = true;
        board.BrushPath.Clear();
        Paint(tags, true);
        back.Text = "編集を終了";
        manage.Disabled = records.Disabled = true;
        Text(side, "マップ編集", 18, 11, 158, 44, 23, White, Bold);
        mapInfo = Text(side, "", 173, 15, 168, 37, 15, Mint, Mono, Right);
        for (int i = 0; i < EditTabs.Length; i++)
        {
            int n = i;
            pages.Add(Button(side, EditTabs[i], 15 + i * 67, 65, 61, 41, () =>
            {
                // A destination picked on another page must not move the last edited unit.
                if (editTab != n) indexEntity = -1;
                EditorTab(n);
                RedrawEditor();
            }, 15));
        }
        body = Add(side, new Control(), 20, 121, 320, 512);
        issues = Button(side, "", 20, 646, 320, 44, ShowIssues, 15);
        applyEditor = Button(side, "準備に反映   →", 20, 705, 320, 54, () => Guard(UseEditor), 19, true);

        createMap = Button(lower, "空から作成", 18, 16, 136, 44, EmptyDialog, 15);
        loadDraft = Button(lower, "下書き読込", 164, 16, 132, 44, () => Guard(OpenDrafts), 15);
        saveAs = Button(lower, "別名保存", 306, 16, 122, 44, SaveDialog, 15);
        export = Button(lower, "MOD 書出", 438, 16, 126, 44, ExportDialog, 15);
        undo = Button(lower, "元に戻す", 591, 16, 119, 44, () => RestoreEdit(false), 15, tooltip: "Ctrl + Z");
        redo = Button(lower, "やり直す", 720, 16, 119, 44, () => RestoreEdit(true), 15, tooltip: "Ctrl + Y");
        grid = Button(lower, "グリッド", 854, 16, 142, 44, () =>
        {
            board.ShowGrid = !board.ShowGrid;
            Paint(grid, board.ShowGrid);
            board.QueueRedraw();
        }, 15);
        Paint(grid, true);
        Rect(lower, 19, 74, 978, 1, Line);
        Text(lower, "X", 20, 91, 24, 44, 16, Muted, Mono);
        inputX = Ui.Input(lower, 46, 91, 72, 44);
        Text(lower, "Z", 130, 91, 24, 44, 16, Muted, Mono);
        inputZ = Ui.Input(lower, 155, 91, 72, 44);
        Button(lower, "選択", 238, 91, 86, 44, () => Guard(EnterCell));
        coordinates = Text(lower, "", 340, 92, 200, 42, 16, Mint, Bold);
        editorTip = Text(lower, "", 525, 80, 473, 73, 15, Muted);
        RedrawEditor(true);
        EditorTab(0);
    }

    private void EndEditor()
    {
        work = null;
        board.Editing = null;
        board.CursorCell = null;
        board.BrushPath.Clear();
        board.Mask = "";
        board.Painting = false;
    }

    private void ReturnFromEditor(bool useDraft)
    {
        var restored = useDraft ? source.Edit(Editing) : content;
        Prepare(restored, true);
        if (useDraft) Notify("編集したマップを試合の準備に反映しました");
    }

    private void UseEditor()
    {
        if (!work!.CanPlay) { ShowIssues(); return; }
        ReturnFromEditor(true);
    }

    private void DiscardEditor()
    {
        if (work!.Revision == savedRevision) { ReturnFromEditor(false); return; }
        var p = Modal("編集を終了しますか", "準備に反映していない変更は失われます。別名保存した下書きは残ります。", 698, 230);
        Button(p, "編集を続ける", 30, 144, 200, 51, CloseDialog);
        Button(p, "別名保存", 245, 144, 193, 51, SaveDialog);
        Button(p, "変更を破棄", 453, 144, 215, 51, () => ReturnFromEditor(false));
    }

    private void EditorTab(int tab)
    {
        GetViewport().GuiReleaseFocus();
        Clear(body);
        editTab = tab;
        settings.Clear();
        for (int i = 0; i < pages.Count; i++) Paint(pages[i], tab == i);
        board.Mask = "";
        switch (tab)
        {
            case 0: TerrainTools(); break;
            case 1: UnitTools(); break;
            case 2: TaskTools(); break;
            case 3: TeamTools(); break;
            case 4: RuleTools(); break;
        }
        UpdateCell();
        board.QueueRedraw();
    }

    private void Change(Action operation, bool rebuild = true)
    {
        Guard(() =>
        {
            GetViewport().GuiReleaseFocus();
            long before = work!.Revision;
            operation();
            if (before != work.Revision) RedrawEditor();
            if (rebuild) EditorTab(editTab);
        });
    }

    private void RedrawEditor(bool reset = false)
    {
        var s = Editing;
        MapTitle(s, currentName == "" ? "マップ編集" : currentName);
        status.Text = "編集中";
        score.TooltipText = "";
        score.AddThemeFontSizeOverride("font_size", 20);
        score.Text = $"{s.Teams.Length} 陣営     {s.Roster.Length} 駒";
        clock.Text = $"{s.TimeLimitSeconds}s";
        mapInfo.Text = $"{s.Map.Width} × {s.Map.Depth}";
        undo.Disabled = !work!.CanUndo;
        redo.Disabled = !work.CanRedo;
        issues.Text = work.CanPlay ? "検証済み    /    配置と設定に問題なし" : $"要修正   {work.Issues.Count} 件    /    一覧を表示";
        Paint(issues, work.CanPlay);
        issues.AddThemeColorOverride("font_color", work.CanPlay ? Mint : Red);
        applyEditor.Disabled = export.Disabled = !work.CanPlay;
        board.Configure(FieldStage.From(s), reset);
        board.Editing = new(s.Regions, s.Slots);
        var types = s.UnitCatalog.ToDictionary(t => t.Id);
        var visible = s.Roster.Where(u => types.ContainsKey(u.Type) &&
            FieldDomain.InBounds(s.Map, u.Position.X, u.Position.Z) && u.Position.Y is >= -64 and <= 128).ToArray();
        var pieces = visible.Select(u => new SurveyUnit(u.Id, u.Team, u.Type, types[u.Type].Layer, u.Position, [], "ready", "start", null, null));
        var goals = s.Tasks.Where(t => FieldDomain.InBounds(s.Map, t.X, t.Z));
        var preview = new SurveyView(0, [.. pieces], [], [.. goals], [], null)
            { Equipment = [.. visible.Select(FieldGear.Loadout)] };
        board.Present(preview, editTab == 1 ? CurrentUnit()?.Id : null, 0);
        UpdateCell();
    }

    private void UpdateCell()
    {
        inputX.Text = editX.ToString();
        inputZ.Text = editZ.ToString();
        board.CursorCell = (editX, editZ);
        var s = Editing;
        int i = editZ * s.Map.Width + editX;
        coordinates.Text = (s.Map.Land[i] ? "陸地" : "水域") + $"    標高 {s.Map.Heights[i]}";
        board.QueueRedraw();
    }

    private void EnterCell()
    {
        GetViewport().GuiReleaseFocus();
        if (!int.TryParse(inputX.Text, out int x) || !int.TryParse(inputZ.Text, out int z) ||
            !FieldDomain.InBounds(Editing.Map, x, z))
            throw new ValidationError("INPUT", $"X は 0–{Editing.Map.Width - 1}、Z は 0–{Editing.Map.Depth - 1} です");
        TraceStroke(x, z, true);
        CommitStroke();
    }

    private void ShowIssues()
    {
        if (work!.CanPlay) { Notify("このマップで試合を開始できます"); return; }
        var p = Modal("修正が必要な項目", "編集と保存は続けられます。試合開始と MOD 書き出しの前にすべて解消してください。", 786, 595);
        var scroller = Add(p, new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled }, 24, 120, 740, 443);
        var list = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        scroller.AddChild(list);
        foreach (var item in work.Issues)
        {
            var row = Text(list, $"  {item.Path}    {item.Message}", 0, 0, 696, 44, 15, White);
            row.CustomMinimumSize = new(0, 44);
            row.AddThemeStyleboxOverride("normal", Style(Tile));
        }
    }

    private void TraceStroke(int x, int z, bool begin)
    {
        if (!EditingMap) return;
        if (begin) board.BrushPath.Clear();
        int span = begin ? 0 : Math.Max(Math.Abs(editX - x), Math.Abs(editZ - z));
        for (int i = 1; i < span; i++)
            board.BrushPath.Add((Mathf.RoundToInt(Mathf.Lerp(editX, x, (float)i / span)), Mathf.RoundToInt(Mathf.Lerp(editZ, z, (float)i / span))));
        board.BrushPath.Add((x, z));
        editX = x;
        editZ = z;
        UpdateCell();
    }

    private void CommitStroke()
    {
        if (!EditingMap) return;
        var path = board.BrushPath.ToArray();
        board.BrushPath.Clear();
        if (editTab == 0 && brush != "select")
            Change(() =>
            {
                brushRadius = Value("radius", 0, 12);
                brushValue = brush.Contains("On") || brush.Contains("Off") ? 1 : Value("height", -64, 64);
                work!.Paint(brush, path, brushValue, brushRadius);
            }, false);
        else if (editTab is 1 or 2) CellSelection();
        UpdateCell();
    }
}
