#if DEBUG
using Godot;
using Parallax.Adapters;
using Parallax.Adapters.Fields;
using Parallax.App;
using Parallax.App.Fields;
using Parallax.App.Planning;
using Parallax.Core.Fields;

namespace Parallax.Client;

internal partial class FieldDesk
{
    private sealed class DelayedModel : IPhaseModel
    {
        public int Count;
        public RequestKey Key = null!;
        public TeamPhaseView View = null!;
        public readonly TaskCompletionSource<ModelReply<string>> Pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<ModelReply<string>> ChooseAsync(RequestKey key, TeamPhaseView input, CancellationToken token)
        {
            Count++;
            Key = key;
            View = input;
            return Count == 1 ? Pending.Task : Task.FromResult(new ModelReply<string>(key, "invalid"));
        }
    }

    private async Task CheckPhases(Action<Button> press, Action<bool, string> check, Func<string, Task> shot)
    {
        var source = library.BuiltIn("integrated");
        var map = FieldGenerator.Empty(14, 12);
        Prepare(source.Edit(map with
        {
            TimeLimitSeconds = 4, ScoreRule = new(2, 7, 50, "share"),
            Roster = [new("West", "A", "rover", new(2, 1, 4), false, 0, 11),
                new("East", "B", "rover", new(10, 1, 5), false, 15, 11)],
            Tasks = [new("OnlyOnBoard", "bonus", "ground", 3, 4, 3),
                new("Standard", "collect", "ground", 3, 4, 0),
                new("Later", "collect", "ground", 6, 2, 25)]
        }), true);
        press(pages[2]);
        press(phaseSettings);
        phaseModes[0].Select(1);
        phaseModes[1].Select(1);
        scheduleInput.Text = "2, 1";
        press(savePhases);
        check(dialog != null && Draft.PhaseTimesSeconds.IsEmpty, "Reject unordered times without modifying setup");
        toast.Visible = false;
        scheduleInput.Text = "1, 2, 4";
        await shot("phase-setup");
        press(savePhases);
        check(Draft.Teams.All(t => t.Phase == "manual") && Draft.PhaseTimesSeconds.SequenceEqual([1, 2, 4]),
            "Set manual phases from preparation");
        press(start);
        game.Advance(TimeSpan.FromMilliseconds(900));
        Arrived();
        press(toggle);
        press(step);
        check(game.Tick == 10 && question?.View.TeamId == "A" && question.View.PublicTasks.Length == 2 &&
            game.Status == Progress.PhasePending && dialog?.GetChild<ColorRect>(0).Color.A == 1, "Opaque private answer at tick 10");
        press(policies[2]);
        await shot("phase-a");
        press(submitPolicy);
        check(question?.View.TeamId == "B" && question.View.PublicTasks.IsEmpty && game.Inputs.Count == 0,
            "Second team sees neither answer nor undelivered task");
        _UnhandledKeyInput(new InputEventKey { Pressed = true, Keycode = Key.Escape });
        game.Advance(TimeSpan.FromMinutes(1));
        check(dialog != null && game.Tick == 10 && game.State.Teams.All(t => t.Policy == "score"), "Cannot bypass the clock stop");
        await shot("phase-b");
        press(skipPolicy);
        check(game.Status == Progress.Paused && game.Tick == 10 && game.Inputs.Single().Choices[1].Reason == "skip",
            "Step mode returns to pause after skip");
        press(step);
        check(game.State.Teams[0] == new SurveyTeam("A", 7, "bonus"), "Selected scoring policy applied exactly once");
        press(fast);
        press(toggle);
        game.Advance(TimeSpan.FromSeconds(5));
        Arrived();
        check(game.Tick == 20 && question?.View.Policy == "bonus", "Previous policy retained, no clock debt");
        press(skipPolicy);
        press(submitPolicy);
        check(game.Status == Progress.Running, "Resume after last answer");
        game.Finish();
        Arrived();
        check(game.Inputs.Count == 2 && game.Tick == 40 && saved != null && dialog != null, "End wins over last phase");
        await shot("phase-result");
        press(showPolicies);
        await shot("phase-history");
        CloseDialog();
        SwitchTo(FieldRecording.Verify(saved!).Replay());
        timeline.Value = 10;
        check(game.RestoredTick == 10 && game.State.Pending.Length > 0 && game.Question == null, "Seek to committed phase with pending deliveries");
        press(step);
        check(game.State.Teams[0].Score == 7 && dialog == null && game.Tick == 11, "Replay consumes stored input, no questions");
        await shot("phase-replay");

        Prepare(content);
        local = new("");
        press(pages[2]);
        press(phaseSettings);
        phaseModes[0].Select(0);
        phaseModes[1].Select(2);
        press(savePhases);
        check(dialog != null && game.Status == Progress.Ready, "Request missing phase-only model before launch");
        modelName.Text = "test:local";
        press(acceptSettings);
        var model = new DelayedModel();
        simulatedPhase = model;
        press(start);
        game.Advance(TimeSpan.FromSeconds(4));
        Arrived();
        check(model.Count == 1 && model.View.TeamId == "B" && model.View.PublicTasks.IsEmpty && game.Tick == 10,
            "Phase-only model receives team view");
        await shot("phase-wait");
        model.Pending.SetResult(new(model.Key, "bonus"));
        for (int n = 0; n < 60 && game.Status == Progress.PhasePending; n++)
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        check(game.Status == Progress.Running && game.Tick == 10 && dialog == null, "One delayed decision resumes without clock jump");
        game.Finish();
        Arrived();
        ReadPhase();
        check(game.Tick == 20 && game.Inputs[1].Choices[1] is { Choice: "keep", Applied: "bonus", Reason: "invalid" },
            "Invalid later answer keeps the adopted policy");
        game.Finish();
        Arrived();
        press(showPolicies);
        await shot("phase-fallback");
        CloseDialog();
        var finished = FieldRecording.Verify(saved!).Replay();
        finished.Finish();
        check(JsonData.Text(finished.State) == JsonData.Text(game.State) && model.Count == 2 && phaseChat == null,
            "Two phases, no more calls during replay");
        simulatedPhase = null;
    }
}
#endif
