using Godot;
using Parallax.Adapters;
using Parallax.App;
using Parallax.Core;
using static Parallax.Client.Ui;

namespace Parallax.Client;

public partial class Main : Node
{
    private Library library = null!;
    private Preparation setup = null!;
    private ProfileChoice choice = null!;
    private ProfileChoice? queued;
    private MatchSession? match;
    private MatchSession preview = null!;
    private MatchSession Active => match ?? preview;
    private ReplayStore? writer;
    private string? recording;
    private Perspective perspective;
    private string? selected;
    private Observation frame = null!;
    private bool manualClock;
    private bool showingResults;
    private bool editing => match == null;
    private Control root = null!;
    private Control? overlay;
    private BoardView board = null!;
    private Label notice = null!;
    private Panel toast = null!;
    private double noticeSeconds;
    private long lastUpdate;

    private Button arenaEnter = null!;
    private FieldDesk? fieldDesk;

    private void EnterFields() => EnterFields("integrated");

    private void EnterFields(string preset)
    {
        if (!editing || fieldDesk != null) return;
        var fields = library.Fields;
        var content = fields.BuiltIn(preset);
        board.EndLook();
        board.BlockInput = true;
        root.Visible = false;
        fieldDesk = Add(GetNode<CanvasLayer>("Hud"), new FieldDesk(), 0, 0, 1440, 900);
        fieldDesk.Initialize(fields, content, manualClock, LeaveFields);
    }

    private void LeaveFields()
    {
        fieldDesk?.QueueFree();
        fieldDesk = null;
        root.Visible = true;
        Refresh();
    }

    private void FitScreen()
    {
        var bounds = SpectatorRect(GetViewport());
        GetNode<CanvasLayer>("Hud").Offset = -bounds.Position;
        if (expanded) FitStage(bounds);
        operationDesk?.FitScreen(bounds);
        fieldDesk?.FitScreen(bounds);
    }

    public override void _Ready()
    {
        // A clean editor import opens the project theme before font files are available.
        ThemeDB.GetProjectTheme().SetFont("font", "TooltipLabel", GD.Load<Font>("res://fonts/NotoSansJP-Subset-Regular.otf"));
        Engine.MaxFps = 60;
        GetWindow().MinSize = new(960, 600);
        GetWindow().SizeChanged += FitScreen;
        FitScreen();
        root = Add(GetNode<CanvasLayer>("Hud"), new Control(), 0, 0, 1440, 900);
        Rect(root, 0, 0, 1440, 900, Ink);
        string? evidence = null;
#if DEBUG
        if (OS.GetCmdlineUserArgs() is ["--check-ui" or "--check-arena" or "--arena-stills" or "--arena-film" or "--flight-preview" or "--check-exercise"
            or "--exercise-film" or "--exercise-stills" or "--check-fields" or "--field-flight" or "--field-stills", var folder])
        {
            evidence = Path.GetFullPath(folder);
            if (Directory.Exists(evidence)) { GD.PrintErr("Evidence path already exists."); GetTree().Quit(2); return; }
            Directory.CreateDirectory(evidence);
            manualClock = true;
        }
#endif
        try
        {
            bool measure = OS.GetCmdlineUserArgs() is ["--measure-view", _];
            if (measure)
            {
                evidence = OS.GetCmdlineUserArgs()[1];
                OutputFiles.RequireUnused(evidence);
                evidence = Path.GetFullPath(evidence);
                Directory.CreateDirectory(evidence);
                manualClock = true;
            }
            library = new Library(evidence == null ? null : Path.Combine(evidence, "user"));
            choice = library.Standard;
            setup = new Preparation(choice.Resolve());
            BuildHeader();
            Button(root, "統合戦", 331, 19, 97, 42, () => Guard(OpenOperation), 15, true);
            BuildBoard();
            BuildSetup();
            BuildObserver();
            BuildControls();
            BuildResults();
            toast = Card(root, 218, 619, 650, 57, new("121813"), Mint, 9);
            notice = Text(toast, "", 14, 4, 622, 48, 16, Mint, Bold, HorizontalAlignment.Center);
            toast.Visible = false;
            Prepare();
            Guard(library.EnsureFolders);
            GD.Print($"Parallax Front {Product.Build} / {OS.GetName()} / {Active.Scenario.Id}");
            if (evidence == null && OS.GetCmdlineUserArgs() is [] or ["--operation", ..])
            {
                OpenOperation();
                return;
            }
            if (measure)
            {
                EnterFields();
                fieldDesk!.MeasureView(evidence!);
                return;
            }
#if DEBUG
            if (evidence != null)
            {
                if (OS.GetCmdlineUserArgs()[0] == "--check-arena") CheckArenaMenu(evidence);
                else if (OS.GetCmdlineUserArgs()[0] is "--arena-stills" or "--arena-film")
                {
                    EnterFields("arena");
                    fieldDesk!.CaptureArena(evidence, OS.GetCmdlineUserArgs()[0] == "--arena-stills");
                }
                else if (OS.GetCmdlineUserArgs()[0] == "--flight-preview") CaptureFlight(evidence);
                else if (OS.GetCmdlineUserArgs()[0] is "--field-flight" or "--field-stills" or "--check-exercise"
                    or "--exercise-film" or "--exercise-stills" or "--check-fields")
                {
                    EnterFields();
                    string flag = OS.GetCmdlineUserArgs()[0];
                    if (flag is "--exercise-film" or "--exercise-stills") fieldDesk!.CaptureExercise(evidence, flag == "--exercise-stills");
                    else if (flag == "--check-exercise") fieldDesk!.CheckExercise(evidence);
                    else if (flag == "--check-fields") fieldDesk!.Check(evidence);
                    else fieldDesk!.CaptureFlight(evidence, flag == "--field-stills");
                }
                else CheckUi(evidence);
            }
#endif
        }
        catch (Exception error)
        {
            GD.PrintErr($"Startup failed: {error}");
            Text(root, "起動できません。標準パックと配置先を確認してください。", 180, 390, 1080, 90, 26,
                Red, Bold, HorizontalAlignment.Center);
            SetProcess(false);
            if (evidence != null) GetTree().Quit(2);
        }
    }

    private void Guard(Action action)
    {
        try { action(); }
        catch (ValidationError e)
        {
            ShowNotice($"{e.Code}  {Short(e.PackId ?? "", 18)}  {Short(e.JsonPath ?? "", 24)}   配置や定義を確認してください", true);
        }
        catch (ReplayError e)
        {
            ShowNotice($"記録を再生できません   {Short(e.Target, 28)}   {e.Tick?.ToString() ?? ""}   互換性・破損を確認", true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        { ShowNotice("ファイルを開けません。保存先の権限と空き容量を確認してください", true); }
    }

    private void ShowNotice(string message, bool error = false)
    {
        notice.Text = message;
        Tint(notice, error ? Red : Mint);
        toast.AddThemeStyleboxOverride("panel", Style(Ink, error ? Red : Mint));
        toast.MoveToFront();
        toast.Visible = true;
        noticeSeconds = error ? 5 : 2.5;
    }

    private void Prepare()
    {
        if (expanded) Expand(false);
        toast.Visible = false;
        match = null;
        recording = null;
        writer = null;
        showingResults = false;
        if (queued != null)
        {
            var next = queued;
            queued = null;
            Guard(() => ApplyChoice(next));
        }
        UpdatePreview(true);
    }

    private void ApplyChoice(ProfileChoice next)
    {
        if (!editing)
        {
            next.Resolve();
            queued = next;
            ShowNotice($"次の試合に予約しました   {next.Title}");
            return;
        }
        setup.Select(next.Source, next.Read());
        choice = next;
        toast.Visible = false;
        UpdatePreview(true);
    }

    private void UpdatePreview(bool resetBoard)
    {
        preview = new MatchSession(setup.Content with { Draft = setup.Draft });
        perspective = Perspective.All;
        if (resetBoard)
        {
            selected = preview.Scenario.Units.Single(p => p.Team == "A").Id;
            board.Configure(preview.Scenario, preview.Content.Palette);
            board.Roadside();
        }
        Refresh();
    }

    private void Place(string id, int x)
    {
        if (!editing) return;
        selected = id;
        try
        {
            setup.Place(id, x);
            invalidOnSubmit = false;
            toast.Visible = false;
            UpdatePreview(false);
        }
        catch (ValidationError)
        {
            invalidOnSubmit = true;
            var unit = setup.Draft.Units.Single(u => u.Id == id);
            var max = unit.Layer == "ground" ? setup.Draft.Map.GroundMaxX : setup.Draft.Map.MaxX;
            ShowNotice($"{Short(id)} は X 0〜{max} に配置してください。目標との重複はできません", true);
            Refresh();
        }
    }

    private void Start()
    {
        if (!editing && match!.Result == null) return;
        if (queued != null) { Prepare(); return; }
        var game = new MatchSession(setup.Content with { Draft = setup.Draft });
        string path = library.Record(game.Id);
        var recordingWriter = new ReplayStore(path, game);
        writer = recordingWriter;
        recording = path;
        game.Play();
        lastUpdate = System.Diagnostics.Stopwatch.GetTimestamp();
        Enter(game);
    }

    private void Enter(MatchSession game)
    {
        match = game;
        showingResults = false;
        perspective = Perspective.All;
        selected = game.Scenario.Units.Single(p => p.Team == "B").Id;
        board.Configure(game.Scenario, game.Content.Palette);
        board.Overview();
        toast.Visible = false;
        Refresh();
    }

    private void OpenRecord(string path)
    {
        var verified = ReplayStore.Verify(path);
        recording = path;
        writer = null;
        Enter(verified.Replay());
    }

    private void RetrySave()
    {
        if (match == null || match.IsReplay || match.Result == null) return;
        string path = library.Record(match.Id) + "-" + Guid.NewGuid().ToString("N")[..8];
        var retry = new ReplayStore(path, match);
        retry.Commit();
        recording = path;
        writer = null;
        ShowNotice("記録を保存しました");
        Refresh();
    }

    private void Committed()
    {
        if (match?.Status == Progress.Finished)
        {
            showingResults = true;
            if (expanded) Expand(false);
            if (writer != null)
            {
                Guard(() =>
                {
                    writer.Commit();
                    writer = null;
                });
            }
        }
        Refresh();
    }

    private void PauseOrPlay()
    {
        if (match == null) return;
        lastUpdate = System.Diagnostics.Stopwatch.GetTimestamp();
        if (match.Status == Progress.Running) match.Pause();
        else if (match.Result == null) match.Play();
        else if (match.IsReplay) { match.Seek(0); showingResults = false; match.Play(); }
        else showingResults = true;
        Refresh();
    }

    private void Step()
    {
        if (match?.Status != Progress.Paused) return;
        match.SingleStep();
        Committed();
    }

    private void Seek(long tick)
    {
        if (match?.IsReplay != true) return;
        match.Seek(tick);
        showingResults = match.Result != null;
        Refresh();
    }

    private void SelectUnit(string? id)
    {
        selected = id;
        if (id == null) perspective = Perspective.All;
        Refresh();
    }

    private void View(Perspective kind)
    {
        perspective = kind;
        if (kind != Perspective.All) selected ??= Active.Scenario.Units[0].Id;
        Refresh();
    }

    private void Refresh()
    {
        var game = Active;
        var chosen = game.Scenario.Units.FirstOrDefault(p => p.Id == selected);
        var audience = new Audience(perspective, perspective == Perspective.Team ? chosen?.Team : selected);
        frame = game.Observe(audience);
        bool global = perspective == Perspective.All;
        board.Editing = editing;
        board.BlockInput = showingResults || overlay != null;
        board.InterpolationSeconds = .1f / game.Speed;
        board.Present(frame, selected, global, game.Status == Progress.Running && !manualClock);
        setupPanel.Visible = setupFooter.Visible = editing;
        observer.Visible = controls.Visible = !editing;
        results.Visible = showingResults;
        RefreshHeader();
        if (editing) RefreshSetup();
        else
        {
            RefreshObservation();
            RefreshControls();
            if (showingResults) RefreshResults();
        }
    }

    public override void _Process(double delta)
    {
        if (toast.Visible && (noticeSeconds -= delta) <= 0) toast.Visible = false;
        invalidOnSubmit = false;
        if (manualClock || match?.Status != Progress.Running) return;
        long previous = match.Tick;
        // Engine delta is capped on slow software renderers. Keep the simulation clock monotonic.
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        match.Advance(System.Diagnostics.Stopwatch.GetElapsedTime(lastUpdate, now));
        lastUpdate = now;
        if (previous != match.Tick) Committed();
    }

    public override void _UnhandledKeyInput(InputEvent input)
    {
        if (fieldDesk != null || operationDesk != null) return;
        if (input is not InputEventKey { Pressed: true, Echo: false } key) return;
        if (overlay != null)
        {
            if (key.Keycode == Key.Escape) CloseOverlay();
            return;
        }
        if (key.Keycode == Key.Tab && !showingResults) { Expand(!expanded); return; }
        if (key.Keycode == Key.H && !showingResults)
        {
            if (expanded && board.Clean) Expand(false);
            else Expand(true, true);
            return;
        }
        if (key.Keycode == Key.F11)
        {
            GetWindow().Mode = GetWindow().Mode == Window.ModeEnum.Fullscreen ? Window.ModeEnum.Windowed : Window.ModeEnum.Fullscreen;
            return;
        }
        if (!showingResults && GetViewport().GuiGetFocusOwner() is not LineEdit &&
            board.CameraKey(key, text => ShowNotice(text))) return;
        if (key.Keycode == Key.Home) board.Overview();
        if (key.Keycode == Key.R) board.Roadside();
        if (key.Keycode == Key.Escape)
        {
            if (expanded) { Expand(false); return; }
            if (showingResults) { showingResults = false; Refresh(); }
            else SelectUnit(null);
        }
        if (key.Keycode == Key.F) { if (board.Following) board.FreeCamera(); else board.Follow(); RefreshHeader(); }
        if (editing) return;
        switch (key.Keycode)
        {
            case Key.Space: PauseOrPlay(); break;
            case Key.Right: Step(); break;
            case Key.Left when match!.IsReplay: Seek(Math.Max(0, match.Tick - 1)); break;
            case Key.Key1: match!.SetSpeed(1); Refresh(); break;
            case Key.Key4: match!.SetSpeed(4); Refresh(); break;
        }
    }
}
