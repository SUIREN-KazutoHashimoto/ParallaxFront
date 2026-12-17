using System.Collections.Immutable;
using Parallax.Adapters;
using Parallax.Adapters.Fields;
using Parallax.App;
using Parallax.App.Fields;
using Parallax.App.Planning;
using Parallax.Core;
using Parallax.Core.Fields;

namespace Parallax.Tests.Fields;

public sealed class PhaseSessionTests
{
    // The rover reaches two simultaneously available posts on its first action tick, just after p1.
    private static FieldContent Course(Sandbox box, string left = "manual", string right = "manual")
    {
        var content = new FieldLibrary(Sandbox.Input("content"), box.At("home")).BuiltIn("integrated");
        var map = FieldGenerator.Empty(12, 12);
        return content.Edit(map with
        {
            TimeLimitSeconds = 4, PhaseTimesSeconds = [1, 2, 3, 4],
            ScoreRule = new(2, 7, 100, "share"),
            Teams = [map.Teams[0] with { Phase = left }, map.Teams[1] with { Phase = right }],
            Roster = [new("West", "A", "rover", new(1, 1, 2), false, 0, 11),
                new("East", "B", "rover", new(10, 1, 2), false, 15, 11)],
            Tasks = [new("OnlyOnBoard", "bonus", "ground", 2, 2, 3),
                new("Standard", "collect", "ground", 2, 2, 0),
                new("Later", "collect", "ground", 4, 2, 25)]
        });
    }

    private static string Hash(SurveyState state) => JsonData.Digest(JsonData.Write(state));

    [Fact]
    public void FreezeAllViewsRejectStaleAnswersAndResumeOnTheNextTick()
    {
        using var box = new Sandbox();
        var game = new FieldSession(Course(box));
        game.Play();
        game.SetSpeed(4);
        game.Advance(TimeSpan.FromDays(1));
        Assert.Equal(10, game.Tick);
        Assert.Equal(Progress.PhasePending, game.Status);
        var first = Assert.IsType<PhaseQuestion>(game.Question);
        Assert.Equal("p1", first.PhaseId);
        Assert.Equal("A", first.View.TeamId);
        Assert.Equal<string>(["collect", "bonus"], first.View.PublicTasks);
        Assert.Equal<string>(["keep", "score", "bonus"], first.View.AllowedChoices);
        Assert.DoesNotContain("OnlyOnBoard", JsonData.Text(first.View));
        var ten = game.State;
        Assert.Throws<ValidationError>(() => game.AnswerManual(first, "other"));
        Assert.Throws<ValidationError>(() => game.AnswerManual(first with { }, "bonus"));
        Assert.Throws<ValidationError>(() => game.AnswerModel(first, new("bonus", "ok")));
        game.AnswerManual(first, "bonus");
        Assert.Throws<ValidationError>(() => game.AnswerManual(first, "score"));
        game.Play();
        game.Advance(TimeSpan.FromHours(1));
        game.Pause();
        game.Finish();
        Assert.Throws<InvalidOperationException>(() => game.SingleStep());
        Assert.Empty(game.Inputs);
        Assert.Same(ten, game.State);
        var second = game.Question!;
        Assert.Equal("B", second.View.TeamId);
        Assert.Empty(second.View.PublicTasks);
        Assert.DoesNotContain("OnlyOnBoard", JsonData.Text(second.View));
        Assert.Equal("score", second.View.Policy);
        game.AnswerManual(second, null);
        Assert.Same(ten, game.State);
        Assert.Equal(Progress.Running, game.Status);
        Assert.Equal(11, Assert.Single(game.Inputs).ApplyTick);
        Assert.Equal("skip", game.Inputs[0].Choices[1].Reason);
        game.Advance(TimeSpan.FromMilliseconds(24));
        Assert.Equal(10, game.Tick);
        game.Advance(TimeSpan.FromMilliseconds(1));
        Assert.Equal(11, game.Tick);
        Assert.Equal("score", ten.Teams[0].Policy);
        Assert.Equal("bonus", game.State.Teams[0].Policy);
        Assert.Equal(7, game.State.Teams[0].Score);
        Assert.Equal(2, game.State.Collected.Length);
        Assert.Equal(7, Assert.Single(game.Events, e => e.Reason == "point").Points);
        Assert.DoesNotContain(game.Observe(new(Perspective.Team, "B")).History, e => e.TeamId == "A");
        Assert.Contains(game.Observe(new(Perspective.Unit, "West")).History, e => e.Reason == "policy-ok" && e.After == "bonus");
    }

    [Fact]
    public void SingleStepStopsForInputAndReturnsToPauseAfterEveryAnswer()
    {
        using var box = new Sandbox();
        var game = new FieldSession(Course(box, "manual", "keep"));
        game.Play();
        game.Advance(TimeSpan.FromMilliseconds(900));
        game.Pause();
        game.SingleStep();
        Assert.Equal(Progress.PhasePending, game.Status);
        game.AnswerManual(game.Question!, "score");
        Assert.Equal(Progress.Paused, game.Status);
        game.Advance(TimeSpan.FromMinutes(99));
        Assert.Equal(10, game.Tick);
        game.SingleStep();
        Assert.Equal(2, game.State.Teams[0].Score);
        Assert.Equal(Progress.Paused, game.Status);
        while (game.Result == null)
        {
            game.SingleStep();
            if (game.Question is { } ticket) game.AnswerManual(ticket, "keep");
        }
        Assert.Equal(Progress.Finished, game.Status);
        Assert.Equal(40, game.Tick);
        Assert.Equal(3, game.Inputs.Count);
        Assert.Null(game.Question);
    }

    [Theory]
    [InlineData("score", 2)]
    [InlineData("keep", 2)]
    [InlineData("bonus", 7)]
    public void NoDoubleCountingAndEndWinsOverPhase(string choice, int points)
    {
        using var box = new Sandbox();
        var course = Course(box);
        var game = new FieldSession(course.Edit(course.Draft with
        {
            ScoreRule = new(2, 7, 1, "share"),
            Roster = [.. course.Draft.Roster.Select(u => u with { ReadyTick = 20 })]
        }));
        game.Finish();
        Assert.Equal(10, game.Tick);
        game.AnswerManual(game.Question!, choice);
        game.AnswerManual(game.Question!, "keep");
        game.Finish();
        Assert.Equal(new SurveyResult(20, "score", "A"), game.Result);
        Assert.Single(game.Inputs);
        Assert.Equal(points, game.State.Teams[0].Score);
        Assert.Null(game.Question);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(0)]
    public void SeekFromPersistedDecisionsBeforeAndAfterNoticeDelivery(int speed)
    {
        using var box = new Sandbox();
        var course = Course(box);
        var match = new FieldSession(course);
        var writer = new FieldRecording(box.At("test-run"), match);
        List<string> states = [Hash(match.State)];
        match.Committed += frame => states.Add(Hash(frame.State));
        match.SetSpeed(Math.Max(speed, 1));
        match.Play();
        while (match.Result == null)
        {
            if (match.Question is { } ticket)
                match.AnswerManual(ticket, ticket.View.TeamId == "A" && ticket.PhaseId == "p1" ? "bonus" : "keep");
            else if (speed == 0) match.Finish();
            else match.Advance(TimeSpan.FromMilliseconds(213));
        }
        Assert.Equal(41, states.Count);
        Assert.Equal(3, match.Inputs.Count);
        Assert.Equal("bonus", match.Inputs.Last().Choices.First().Applied);
        Assert.Equal(Enumerable.Range(0, match.Events.Count).Select(t => (long)t), match.Events.Select(e => e.Sequence));
        writer.Commit();
        // A failed destination may be retried without asking for any of the answers again.
        FieldRecording.SaveFinished(box.At("retry"), match);
        Assert.Equal(JsonData.Text(match.Inputs), JsonData.Text(FieldRecording.Verify(box.At("retry")).Inputs));
        var recovered = FieldRecording.Verify(writer.Target);
        Assert.Equal(match.Id, recovered.Id);
        Assert.Equal(JsonData.Text(match.Events), JsonData.Text(recovered.Events));
        var ten = recovered.Checkpoints.Single(c => c.State.Tick == 10);
        Assert.NotEmpty(ten.State.Pending);
        Assert.Equal(0, ten.InputCursor);
        Assert.Equal(1, ten.NextPhaseIndex);
        Assert.Equal(20L, ten.NextPhaseTick);
        Assert.Equal("score", ten.State.Teams.First().Policy);
        var replay = recovered.Replay();
        foreach (int tick in new[] { 11, 18, 10, 20, 33, 39, 1, 15, 40, 9, 21, 30, 0 })
        {
            replay.Seek(tick);
            Assert.Equal(states[tick], Hash(replay.State));
            Assert.Equal(tick / 10 * 10, replay.RestoredTick);
            Assert.Null(replay.Question);
            if (tick < 40)
            {
                replay.SingleStep();
                Assert.Equal(states[tick + 1], Hash(replay.State));
            }
        }
        replay.Finish();
        Assert.Equal(states.Last(), Hash(replay.State));

        var permuted = new FieldSession(course.Edit(course.Draft with
        {
            Teams = [.. course.Draft.Teams.Reverse()], Roster = [.. course.Draft.Roster.Reverse()]
        }));
        var trace = new List<string> { Hash(permuted.State) };
        permuted.Committed += frame => trace.Add(Hash(frame.State));
        permuted.FinishRecorded(match.Inputs.Select(b => b with { Choices = [.. b.Choices.Reverse()] }).ToArray());
        Assert.Equal(states, trace);
        Assert.Equal(JsonData.Text(match.Inputs), JsonData.Text(permuted.Inputs));
        Assert.Equal(match.Events, permuted.Events);
    }

    [Fact]
    public async Task RejectManualWaitingBeforeAnyAdvanceAndAllowAnEndOnlySchedule()
    {
        using var box = new Sandbox();
        var course = Course(box, "manual", "localLlm");
        var game = new FieldSession(course);
        Assert.Equal("MANUAL_PHASE", (await Assert.ThrowsAsync<ValidationError>(() =>
            game.FinishAsync(null, TimeSpan.Zero))).Code);
        Assert.Equal(0, game.Tick);
        var simultaneous = new FieldSession(course.Edit(course.Draft with { PhaseTimesSeconds = [4] }));
        await simultaneous.FinishAsync(null, TimeSpan.Zero);
        Assert.Empty(simultaneous.Inputs);
        Assert.Equal(40, simultaneous.Tick);
    }
}
