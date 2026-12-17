using Godot;
using Parallax.Adapters;
using Parallax.Adapters.Fields;
using Parallax.App;
using Parallax.App.Fields;
using Parallax.Core.Fields;
using static Parallax.Client.Ui;
using static Godot.HorizontalAlignment;

namespace Parallax.Client;

internal partial class FieldDesk
{
    private static readonly string[] Presets = ["ground", "sea", "integrated", "exercise", "arena"];
    private readonly List<Button> presets = [], rosterButtons = [];
    private readonly Dictionary<string, LineEdit> settings = new(StringComparer.Ordinal);
    private Label summary = null!, selection = null!, detail = null!, pageNumber = null!, conditions = null!;
    private Button fixedUnit = null!, equipmentButton = null!;
    private Label teamSpend = null!;
    private int rosterPage;

    private void BuildSetup()
    {
        Clear(side);
        Clear(lower);
        pages.Clear();
        title = Text(side, "広域マップ", 20, 12, 170, 44, 24, White, Bold);
        enterEditor = Button(side, "マップ編集", 204, 15, 136, 41, () => EnterEditor(content), 16);
        string[] names = [ExerciseMap ? "演習" : "地形生成", "初期配置", "試合設定"];
        for (int n = 0; n < names.Length; n++)
        {
            int i = n;
            pages.Add(Button(side, names[i], 20 + 109 * i, 68, 102, 42, () => SetupTab(i), 15));
        }
        body = Add(side, new Control(), 20, 123, 320, 548);
        start = Button(side, "試合を開始   →", 20, 703, 320, 56, () => Guard(Start), 20, true);
        conditions = Text(side, "", 20, 665, 320, 31, 14, Muted, Normal, Center);
        Text(lower, "観戦ガイド", 20, 15, 180, 34, 18, Mint, Bold);
        Text(lower, "Shift ＋ R  接近     /     Shift ＋ Home  上空へ", 189, 14, 377, 33, 14, Muted);
        Button(lower, "画質   F2", 601, 12, 121, 37, () => board.CycleQuality(text => Notify(text)), 14,
            tooltip: "標準 → 高精細 → 軽量。地形の高さや選択範囲は変わりません");
        Text(lower, "WASD  移動      Q / E  下降・上昇      Shift  高速      Ctrl  微速      右ドラッグ  見回す", 20, 54, 704, 33, 15);
        Text(lower, "ホイール  ズーム    中ドラッグ  平行移動    Home  全景    H  表示    M  音    F11  全画面", 20, 98, 720, 32, 15, Muted);
        Rect(lower, 745, 21, 1, 118, Line);
        selection = Text(lower, "", 763, 14, 236, 31, 16, White, Bold, Center);
        Button(lower, "‹", 764, 53, 47, 40, () => Cycle(-1), 20);
        Button(lower, "接近", 821, 53, 120, 40, () => board.Visit(false), 16);
        Button(lower, "›", 951, 53, 47, 40, () => Cycle(1), 20);
        detail = Text(lower, "", 761, 105, 239, 32, 14, Muted, Mono, Center);
        SetupTab(page);
    }

    private void SetupTab(int index)
    {
        GetViewport().GuiReleaseFocus();
        Clear(body);
        page = index;
        settings.Clear();
        for (int i = 0; i < pages.Count; i++) Paint(pages[i], page == i);
        if (page == 0) BuildMapTab();
        else if (page == 1) BuildPlaceTab();
        else BuildRulesTab();
    }

    private LineEdit Field(Node p, string label, string key, int value, int y, int x = 0, int w = 320, int length = 10)
    {
        Text(p, label, x, y, w, 25, 14, Muted, Bold);
        var f = Ui.Input(p, x, y + 31, w, 39);
        f.MaxLength = length;
        f.Text = value.ToString();
        f.TextSubmitted += _ => f.ReleaseFocus();
        settings.Add(key, f);
        return f;
    }

    private int Value(string key, int min, int max)
    {
        var f = settings[key];
        if (int.TryParse(f.Text, out int result) && result >= min && result <= max) return result;
        f.GrabFocus();
        throw new ValidationError("INPUT", $"{min} から {max} までの整数を入力してください");
    }

    private void BuildMapTab()
    {
        var g = Draft.Generation;
        presets.Clear();
        bool exercise = ExerciseMap;
        for (int n = 0; n < Presets.Length; n++)
        {
            int i = n;
            var b = Button(body, new[] { "地上", "海上", "統合", "演習", "模擬戦" }[i], i * 62, 9, i == 4 ? 72 : 56, 41, () => Guard(() =>
            {
                if (exercise && Presets[i] == Draft.ScenarioId) return;
                if (exercise || Presets[i] is "exercise" or "arena") Prepare(library.BuiltIn(Presets[i]), true);
                else if (Draft.Generation.Preset != Presets[i]) Generate(Presets[i]);
            }), 15);
            presets.Add(b);
            Paint(b, (exercise ? Draft.ScenarioId : g.Preset) == Presets[i]);
        }
        if (exercise)
        {
            ExerciseOverview();
            return;
        }
        Field(body, "幅   /   セル", "width", g.Width, 68, 0, 154, 3);
        Field(body, "奥行き", "depth", g.Depth, 68, 166, 154, 3);
        Field(body, "陸地率   /   %", "land", g.LandPercent, 153, 0, 154, 3);
        Field(body, "起伏   /   2 – 24", "relief", g.Relief, 153, 166, 154, 2);
        Field(body, "地形シード", "seed", g.Seed, 238, 0, 198);
        Field(body, "駒数   /   陣営", "count", Math.Min(256, Draft.Roster.Count(u => u.Team == Draft.Teams[0].Id)), 238, 210, 110, 3);
        Field(body, "試合シード", "match", Draft.MatchSeed, 323, 0, 198);
        Button(body, "乱数", 210, 354, 110, 39, () =>
        {
            settings["seed"].Text = Random.Shared.Next(1, 99999999).ToString();
            settings["match"].Text = Random.Shared.Next(1, 99999999).ToString();
        }, 15);
        Button(body, "入力値で生成", 0, 414, 320, 47, () => Guard(() => Generate(null)));
        summary = Text(body, $"{g.Width * 16} × {g.Depth * 16} m     {Draft.Roster.Length} 駒     {Draft.Tasks.Length} 課題", 0, 475, 320, 29, 15, Mint, Bold);
        Text(body, "生成すると配置と試合設定も初期化します。", 0, 510, 320, 30, 14, Muted);
    }

    private void Generate(string? preset)
    {
        var g = preset == null ? Draft.Generation : FieldGenerator.Default(preset);
        var field = library.Generate(g with
        {
            Width = Value("width", 12, 128), Depth = Value("depth", 12, 128),
            LandPercent = preset == null ? Value("land", 0, 100) : g.LandPercent,
            Relief = Value("relief", 2, 24), Seed = Value("seed", 0, int.MaxValue)
        }, Value("count", 1, 256), Value("match", 0, int.MaxValue));
        Prepare(field, true);
    }

    private void BuildPlaceTab()
    {
        rosterPage = selectedIndex / 8;
        rosterButtons.Clear();
        for (int row = 0; row < 8; row++)
        {
            int offset = row;
            rosterButtons.Add(Button(body, "", 0, 3 + row * 42, 320, 37, () => Select(Draft.Roster[rosterPage * 8 + offset].Id), 15));
        }
        Button(body, "‹", 0, 346, 60, 38, () => PageRoster(-1), 22);
        pageNumber = Text(body, "", 68, 346, 184, 38, 16, White, Mono, Center);
        Button(body, "›", 260, 346, 60, 38, () => PageRoster(1), 22);
        fixedUnit = Button(body, "", 0, 399, 154, 42, () => Guard(() =>
        {
            var u = Draft.Roster[selectedIndex];
            Edit(Draft with { Roster = Draft.Roster.SetItem(selectedIndex, u with { Fixed = !u.Fixed }) });
        }), 15);
        equipmentButton = Button(body, "装備・予算", 164, 399, 156, 42, SetupEquipment, 15, true);
        teamSpend = Text(body, "", 0, 450, 320, 34, 15, Mint, Bold);
        Text(body, "地図をクリックして配置します。\n固定した駒は自動配置の対象外です。", 0, 482, 320, 57, 14, Muted);
        UpdatePlace();
    }

    private void PageRoster(int dir)
    {
        int count = (Draft.Roster.Length + 7) / 8;
        rosterPage = (rosterPage + count + dir) % count;
        UpdatePlace();
    }

    private void UpdatePlace()
    {
        for (int i = 0; i < 8; i++)
        {
            int index = i + rosterPage * 8;
            var b = rosterButtons[i];
            b.Visible = index < Draft.Roster.Length;
            if (!b.Visible) continue;
            var u = Draft.Roster[index];
            var type = Draft.UnitCatalog.First(t => t.Id == u.Type);
            b.Text = $"{Short(u.Id, 7)}   {Short(content.NameOf(type), 7)}   {u.Position.X}, {u.Position.Y}, {u.Position.Z}   {(u.Fixed ? "固定" : "")}";
            Paint(b, selected == u.Id);
        }
        var current = Draft.Roster[selectedIndex];
        var team = Draft.Teams.First(t => t.Id == current.Team);
        fixedUnit.Text = current.Fixed ? "固定を解除" : "位置を固定";
        teamSpend.Text = $"{Short(team.Name, 8)}    {FieldGear.Spent(Draft, team.Id)} / {FieldGear.Budget(team)} 点";
        pageNumber.Text = $"{rosterPage + 1} / {(Draft.Roster.Length + 7) / 8}";
    }

    private void Edit(FieldScenario candidate)
    {
        content = content.Edit(candidate);
        game = new FieldSession(content);
        board.Configure(FieldStage.From(candidate), false);
        Refresh();
    }

    private void Place(int x, int z) => Guard(() =>
    {
        var unit = Draft.Roster[selectedIndex];
        var layer = Draft.UnitCatalog.First(t => t.Id == unit.Type).Layer;
        var point = FieldDomain.At(Draft.Map, Draft.Regions, layer, x, z, unit.Position.Y);
        Edit(Draft with { Roster = Draft.Roster.SetItem(selectedIndex, unit with { Position = point }) });
        Notify($"{unit.Id}    X {x}   Y {point.Y}   Z {z}");
    });

    private void BuildRulesTab()
    {
        Text(body, "公開された課題に到着すると得点。\n緑のひし形が通常、金がボーナスです。", 0, 0, 320, 65, 15);
        Field(body, "制限時間   /   秒", "duration", Draft.TimeLimitSeconds, 83, 0, 153);
        Field(body, "目標得点", "limit", Draft.ScoreRule.Limit, 83, 166, 154);
        Field(body, "通常", "regular", Draft.ScoreRule.CollectPoints, 171, 0, 153);
        Field(body, "ボーナス", "bonus", Draft.ScoreRule.BonusPoints, 171, 166, 154);
        Button(body, "得点設定を適用", 0, 265, 320, 44, () => Guard(() =>
        {
            int duration = Value("duration", 1, 3600);
            if (Draft.Tasks.Any(t => t.OpensAt > duration * FieldScenario.TickHz))
                throw new ValidationError("INPUT", "課題の公開が制限時間を超えます。制限時間を延ばしてください");
            Edit(Draft with
            {
                TimeLimitSeconds = duration,
                ScoreRule = Draft.ScoreRule with
                {
                    Limit = Value("limit", 1, 100000), CollectPoints = Value("regular", 1, 1000),
                    BonusPoints = Value("bonus", 1, 1000)
                }
            });
            Notify("試合設定を適用しました");
        }));
        Text(body, "同着時    " + (Draft.ScoreRule.Simultaneous == "share" ? "各陣営に加点" : "陣営 ID の昇順で 1 陣営に加点"), 0, 315, 320, 32, 15, Muted);
        Text(body, $"現地時刻    {Draft.Environment.Hour:00}:00     {Weather(Draft.Environment)}", 0, 350, 320, 30, 15, Muted);
        phaseSettings = Button(body, "", 0, 389, 320, 42, PhaseOptions, 16);
        placementSettings = Button(body, "", 0, 439, 320, 42, PlannerOptions, 16);
        providerSettings = Button(body, "LLM 接続   OpenAI / Ollama", 0, 489, 320, 44, ProviderOptions, 16, true);
        RefreshPlacement();
    }

    private void RefreshPlacement()
    {
        int total = Draft.Teams.Count(t => t.Placement == "localLlm");
        placementSettings.Text = total > 0 ? $"初期配置    LLM  {total} 陣営   →" : "初期配置・モデル設定   →";
        phaseSettings.Text = Draft.PhaseTimesSeconds.IsEmpty ? "作戦フェーズ    無効   →" : $"作戦フェーズ    予定 {Draft.PhaseTimesSeconds.Length} 回   →";
    }

    private void RefreshSetup()
    {
        var u = Draft.Roster[selectedIndex];
        var type = Draft.UnitCatalog.First(t => t.Id == u.Type);
        selection.Text = $"{Short(selected, 8)}   /   {Short(content.NameOf(type), 8)}";
        Tint(selection, new Color(Draft.Teams.First(t => t.Id == u.Team).Color).Lightened(.43f));
        detail.Text = $"X {u.Position.X}   Y {u.Position.Y}   Z {u.Position.Z}";
        conditions.Text = $"{Draft.TimeLimitSeconds} 秒    /    {Draft.ScoreRule.Limit} 点先取    /    {Draft.Teams.Length} 陣営";
        if (page == 1) UpdatePlace();
        if (page == 2) RefreshPlacement();
    }
}
