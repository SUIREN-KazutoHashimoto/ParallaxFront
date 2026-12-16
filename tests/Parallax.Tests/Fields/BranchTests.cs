using Parallax.Adapters;
using Parallax.Adapters.Fields;
using Parallax.App;
using Parallax.App.Fields;
using Parallax.Core.Fields;

namespace Parallax.Tests.Fields;

public sealed class BranchTests
{
    private static FieldSession Parent(Sandbox box, int limit = 100, string initial = "score")
    {
        var library = new FieldLibrary(Sandbox.Input("content"), box.At("home"));
        var s = FieldGenerator.Empty(12, 12);
        var content = library.BuiltIn("integrated").Edit(s with
        {
            TimeLimitSeconds = 5, PhaseTimesSeconds = [1, 2, 4],
            Teams = [s.Teams[0] with { Phase = "manual" }, s.Teams[1] with { Phase = "localLlm" }],
            Roster = [new("A1", "A", "rover", new(1, 1, 2), true, 0, 11),
                new("B1", "B", "rover", new(8, 1, 4), true, 16, 11)],
            Tasks = [new("Collect", "collect", "ground", 2, 2, 0), new("Bonus", "bonus", "ground", 2, 2, 0),
                new("Another", "collect", "ground", 6, 4, 25)],
            ScoreRule = new(1, 5, limit, "share")
        });
        var match = new FieldSession(content, modelId: new string('a', 64));
        var store = new FieldRecording(box.At("parent"), match);
        while (match.Result == null)
        {
            match.Finish();
            while (match.Question is { } q)
            {
                if (q.Source == "manual") match.AnswerManual(q, q.View.Tick == 10 ? initial : q.View.Tick == 40 ? "score" : "keep");
                else match.AnswerModel(q, new("keep", "timeout"));
            }
        }
        store.Commit();
        return FieldRecording.Verify(box.At("parent"));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(3, 0)]
    [InlineData(10, 10)]
    [InlineData(15, 10)]
    [InlineData(20, 20)]
    [InlineData(39, 30)]
    [InlineData(49, 40)]
    public void RestoreAndBranchFromAnyTickWithoutMutatingTheParent(int at, int restore)
    {
        using var box = new Sandbox();
        var parent = Parent(box, initial: "keep");
        string before = JsonData.Text(parent.Inputs);
        var original = parent.Replay();
        original.Seek(at);
        var split = FieldRecording.Branch(original, at, "A", "bonus", box.At("child"));
        Assert.NotEqual(parent.Id, split.Id);
        Assert.Equal(parent.Id, split.Origin!.ParentId);
        Assert.Equal(parent.ModelId, split.ModelId);
        Assert.Equal(restore, split.Origin.RestoredTick);
        Assert.Equal(before, JsonData.Text(parent.Inputs));
        Assert.Equal(at, original.Tick);
        var child = FieldRecording.Verify(box.At("child"));
        Assert.Equal(JsonData.Text(split.Origin), JsonData.Text(child.Origin));
        var left = parent.Replay();
        var right = child.Replay();
        for (int i = 0; i <= at; i++)
        {
            Assert.True(FieldSession.SameState(left.State, right.State));
            left.SingleStep();
            right.SingleStep();
        }
        Assert.Equal("bonus", right.State.Teams[0].Policy);
        Assert.False(FieldSession.SameState(left.State, right.State));
        right.Seek(at);
        right.SingleStep();
        Assert.Equal("bonus", right.State.Teams[0].Policy);
        Assert.Null(right.Question);
        var result = FieldRecording.Compare(parent, child);
        Assert.Equal(at + 1, result.FirstDifferentTick);
        Assert.Equal(at <= 10 ? 11L : null, result.FirstScoreTick);
        Assert.Equal(at <= 10 ? 4 : 0, result.Teams[0].Delta);
        Assert.Equal(0, result.Teams[1].Delta);
        Assert.Equal(JsonData.Text(parent.State), JsonData.Text(FieldRecording.Verify(box.At("parent")).State));
        Assert.Equal(at < 40 ? "score" : "bonus", child.State.Teams[0].Policy);
        Assert.Null(FieldRecording.Compare(child, split).FirstDifferentTick);
    }

    [Fact]
    public void ForkCanReachFormerlyUnplayedPhasesAndNeverWaitsForMissingInput()
    {
        using var box = new Sandbox();
        var parent = Parent(box, 5, "bonus");
        Assert.Equal(11, parent.Tick);
        var child = FieldRecording.Branch(parent, 10, "A", "score", box.At("extended"));
        Assert.Equal(50, child.Tick);
        Assert.Equal(3, child.Inputs.Count);
        Assert.All(child.Inputs.Skip(1).SelectMany(b => b.Choices), c => Assert.Equal("keep", c.Source));
        var grandchild = FieldRecording.Branch(child, 24, "B", "bonus", box.At("extra"));
        Assert.Equal(11, grandchild.Origin!.RecordedUntil);
        Assert.Equal(2, grandchild.Origin.Changes.Length);
        Assert.Equal("bonus", FieldRecording.Verify(box.At("extra")).State.Teams[1].Policy);
        var delta = FieldRecording.Compare(grandchild, child);
        Assert.Equal(25, delta.FirstDifferentTick);
        Assert.Null(delta.FirstScoreTick);
    }

    [Fact]
    public void LaterExplicitChoicesAreRetainedAndRevisionsAtTheSameTickAreMerged()
    {
        using var box = new Sandbox();
        var parent = Parent(box);
        var first = FieldRecording.Branch(parent, 0, "A", "bonus", box.At("first"));
        Assert.Equal("score", first.State.Teams[0].Policy);
        Assert.Equal(1, first.State.Teams[0].Score);
        var second = FieldRecording.Branch(first, 0, "B", "bonus", box.At("second"));
        Assert.Equal(2, second.Origin!.Changes.Length);
        Assert.All(second.Inputs[0].Choices, c => Assert.Equal("branch", c.Source));
        var third = FieldRecording.Branch(second, 0, "A", "score", box.At("third"));
        Assert.Equal(2, third.Origin!.Changes.Length);
        Assert.Equal("score", third.Inputs[0].Choices[0].Applied);
        Assert.Equal("bonus", third.State.Teams[1].Policy);
        Assert.Equal(1, third.State.Teams[0].Score);
    }

    [Fact]
    public void RetainFrozenHistoryEvenIfTheParentEndedEarlyOrMovedAway()
    {
        using var box = new Sandbox();
        var parent = Parent(box, limit: 5);
        var branch = FieldRecording.Branch(parent, 10, "A", "bonus", box.At("shorter"));
        Assert.Equal(11, branch.Tick);
        Assert.Single(branch.Inputs);
        Assert.Equal(50, parent.Tick);
        Directory.Move(box.At("parent"), box.At("moved"));
        var replay = FieldRecording.Verify(box.At("shorter")).Replay();
        replay.Finish();
        Assert.Equal(branch.Result, replay.Result);
        Assert.Equal(5, replay.State.Teams[0].Score);
        Assert.Equal(parent.Id, replay.Origin!.ParentId);
    }

    [Theory]
    [InlineData(-1, "A", "bonus")]
    [InlineData(50, "A", "bonus")]
    [InlineData(51, "A", "bonus")]
    [InlineData(25, "Missing", "bonus")]
    [InlineData(25, "A", "keep")]
    [InlineData(25, "A", "bogus")]
    public void InvalidBranchIsRejectedBeforeCreatingTheOutput(int at, string side, string choice)
    {
        using var box = new Sandbox();
        var game = Parent(box);
        Assert.Throws<ValidationError>(() => FieldRecording.Branch(game, at, side, choice, box.At("unused")));
        Assert.False(Path.Exists(box.At("unused")));
        Assert.Throws<ValidationError>(() => FieldRecording.Branch(game, 0, "A", "bonus", box.At("parent/new/child")));
        Assert.False(Path.Exists(box.At("parent/new")));
    }
}
