using Godot;
using Parallax.Adapters;
using Parallax.Core.Operations;
using static Parallax.Client.Ui;
using static Godot.HorizontalAlignment;

namespace Parallax.Client;

// The editor is a transaction. History retains immutable rows; no changes reach a running match.
internal partial class OperationEditor : Control
{
    private static readonly Color Black = new("0b1722"), Sheet = new("162837"), Edge = new("294153"),
        Paper = new("f1f6f9"), Subtle = new("afc3d3"), Amber = new("f8cf7f");
    private static readonly Color[] Side = [new("70e4ed"), new("ff9479")];
    private static readonly string[] SideName = ["A   攻撃側", "B   防衛側"];
    private readonly List<(Scenario Data, int Focus)> undo = [], redo = [];
    private Scenario draft = null!;
    private int index;
    private Entry Current => draft.Roster[index];
    private Color Accent => Side[Current.Team];
    private Label edition = null!, status = null!, actorTotals = null!, budgetHint = null!;
    private LineEdit budget = null!, seconds = null!, hold = null!;
    private Button previous = null!, next = null!;
    private readonly Label[] teamTotals = new Label[2];
    private readonly ColorRect[] bars = new ColorRect[2];
    private static Body BodyOf(Entry entry) => Catalog.Bodies[(int)entry.Kind];
    private bool V3 => draft.Ruleset == "operation-v3";
    private string DisplayName(Entry unit) => OperationDesk.UnitName(unit.Kind, V3 && Formation.IsScout(unit));
    private Parallax.Core.Operations.Profile ProfileOf(Kind kind, Mount[] gear) =>
        draft.Ruleset == "operation-v1" ? Catalog.Evaluate(kind, gear) : Operation.EvaluateV2(kind, gear);

    public void Initialize(Scenario scenario, Action<Scenario> apply, Action cancel)
    {
        draft = scenario;
        Rect(this, 0, 0, 1440, 900, Black);
        Rect(this, 0, 0, 1440, 3, Side[0]);
        edition = Text(this, "", 26, 12, 235, 23, 14, Side[0], Mono);
        Text(this, "部隊編成", 24, 31, 168, 44, 29, Paper, Bold);
        actorTotals = Text(this, "", 25, 71, 216, 20, 14, Subtle);
        for (int i = 0; i < 2; i++)
        {
            int x = 250 + 293 * i;
            Text(this, SideName[i], x, 18, 131, 27, 16, Side[i], Bold);
            teamTotals[i] = Text(this, "", x, 43, 271, 25, 15, Paper, Normal);
            Rect(this, x, 75, 265, 4, Edge);
            bars[i] = Rect(this, x, 75, 1, 4, Side[i]);
        }
        previous = KeyPad(this, "戻す", 848, 14, 122, 34, () => Recall(undo, redo), help: "前の編集を取り消す");
        next = KeyPad(this, "やり直す", 977, 14, 112, 34, () => Recall(redo, undo));
        KeyPad(this, "編成を保存", 848, 55, 122, 34, () => Template(true));
        KeyPad(this, "読込", 977, 55, 112, 34, () => Template(false));
        KeyPad(this, "キャンセル", 1110, 22, 133, 56, cancel);
        KeyPad(this, "編成を適用", 1252, 22, 164, 56, () => Guard(() =>
        {
            Settings();
            Formation.Validate(draft);
            apply(draft);
        }), Side[0]);
        BuildList(Card(this, 24, 108, 384, 682, Sheet, Edge));
        BuildDetail(Card(this, 424, 108, 480, 682, Sheet, Edge));
        BuildMounts(Card(this, 920, 108, 496, 682, Sheet, Edge));

        Text(this, "各陣営の予算", 24, 811, 114, 40, 15, Subtle);
        budget = Field(this, 140, 811, 116, "", 7);
        Text(this, "制限時間（秒）", 273, 811, 125, 40, 15, Subtle);
        seconds = Field(this, 398, 811, 82, "", 4);
        Text(this, "拠点確保（秒）", 501, 811, 125, 40, 15, Subtle);
        hold = Field(this, 626, 811, 82, "", 4);
        KeyPad(this, "条件変更", 718, 811, 121, 40, () => Guard(Settings));
        budgetHint = Text(this, "", 850, 811, 566, 40, 15, Subtle, align: Right);
        status = Text(this, "", 24, 855, 1392, 34, 16, Paper);
        SyncSettings();
        ShowRow(0);
        Message("左で部隊を選択。装備の比較・交換は右側で行います。");
    }

    private void SyncSettings()
    {
        budget.Text = draft.Budget.ToString();
        seconds.Text = draft.Seconds.ToString();
        hold.Text = draft.HoldSeconds.ToString();
    }

    private void Settings()
    {
        Scenario updated = draft with
        {
            Budget = Number(budget, "予算"), Seconds = Number(seconds, "制限時間"), HoldSeconds = Number(hold, "確保時間")
        };
        if (updated != draft) Change(updated, index, "条件を変更しました。", true);
    }

    private void Totals()
    {
        edition.Text = "OPERATION   /   " + (V3 ? "09" : draft.Ruleset == "operation-v2" ? "08" : "07");
        budgetHint.Text = V3 ? "配置予算とは別に同額の運用予算があります。基地では運用費が下がります。" :
            "予備物資と乗員装備を含みます。人数は予算内で変更できます。";
        previous.Disabled = undo.Count == 0;
        next.Disabled = redo.Count == 0;
        actorTotals.Text = $"{draft.Roster.Length:N0} ユニット   /   両陣営";
        for (int i = 0; i < 2; i++)
        {
            int cost = Formation.Cost(draft, i);
            teamTotals[i].Text = $"使用 {cost:N0}    残り {draft.Budget - cost:N0}";
            bars[i].Size = new(265f * cost / draft.Budget, 4);
        }
    }

    private void Change(Scenario update, int focus, string note, bool sync = false)
    {
        Formation.Validate(update);
        undo.Add((draft, index));
        if (undo.Count > 48) undo.RemoveAt(0);
        redo.Clear();
        draft = update;
        if (sync) SyncSettings();
        ShowRow(focus);
        Message(note);
    }

    private void Recall(List<(Scenario Data, int Focus)> from, List<(Scenario Data, int Focus)> to)
    {
        if (from.Count == 0) return;
        to.Add((draft, index));
        (draft, index) = from[^1];
        from.RemoveAt(from.Count - 1);
        SyncSettings();
        ShowRow(index);
        Message(from == undo ? "編集を取り消しました。" : "編集をやり直しました。");
    }

    private void Message(string note, bool error = false)
    {
        status.Text = note;
        Tint(status, error ? Red : Subtle);
    }

    private void Guard(Action action)
    {
        try { action(); }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or OverflowException)
        {
            Message($"変更を反映できません。  {ex.Message}", true);
        }
    }

    private void Template(bool save)
    {
        if (save)
        {
            try { Settings(); }
            catch (ArgumentException ex) { Message(ex.Message, true); return; }
        }
        string root = ProjectSettings.GlobalizePath("user://");
        FileDialog picker = new()
        {
            Title = save ? "編成を新しいファイルに保存" : "保存した編成を選択",
            Access = FileDialog.AccessEnum.Filesystem,
            FileMode = save ? FileDialog.FileModeEnum.SaveFile : FileDialog.FileModeEnum.OpenFile,
            InitialPosition = Window.WindowInitialPosition.CenterMainWindowScreen,
            Filters = ["*.json ; Parallax Front"], CurrentDir = root,
            CurrentFile = save ? $"roster-{DateTime.Now:yyyyMMdd-HHmmss}.json" : "",
            UseNativeDialog = false
        };
        AddChild(picker);
        picker.AddThemeFontOverride("title_font", Normal);
        picker.FileSelected += path =>
        {
            picker.QueueFree();
            Guard(() =>
            {
                if (save)
                {
                    OpStore.SaveScenario(path, draft);
                    Message("保存先   " + path);
                }
                else Change(OpStore.LoadScenario(path), 0, "読み込んだ編成   " + path, true);
            });
        };
        picker.Canceled += picker.QueueFree;
        picker.PopupCentered(new(940, 620));
    }

    private static int Number(LineEdit input, string name) => int.TryParse(input.Text, out int value)
        ? value : throw new ArgumentException($"{name} に整数を入力してください。");

    private static LineEdit Field(Node parent, int x, int y, int w, string value, int length)
    {
        var input = Ui.Input(parent, x, y, w, 40);
        input.MaxLength = length;
        input.Text = value;
        input.AddThemeFontSizeOverride("font_size", 17);
        input.AddThemeStyleboxOverride("normal", Style(Black, Edge));
        input.AddThemeStyleboxOverride("focus", Style(Black, Side[0]));
        return input;
    }

    private static Button KeyPad(Node p, string label, int x, int y, int w, int h, Action command,
        Color? focus = null, int fontSize = 15, string help = "")
    {
        var key = Ui.Button(p, label, x, y, w, h, command, fontSize, tooltip: help);
        key.AddThemeStyleboxOverride("normal", Style(focus ?? Edge));
        key.AddThemeStyleboxOverride("hover", Style((focus ?? Edge).Lightened(.15f)));
        key.AddThemeStyleboxOverride("pressed", Style((focus ?? Edge).Darkened(.2f)));
        key.AddThemeStyleboxOverride("disabled", Style(Black));
        foreach (string mode in new[] { "font_color", "font_hover_color", "font_pressed_color" })
            key.AddThemeColorOverride(mode, focus == null ? Paper : Black);
        return key;
    }

    private static OptionButton Options(Node p, int x, int y, int w, IEnumerable<string> labels, int selected, Action<int> command)
    {
        var choice = new OptionButton
        {
            ClipText = true, FitToLongestItem = false, FocusMode = FocusModeEnum.None, MouseDefaultCursorShape = CursorShape.PointingHand
        };
        choice.AddThemeFontOverride("font", Bold);
        choice.AddThemeFontSizeOverride("font_size", 15);
        choice.AddThemeStyleboxOverride("normal", Style(Black, Edge));
        choice.GetPopup().AddThemeFontOverride("font", Normal);
        choice.GetPopup().AddThemeFontSizeOverride("font_size", 16);
        choice.GetPopup().MaxSize = new(555, 470);
        choice.GetPopup().AddThemeStyleboxOverride("panel", Style(Sheet, Edge));
        choice.GetPopup().AddThemeConstantOverride("v_separation", 9);
        foreach (var label in labels) choice.AddItem(label);
        choice.Select(Math.Clamp(selected, -1, choice.ItemCount - 1));
        choice.ItemSelected += i => command((int)i);
        return Add(p, choice, x, y, w, 40);
    }

    private static void ClearRows(Node parent)
    {
        foreach (Node child in parent.GetChildren())
        {
            parent.RemoveChild(child);
            child.QueueFree();
        }
    }
}
