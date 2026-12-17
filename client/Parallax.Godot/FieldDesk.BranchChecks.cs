#if DEBUG
using Godot;
using Parallax.Adapters;
using Parallax.Adapters.Fields;
using Parallax.App;
using Parallax.App.Fields;

namespace Parallax.Client;

internal partial class FieldDesk
{
    private async Task CheckBranches(Action<Button> press, Action<bool, string> check, Func<string, Task> shot)
    {
        async Task FinishWork()
        {
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            while (analysis != null && System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalSeconds < 15)
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            check(analysis == null && dialog != null && !toast.Visible, "Verified comparison available" + (toast.Visible ? " " + message.Text : ""));
        }

        var parentId = game.Id;
        string parent = saved!;
        var original = File.ReadAllBytes(Path.Combine(parent, "match.json"));
        SwitchTo(FieldRecording.Verify(parent).Replay());
        Select("West");
        timeline.Value = 9;
        press(toggle);
        press(branchSettings);
        check(game.Status == Progress.Paused && game.Tick == 9 && board.BlockInput && branchTeam.Selected == 0,
            "Pause at chosen tick with selected unit's team");
        branchTeam.Select(1);
        branchTeam.EmitSignal(OptionButton.SignalName.ItemSelected, 1L);
        branchTeam.Select(0);
        branchTeam.EmitSignal(OptionButton.SignalName.ItemSelected, 0L);
        press(branchChoices[1]);
        await shot("branch-setup");
        press(executeBranch);
        _UnhandledKeyInput(new InputEventKey { Pressed = true, Keycode = Key.Escape });
        check(analysis != null && board.BlockInput && dialog != null, "Block input during verification");
        await FinishWork();
        check(changePoints[0].Text.EndsWith("T9") && changePoints[1].Text.EndsWith("T10") && changePoints[2].Text.EndsWith("T11"),
            "Branch time, first state change, first score change");
        await shot("comparison");
        press(replaySecond);
        check(game.IsReplay && game.Tick == 11 && game.Origin?.ParentId == parentId && game.Origin!.Choice == "bonus" &&
            game.State.Teams[0].Score == 7 && saved != parent && game.Id != parentId && !board.BlockInput,
            "Open child at first score difference with new identity");
        await shot("branch-replay");
        var childId = game.Id;
        check(File.ReadAllBytes(Path.Combine(parent, "match.json")).SequenceEqual(original)
            && FieldRecording.Verify(saved!).Id == childId && FieldRecording.Verify(parent).State.Teams[0].Score == 2,
            "Both matches verify independently and parent is preserved");
        timeline.Value = game.LastTick;
        check(branchSettings.Disabled && game.Result != null && game.Question == null, "No branch after final tick or repeated phase question");
        press(last);
        await shot("branch-result");
        press(compareFromResult);
        await shot("branch-list");
        press(compareParent);
        await FinishWork();
        press(changePoints[1]);
        press(replayFirst);
        check(game.Id == parentId && game.Tick == 10 && game.State.Teams[0].Policy == "score" && saved == parent,
            "Return to parent at selected first change");
        press(step);
        check(game.State.Teams[0].Score == 2 && phaseChat == null, "Parent scores two without model access");
        press(last);
        press(candidates.Single(b => b.Text.Contains(childId.ToString("N")[..12], StringComparison.Ordinal)));
        await FinishWork();
        press(changePoints[0]);
        press(replaySecond);
        check(game.Id == childId && game.Tick == 9 && game.Status == Progress.Paused,
            "Select child by catalog and jump to branch point");
        press(branchSettings);
        press(branchChoices[1]);
        press(executeBranch);
        await FinishWork();
        check(changePoints[1].Disabled && changePoints[2].Disabled && !changePoints[0].Disabled,
            "Identical branch shows no differences");
        CloseDialog();
        game.Finish();
        check(game.State.Teams[0].Score == 7 && game.Result != null, "Finish branch from restored point");
    }
}
#endif
