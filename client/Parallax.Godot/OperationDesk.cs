using Godot;
using Parallax.Core.Operations;
using static Parallax.Client.Ui;

namespace Parallax.Client;

/// <summary>Only projected data enters the spectator surfaces. Simulation time never depends on the camera.</summary>
internal partial class OperationDesk : Control
{
    public Operation Game { get; private set; } = null!;
    public OperationStage Stage { get; private set; } = null!;
    private Action leave = null!;
    private OpView view = null!;
    private Control hud = null!;
    private OperationEditor? editor;
    private Control? modal;
    private bool resume, playing, busy, seekEncounter, resumeEncounter;
    // -1 shows the global projection, 0 and 1 are team projections, 2 is the selected individual.
    private float speed = 1;
    private int audience = -1, selected = -1, seekTo = -1;
    private ulong last;
    private double fraction;
    private double toastTime;

    public bool Running
    {
        get => playing;
        set
        {
            playing = value && Game.Phase != Phase.End;
            Stage.Playing = playing;
            last = Time.GetTicksUsec();
            if (!playing) fraction = 0;
            Stage.TickFraction = (float)fraction;
            Present();
        }
    }

    public void Initialize(Action exit)
    {
        leave = exit;
        MouseFilter = MouseFilterEnum.Ignore;
        Stage = Add(this, new OperationStage(), 0, 0, 1440, 900);
        FitScreen(SpectatorRect(GetViewport()));
        Stage.Initialize();
        Stage.Picked += i => Select(i, false);
        hud = Add(this, new Control { MouseFilter = MouseFilterEnum.Ignore }, 0, 0, 1440, 900);
        BuildHud();
        Start(new Operation(Formation.StandardV3()), true);
        // Start beside the first recon flight. F follows it without a roster search.
        BaseCamera(0, Domain.Air);
        int scout = Array.FindIndex(view.Units, u => u.Entry.Team == 0 && u.Service.Scout &&
            Catalog.Bodies[(int)u.Entry.Kind].Domain == Domain.Air);
        if (scout >= 0) Select(view.Units[scout].Index, false);
    }

    public void FitScreen(Rect2 bounds)
    {
        if (Stage == null) return;
        Stage.Position = bounds.Position;
        Stage.Size = bounds.Size;
    }

    private void Start(Operation game, bool run)
    {
        StopPlanner();
        if (Game != null) { StopObjectFollow(); Stage.Follow(-1); }
        Game = game;
        audience = selected = seekTo = -1;
        seekEncounter = false;
        nextBase = 0;
        fraction = 0;
        timeline.MaxValue = game.Scenario.Seconds * 10;
        toast.Visible = false;
        ChangeSpeed(1);
        Highlight(tabs, 0);
        Running = run;
    }

    public void ShowHud(bool show)
    {
        Stage.Tags = hud.Visible = show;
        if (show) RefreshHud();
    }

    public void Present()
    {
        if (Game.Phase == Phase.End) playing = Stage.Playing = false;
        view = Game.View(audience is 0 or 1 ? audience : -1, audience == 2 ? selected : -1);
        Stage.Present(view);
        Stage.Mark(selected);
        if (hud.Visible) RefreshHud();
    }

    public void Select(int index, bool follow)
    {
        if (index < 0)
        {
            if (audience == 2)
            {
                Notify("個体視点です。別の視点に切り替えると選択を解除できます。");
                return;
            }
            selected = -1;
        }
        else
        {
            if (!Array.Exists(view.Units, u => u.Index == index)) return;
            selected = index;
        }
        Stage.Follow(follow ? selected : -1);
        Stage.Mark(selected);
        RefreshHud();
    }

    // Selecting a restricted perspective must also remove stale names, incident summaries and camera targets.
    private void Audience(int next)
    {
        if (seekEncounter) Toggle();
        StopObjectFollow();
        if (next == 2 && selected < 0)
        {
            if (view.Units.Length == 0) return;
            Select(view.Units[0].Index, true);
        }
        if (next is 0 or 1 && !view.Units.Any(u => u.Index == selected && u.Entry.Team == next))
        {
            selected = -1;
            Stage.Follow(-1);
        }
        audience = next;
        toast.Visible = false;
        Highlight(tabs, next + 1);
        Present();
        if (next == 2) Stage.Follow(selected);
    }

    private void Follow()
    {
        if (selected < 0) { Roster(); return; }
        Stage.Follow(Stage.Following == selected ? -1 : selected);
    }

    private void Cycle(int direction)
    {
        if (view.Units.Length == 0) return;
        int index = Array.FindIndex(view.Units, u => u.Index == selected);
        if (index < 0 && direction < 0) index = 0;
        Select(view.Units[(index + direction + view.Units.Length) % view.Units.Length].Index, true);
    }

    private void ChangeSpeed(float value)
    {
        speed = value;
        Stage.Rate = value;
        Highlight(rates, Array.IndexOf(Speeds, value));
        last = Time.GetTicksUsec();
    }

    private void Toggle()
    {
        if (seekTo >= 0) { seekEncounter = false; seekTo = -1; Present(); return; }
        if (Game.Phase == Phase.End) { StopObjectFollow(); Game.Seek(0); }
        Running = !Running;
    }

    private void Jump(int tick)
    {
        Running = false;
        StopObjectFollow();
        seekEncounter = false;
        tick = Math.Clamp(tick, 0, Game.Scenario.Seconds * 10);
        seekTo = -1;
        if (tick < Game.Tick) Game.Seek(tick);
        else if (tick > Game.Tick && Game.Phase != Phase.End)
        {
            if (tick - Game.Tick > 12) seekTo = tick;
            else
            {
                Game.RunTo(ClipAtDecision(tick));
                if (Game.Tick < tick && DecisionDue) NotifyDecision();
            }
        }
        Present();
    }

    public override void _Process(double delta)
    {
        if (Game == null || !IsVisibleInTree()) return;
        if (request != null) { PollPlan(); return; }
        if (toast.Visible && (toastTime -= delta) <= 0) toast.Visible = false;
        if (editor != null || modal != null) return;

        ulong now = Time.GetTicksUsec();
        int previous = Game.Tick;
        if (seekTo >= 0)
        {
            // Scrubbing thousands of actors stays cancellable, even on software rendering.
            do
            {
                int from = Game.Tick;
                Game.RunTo(ClipAtDecision(Math.Min(seekTo, Game.Tick + 20)));
                if (seekEncounter && FindEvent(from)) return;
                if (DecisionDue)
                {
                    // Scrubbing cannot authorize an external call. Stop at the scheduled boundary.
                    seekEncounter = false;
                    seekTo = -1;
                    Present();
                    NotifyDecision();
                    return;
                }
            }
            while (Game.Tick < seekTo && Game.Phase != Phase.End && Time.GetTicksUsec() - now < 24000);
            if (Game.Tick >= seekTo || Game.Phase == Phase.End)
            {
                if (seekEncounter) Notify($"試合終了までに新しい{EventLabel}はありませんでした。");
                seekEncounter = false;
                seekTo = -1;
            }
            Present();
        }
        else if (playing)
        {
            if (DecisionDue) { Decide(); return; }
            fraction += Math.Min(1.0, (now - last) / 1_000_000d) * 10 * speed;
            last = now;
            int ticks = (int)fraction;
            fraction -= ticks;
            Stage.TickFraction = (float)fraction;
            if (ticks > 0) Game.RunTo(ClipAtDecision(Math.Min(Game.Scenario.Seconds * 10, Game.Tick + ticks)));
            if (previous != Game.Tick) Present();
        }
        if (hud.Visible) CameraLabel();
    }

    public override void _UnhandledKeyInput(InputEvent input)
    {
        if (editor != null || input is not InputEventKey { Pressed: true, Echo: false } k) return;
        if (modal != null)
        {
            if (k.Keycode == Key.Escape)
            {
                if (request != null) CancelRequest();
                else if (!busy) CloseModal();
            }
            GetViewport().SetInputAsHandled();
            return;
        }
        switch (k.Keycode)
        {
            case Key.Space: Toggle(); break;
            case Key.Left: Jump(Game.Tick - 1); break;
            case Key.Right: Jump(Game.Tick + 1); break;
            case Key.Home: Jump(0); break;
            case Key.Z: ChangeSpeed(.1f); break;
            case Key.X: ChangeSpeed(.25f); break;
            case Key.C: ChangeSpeed(.5f); break;
            case Key.Key1: ChangeSpeed(1); break;
            case Key.Key2: ChangeSpeed(2); break;
            case Key.Key4: ChangeSpeed(4); break;
            case Key.Key8: ChangeSpeed(8); break;
            case Key.H: ShowHud(!hud.Visible); break;
            case Key.F: Follow(); break;
            case Key.B: CycleBase(); break;
            case Key.O: Stage.Overview(); break;
            case Key.G: Stage.Skim(); break;
            case Key.Pageup: Cycle(-1); break;
            case Key.Pagedown: Cycle(1); break;
            case Key.Tab: Roster(); break;
            case Key.Escape:
                if (seekTo >= 0) Toggle();
                else if (!hud.Visible) ShowHud(true);
                else leave();
                break;
            case Key.F11:
                GetWindow().Mode = GetWindow().Mode == Window.ModeEnum.Fullscreen
                    ? Window.ModeEnum.Windowed : Window.ModeEnum.Fullscreen;
                break;
            default: return;
        }
        GetViewport().SetInputAsHandled();
    }
}
