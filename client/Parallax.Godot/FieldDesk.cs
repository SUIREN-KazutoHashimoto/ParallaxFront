using System.Diagnostics;
using Godot;
using Parallax.Adapters;
using Parallax.Adapters.Fields;
using Parallax.App;
using Parallax.App.Fields;
using Parallax.Core;
using Parallax.Core.Fields;
using static Parallax.Client.Ui;
using static Godot.HorizontalAlignment;

namespace Parallax.Client;

internal partial class FieldDesk : Control
{
    private FieldLibrary library = null!;
    private FieldContent content = null!;
    private FieldScenario Draft => content.Draft;
    private FieldSession game = null!;
    private SurveyView view = null!;
    private FieldRecording? writer;
    private string? saved;
    private Perspective perspective;
    private string selected = "";
    private int selectedIndex, page;
    private bool setup, manualClock, expanded;
    private Action leave = null!;
    private long lastUpdate;
    private FieldBoard board = null!;
    private Control panels = null!, cameraBar = null!, side = null!, lower = null!, body = null!;
    private Control? dialog;
    private Label heading = null!, mapConditions = null!, clock = null!, cameraStatus = null!, score = null!, status = null!;
    private Label strip = null!, message = null!, title = null!;
    private Panel toast = null!;
    private Button follow = null!, fly = null!, skim = null!, overview = null!, back = null!, manage = null!, records = null!;
    private Button start = null!, tags = null!;
    private double messageTime;
    private CameraMode? lastMode;
    private readonly List<Button> pages = [];

    public void Initialize(FieldLibrary source, FieldContent candidate, bool controlled, Action exit)
    {
        library = source;
        leave = exit;
        manualClock = controlled;
        Rect(this, 0, 0, 1440, 900, Ink);
        board = Add(this, new FieldBoard(), 24, 96, 1016, 545);
        board.Initialize();
        board.CameraChanged += CameraInfo;
        board.Picked += Select;
        board.Stroke += TraceStroke;
        board.EndStroke += CommitStroke;
        board.GroundPicked += (x, z) => { if (setup && page == 1) Place(x, z); };
        GetWindow().FocusExited += board.EndLook;
        panels = Add(this, new Control { MouseFilter = MouseFilterEnum.Ignore }, 0, 0, 1440, 900);
        Header();
        Toolbar();
        BuildDuel();
        side = Card(panels, 1056, 96, 360, 780, Surface, Line);
        lower = Card(panels, 24, 716, 1016, 160, Surface, Line);
        strip = Text(this, "", 24, 835, 1392, 46, 16, White, Bold, Center);
        strip.AddThemeStyleboxOverride("normal", Style(new("101712de")));
        strip.Visible = false;
        toast = Card(this, 80, 565, 900, 54, Ink, Mint);
        message = Text(toast, "", 15, 4, 870, 46, 16, Mint, Bold, Center);
        toast.Visible = false;
        Prepare(candidate, true);
    }

    private static void Clear(Node parent)
    {
        foreach (var child in parent.GetChildren())
        {
            parent.RemoveChild(child);
            child.QueueFree();
        }
    }

    private void Header()
    {
        Rect(panels, 0, 0, 1440, 78, Surface);
        Rect(panels, 0, 77, 1440, 1, Line);
        Add(panels, new TextureRect
        {
            Texture = GD.Load<Texture2D>("res://mark.svg"), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize
        }, 22, 13, 51, 51);
        Text(panels, "PARALLAX", 84, 16, 165, 46, 24, White, Bold);
        Text(panels, "FRONT", 232, 16, 109, 46, 24, Mint, Bold);
        heading = Text(panels, "", 346, 8, 194, 34, 17, White, Bold);
        heading.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        heading.MouseFilter = MouseFilterEnum.Stop;
        mapConditions = Text(panels, "", 346, 40, 194, 27, 14, Muted);
        score = Text(panels, "", 546, 12, 290, 54, 22, White, Bold, Center);
        score.MouseFilter = MouseFilterEnum.Stop;
        Card(panels, 842, 15, 177, 48, Ink, Line, 8);
        status = Text(panels, "", 845, 15, 82, 48, 14, Mint, Bold, Center);
        clock = Text(panels, "", 925, 15, 89, 48, 19, White, Mono, Center);
        back = Button(panels, "直線コース", 1056, 18, 121, 42, Back, 15);
        manage = Button(panels, "MOD", 1187, 18, 86, 42, () => Guard(() => Catalog(false)), 15);
        records = Button(panels, "記録を開く", 1283, 18, 133, 42, () => Guard(() => Catalog(true)), 15);
    }

    private static string Weather(Lighting light) => light.Weather switch
    {
        "rain" => "雨", "haze" => "かすみ", _ => "晴れ"
    };

    private void MapTitle(FieldScenario scenario, string name)
    {
        var light = scenario.Environment;
        var kind = scenario.Generation.Preset switch { "sea" => "海上", "ground" => "地上", _ => "統合" };
        heading.Text = heading.TooltipText = name switch
        {
            "arena" when ArenaMap => "海峡模擬戦",
            "exercise" when ExerciseMap => "海峡合同演習",
            _ => name
        };
        mapConditions.Text = $"{kind}    /    {light.Hour:00}:00   {Weather(light)}";
    }

    private void Scores()
    {
        // Leave room for the clock even with eight teams and six-digit scores.
        var teams = view.Teams;
        var all = string.Join("\n", teams.Select(t => $"{t.Id}    {t.Score}"));
        if (score.TooltipText == all) return;
        score.TooltipText = all;
        for (int count = Math.Min(teams.Length, 3); count > 0; count--)
        {
            var label = string.Join("    ", teams.Take(count).Select(t => $"{Short(t.Id, 4)}  {t.Score:00}"))
                + (count < teams.Length ? $"   +{teams.Length - count}" : "");
            int size = 22;
            while (size > 15 && Bold.GetStringSize(label, fontSize: size).X > score.Size.X) size--;
            if (count > 1 && Bold.GetStringSize(label, fontSize: size).X > score.Size.X) continue;
            if (score.GetThemeFontSize("font_size") != size) score.AddThemeFontSizeOverride("font_size", size);
            score.Text = label;
            return;
        }
    }

    private void Toolbar()
    {
        var p = cameraBar = Card(panels, 24, 641, 1016, 59, Surface, Line, 1);
        fly = Button(p, "自由", 10, 10, 73, 39, board.FreeCamera, 15, tooltip: "WASD  移動    Q / E  上下    Ctrl＋5〜9  視点を保存    5〜9  呼び出し    Shift＋5〜9  滑らかに移動");
        Button(p, "接近  R", 91, 10, 86, 39, () => board.Visit(false), 15, tooltip: "選択した駒のそばに移動します");
        overview = Button(p, "俯瞰", 185, 10, 74, 39, board.Overview, 15);
        follow = Button(p, "追従  F", 267, 10, 92, 39, () => board.Visit(true), 15);
        tags = Button(p, "ラベル", 367, 10, 90, 39, () =>
        {
            board.SetLabels(!board.ShowTags);
            Paint(tags, board.ShowTags);
            RefreshDuel();
        }, 15, tooltip: "名前・課題・競技用の表示を切り替えます。L キーで選択中の駒だけに絞れます。");
        Paint(tags, true);
        Button(p, "拡大  Tab", 465, 10, 114, 39, () => Expand(true), 15);
        skim = Button(p, "地表  G", 587, 10, 89, 39, board.Skim, 15, tooltip: "地表・海面からの高さを保って移動します。Q / E で高さ変更、G でもう一度自由に");
        cameraStatus = Text(p, "", 682, 9, 323, 40, 14, Mint, Mono, Right);
    }

    private void SetFocusLabels(bool enabled)
    {
        board.FocusLabels = enabled;
        tags.Text = enabled ? "単体 L" : "ラベル";
        board.SetLabels(true);
        Paint(tags, true);
        RefreshDuel();
    }

    private void CameraInfo()
    {
        if (game == null) return;
        var rig = board.Rig;
        if (lastMode != rig.Mode)
        {
            lastMode = rig.Mode;
            Paint(fly, rig.Mode == CameraMode.Free);
            Paint(skim, rig.Mode == CameraMode.Surface);
            Paint(follow, rig.Mode == CameraMode.Follow);
            Paint(overview, rig.Mode == CameraMode.Overview);
        }
        cameraStatus.Text = $"{(board.Underwater ? "SUB  " : "")}HDG {rig.Heading:000}°   AGL {rig.Clearance} m   ×{rig.ZoomLevel:0.0} ";
        if (tour != null)
        {
            FlightInfo();
            return;
        }
        string time = EditingMap ? $"X {editX}   Z {editZ}" : $"T{game.Tick:0000}";
        strip.Text = $"{Short(heading.Text, 20)}     {score.Text}      {time}       {cameraStatus.Text}       WASD 移動   Q / E 上下   G 地表   M 音   H 表示   Tab 戻る";
    }

    internal void FitScreen(Rect2 bounds)
    {
        if (!expanded || board.GetParent() != this) return;
        board.Position = bounds.Position;
        board.Size = bounds.Size;
        strip.Position = new Vector2(24, bounds.End.Y - 65);
    }

    private void Expand(bool value, bool clean = false)
    {
        GetViewport().GuiReleaseFocus();
        board.EndLook();
        expanded = value;
        panels.Visible = !value;
        strip.Visible = value && !clean;
        board.Clean = value && clean;
        board.SetLabels(board.ShowTags);
        if (value) FitScreen(SpectatorRect(GetViewport()));
        else
        {
            board.Position = new(24, 96);
            board.Size = new(1016, 545);
        }
        board.QueueRedraw();
        CameraInfo();
    }

    private void Back()
    {
        if (EditingMap) { DiscardEditor(); return; }
        if (setup) { board.EndLook(); leave(); }
        else if (game.Result != null || game.IsReplay) Prepare(content);
        else
        {
            Pause();
            var p = Modal("準備に戻る", "進行中の試合は中断されます。未完了の記録は再生できません。", 620, 228);
            Button(p, "観戦を続ける", 25, 146, 260, 53, () => { CloseDialog(); Play(); });
            Button(p, "中断する", 330, 146, 260, 53, () => { CloseDialog(); Prepare(content); });
        }
    }

    private bool ArenaMap => Draft.ScenarioId == "arena" && content.Lock.Packs.Any(p => p.Id == "pf.arena");
    private bool ExerciseMap => ArenaMap || Draft.ScenarioId == "exercise" && content.Lock.Packs.Any(p => p.Id == "pf.exercise");

    private void Prepare(FieldContent candidate, bool reset = false)
    {
        var preview = new FieldSession(candidate);
        StopPhases();
        ReleasePlanner();
        if (reset || !ReferenceEquals(candidate, content)) providerSetup = null;
        EndEditor();
        if (expanded) Expand(false);
        if (dialog != null) CloseDialog();
        setup = true;
        ClearDuel();
        page = 0;
        content = candidate;
        game = preview;
        saved = null;
        writer = null;
        selected = Draft.Roster[0].Id;
        selectedIndex = 0;
        perspective = Perspective.All;
        board.Configure(FieldStage.From(Draft), reset);
        BuildSetup();
        Refresh();
        if (reset && ExerciseMap)
            board.Visit(true);
    }

    private void Select(string id)
    {
        if (EditingMap) return;
        int index = Draft.Roster.IndexOf(Draft.Roster.First(u => u.Id == id));
        if (index < 0) return;
        selected = id;
        selectedIndex = index;
        if (setup && page == 1) rosterPage = index / 8;
        Refresh();
    }

    private void Cycle(int delta)
    {
        if (EditingMap) { CycleEntity(delta); return; }
        int count = Draft.Roster.Length;
        int index = (selectedIndex + count + delta) % count;
        Select(Draft.Roster[index].Id);
    }

    private void Refresh()
    {
        var unit = Draft.Roster.First(u => u.Id == selected);
        view = game.Observe(new Audience(perspective, perspective == Perspective.Team ? unit.Team : selected), 40);
        board.Present(view, selected, game.Status == Progress.Running && !manualClock ? game.Speed : 0);
        MapTitle(Draft, Draft.ScenarioId);
        Scores();
        status.Text = setup ? "試合準備" : game.Result != null ? "終了" : game.IsReplay ? "再生" :
            game.Status == Progress.Running ? "観戦中" : "停止中";
        clock.Text = $"{(game.Limit - game.Tick) * .1:0.0}s";
        back.Text = setup ? "直線コース" : "準備へ";
        manage.Disabled = records.Disabled = !setup;
        if (setup) RefreshSetup();
        else RefreshMatch();
        CameraInfo();
    }

    private void Notify(string text, bool error = false)
    {
        toast.Visible = true;
        toast.MoveToFront();
        toast.AddThemeStyleboxOverride("panel", Style(Ink, error ? Red : Mint));
        message.Text = text;
        Tint(message, error ? Red : Mint);
        messageTime = error ? 6 : 3;
    }

    private void Guard(Action action)
    {
        try { action(); }
        catch (ValidationError e)
        {
            string reason = e.Code switch
            {
                "CAPACITY" => "配置できる連続した陸地・水域が足りません。サイズや陸地率を調整してください",
                "DOMAIN" => "この層では移動できない場所です",
                "OVERLAP" => "別の駒がいます。位置を変えてください",
                "INPUT" => e.Message,
                "CONTENT_CHANGED" => "作成元のパックが更新されています。元の版とデータを確認してください",
                "INITIAL_STATE" => "同じマップ・初期配置・ルールの記録を選んでください",
                "BRANCH_TIME" => "終了前の時刻を指定してください",
                "BRANCH_CHOICE" => "陣営と方針を選んでください",
                "PHASE_TIME" => "作戦時刻は制限時間内の正の整数を小さい順に指定してください",
                "ID" => "ID は英字で始まる英数字・ハイフン・下線で入力してください",
                "DUP_ID" => "この ID はすでに使われています",
                _ => $"{e.Code}   {Short(e.PackId ?? "", 20)}  {Short(e.File ?? "", 27)}   {Short(e.JsonPath ?? "", 22)}  設定を確認してください"
            };
            Notify(reason, true);
        }
        catch (ReplayError e) { Notify($"記録を復元できません   {Short(e.Target, 26)}  {e.Tick?.ToString() ?? ""}   互換性と破損を確認してください", true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        { Notify("読み書きできません。ファイル名・保存先の権限・空き容量を確認してください", true); }
    }

    public override void _Process(double delta)
    {
        if (toast.Visible && (messageTime -= delta) < 0) toast.Visible = false;
        if (tour != null)
        {
            if (!manualClock) RunFlight();
            return;
        }
        if (analysis != null) { ReadAnalysis(); return; }
        if (game?.Status == Progress.PhasePending) { ReadPhase(); return; }
        ReadPlacement();
        if (manualClock || game?.Status != Progress.Running) return;
        long previous = game.Tick;
        long now = Stopwatch.GetTimestamp();
        game.Advance(Stopwatch.GetElapsedTime(lastUpdate, now));
        lastUpdate = now;
        if (previous != game.Tick) Arrived();
    }

    public override void _UnhandledKeyInput(InputEvent input)
    {
        if (measuringView || input is not InputEventKey { Pressed: true, Echo: false } pressed) return;
        var key = pressed.Keycode;
        if (loadoutPreview != null)
        {
            if (key == Key.Escape) DismissPreview();
            GetViewport().SetInputAsHandled();
            return;
        }
        if (dialog != null) { if (key == Key.Escape && game.Status != Progress.PhasePending && analysis == null) CloseDialog(); return; }
        if (GetViewport().GuiGetFocusOwner() is LineEdit)
        {
            if (key == Key.Escape) GetViewport().GuiReleaseFocus();
            return;
        }
        if (EditingMap && pressed.CtrlPressed && key is Key.Z or Key.Y)
        {
            RestoreEdit(key == Key.Y || pressed.ShiftPressed);
            GetViewport().SetInputAsHandled();
            return;
        }
        if (board.CameraKey(pressed, text => Notify(text)))
        {
            GetViewport().SetInputAsHandled();
            return;
        }
        if (tour != null && key != Key.F11)
        {
            FlightControl(key);
            GetViewport().SetInputAsHandled();
            return;
        }
        switch (key)
        {
            case Key.Tab: Expand(!expanded); break;
            case Key.H: Expand(!(expanded && board.Clean), true); break;
            case Key.F11: GetWindow().Mode = GetWindow().Mode == Window.ModeEnum.Fullscreen ? Window.ModeEnum.Windowed : Window.ModeEnum.Fullscreen; break;
            case Key.Home: board.Overview(); break;
            case Key.L when !EditingMap: SetFocusLabels(!board.FocusLabels); break;
            case Key.R: board.Visit(false); break;
            case Key.F: if (board.Following) board.FreeCamera(); else board.Visit(true); break;
            case Key.Escape: if (expanded) Expand(false); break;
            case Key.Pageup: Cycle(-1); break;
            case Key.Pagedown: Cycle(1); break;
            case Key.Space when !setup: Toggle(); break;
            case Key.Right when !setup: Step(); break;
            case Key.Left when !setup && game.IsReplay: Seek(game.Tick - 1); break;
            case Key.T when !setup && game.IsReplay: JumpToTick(); break;
            case Key.Key1 when !setup: Speed(1); break;
            case Key.Key4 when !setup: Speed(4); break;
            default: return;
        }
        GetViewport().SetInputAsHandled();
    }
}
