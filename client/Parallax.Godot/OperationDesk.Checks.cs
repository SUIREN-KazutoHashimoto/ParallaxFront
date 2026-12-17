#if DEBUG
using Godot;
using Parallax.Core.Operations;

namespace Parallax.Client;

internal partial class OperationDesk
{
    internal async Task<int> CheckDeskV3(Func<string,Task> capture)
    {
        var initial = Game;
        bool play = Running;
        int passed = 0;
        void Check(bool valid, string reason)
        {
            if (!valid) throw new InvalidOperationException("Operation v3 desk check failed: " + reason);
            GD.Print($"V3 desk check {++passed} at tick {Game.Tick} — {reason}");
        }

        Start(new Operation(Formation.StandardV3()), false);
        Check(view.V3 && view.V2 && planner == null && !settings.Disabled && events.All(b => !b.Disabled),
            "v3 planner and event controls");
        Check(logistics.All(row => row.Panel.Visible && row.Flight.Disabled) && view.Bases.Length == 6,
            "six sites and parked aircraft");
        foreach (var domain in new[] { Domain.Ground, Domain.Sea, Domain.Air })
        {
            BaseCamera(0, domain);
            Check(Stage.Altitude > 0 && Stage.Following < 0 && Stage.Camera.Position.X < 500, "west " + domain);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            await capture("base-" + domain);
        }
        Game.RunTo(60);
        Present();
        Check(!logistics[0].Flight.Disabled && view.Teams.All(t => t.Spent > 0), "operating costs accrue after departure");
        CycleAircraft(0);
        Check(view.Units.Any(u => u.Index == Stage.Following && u.Service.Scout) &&
            fields[1].Text.Contains("km/h") && fields[4].Text.Contains("pt/秒"), "follow scout and inspect speed and cost");
        Details();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await capture("sortie-detail");
        CloseModal();
        Audience(0);
        Check(logistics[0].Panel.Visible && !logistics[1].Panel.Visible, "hide rival spending");
        var eye = Stage.Camera.Position;
        BaseCamera(1, Domain.Ground);
        Check(eye == Stage.Camera.Position, "no jump to a hidden base");
        Audience(2);
        Check(logistics.All(row => !row.Panel.Visible), "no team spending in individual view");
        Audience(-1);
        Jump(0);
        Check(logistics.All(row => row.Flight.Disabled) && view.Teams.All(t => t.Spent == 0), "rewind logistics");
        Start(initial, play);
        Stage.Overview();
        return passed;
    }

    internal async Task<int> CheckDeskV2(Func<string,Task> capture)
    {
        var initial = Game;
        var originalSetup = configured;
        bool play = Running;
        int passed = 0;
        void Check(bool valid, string reason)
        {
            if (!valid) throw new InvalidOperationException("Operation desk check failed: " + reason);
            GD.Print($"Desk check {++passed} at tick {Game.Tick} — {reason}");
        }
        bool KeyEditable() => ((LineEdit)modal!.FindChild("ApiKey", true, false)).Editable;
        async Task WaitFrame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        async Task WaitUntil(Func<bool> done, string step)
        {
            GD.Print($"Desk waiting for {step} at tick {Game.Tick}");
            ulong start = Time.GetTicksMsec();
            while (!done())
            {
                if (Time.GetTicksMsec() - start > 20_000)
                    throw new TimeoutException($"Desk {step} at tick {Game.Tick}, running={playing}, " +
                        $"modal={modal != null}, pending={request?.Status}, seek={seekTo}");
                await WaitFrame();
            }
        }

        Start(new Operation(Formation.StandardV2()), false);
        Check(view.V2 && !view.V3 && planner == null && !settings.Disabled && logistics.All(row => !row.Panel.Visible),
            "v2 offline start");
        foreach (float rate in Speeds)
        {
            ChangeSpeed(rate);
            Check(speed == rate && Stage.Rate == rate, "playback speed");
        }
        foreach (var u in view.Units.DistinctBy(u => u.Entry.Kind))
        {
            var stats = Operation.EvaluateV2(u.Entry.Kind, u.Entry.Gear);
            Check(stats.Ammo == u.State.Ammo && stats.Medicine == u.State.Medicine && stats.Reserve == u.State.Reserve,
                "editor starting inventory " + u.Entry.Kind);
        }
        Select(0, false);
        Details();
        Check(modal != null && view.Units[0].Components.Any(c => c.Total > 0), "component details");
        await WaitFrame();
        CloseModal();
        ConfigurePlanner();
        Check(modal != null && request == null && KeyEditable(), "opening settings does not submit a request");
        busy = true;
        _UnhandledKeyInput(new InputEventKey { Keycode = Key.Escape, Pressed = true });
        CloseModal();
        Check(modal != null, "key update blocks escape and close");
        busy = false;
        CloseModal();

        // Zero budget is enforced before resolving credentials or opening any connection.
        var before = Game;
        Prepare(new([new("A", "placement", "openai", "desk-test")], [], [], MaxCalls: 0));
        await WaitUntil(() => request == null, "rejected placement");
        Check(Game == before && modal != null && planner == null, "atomic failed placement");
        CloseModal();
        Prepare(new([new("A", "phase", "openai", "desk-test"), new("B", "phase", "ollama", "desk-test")],
            [1], [], MaxCalls: 0));
        await WaitUntil(() => request == null, "phase setup");
        Check(Game != before && planner != null && Game.Tick == 0 && !playing, "placement ready");
        ConfigurePlanner();
        Check(!KeyEditable(), "protect credentials while OpenAI decisions remain");
        CloseModal();
        var live = Game;
        Prepare(new([new("A", "placement", "ollama", "desk-test")], [], [], MaxCalls: 0));
        await WaitUntil(() => request == null, "failed replacement");
        CloseModal();
        ConfigurePlanner();
        Check(Game == live && !KeyEditable(), "a rejected draft cannot unlock the current match");
        CloseModal();
        Jump(25);
        await WaitUntil(() => seekTo < 0, "phase boundary");
        Check(Game.Tick == 10 && DecisionDue && request == null && Game.Plans.Count == 0, "seek pauses before a phase");
        Toggle();
        await WaitUntil(() => request == null && !DecisionDue, "phase decision");
        Running = false;
        Check(Game.Plans.Count == 2 && Game.Plans.All(p => p.Reason == "limit" && p.Choice == "keep")
            && planner?.Calls == 0, "both teams keep policy without a call");
        ConfigurePlanner();
        Check(KeyEditable(), "unlock credentials after the last phase");
        CloseModal();
        Audience(0);
        Check(VisiblePlans().Single().Team == 0 && settings.Disabled && edit.Disabled && records.Disabled,
            "team perspective");
        Policies();
        await WaitFrame();
        CloseModal();
        Audience(2);
        Check(!VisiblePlans().Any() && policies.Disabled && events.All(b => b.Disabled), "individual perspective");
        Audience(-1);
        Jump(0);
        Check(!VisiblePlans().Any(), "future history hidden");
        Jump(10);
        Check(!DecisionDue && Game.Plans.Count == 2 && planner?.Calls == 0, "rewind does not call a model again");
        Start(Game, false);
        Check(planner == null && request == null, "replay has no live session");

        string[] kinds = ["plant", "throw", "launch"];
        // Warm up near the standard scenario's air and ground engagements, without rendering every tick.
        foreach (int i in new[] { 2, 1, 0 })
        {
            int start = i == 2 ? 200 : 1800;
            GD.Print($"Desk preparing {kinds[i]} at tick {start}");
            Game.Seek(start);
            Present();
            SeekObject(i);
            await WaitUntil(() => seekTo < 0, kinds[i]);
            Check(!playing && Stage.FollowingObject > 0 && view.ObjectEvents.Any(e =>
                e.Kind == kinds[i] && e.Tick == view.Tick && e.ObjectId == Stage.FollowingObject), "track " + kinds[i]);
            await WaitFrame();
            await capture(kinds[i]);
            Audience(0);
            Check(Stage.FollowingObject == -1 && !objectPanel.Visible && view.Objects.Length == 0,
                "switch clears " + kinds[i]);
            Audience(-1);
        }
        Start(new Operation(Formation.Standard()), false);
        Check(!view.V2 && settings.Disabled && events.All(b => b.Disabled), "v1 playback");
        configured = originalSetup;
        Start(initial, play);
        Stage.Overview();
        return passed;
    }
}
#endif
