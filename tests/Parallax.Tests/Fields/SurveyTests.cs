using Parallax.Adapters;
using Parallax.Core.Fields;

namespace Parallax.Tests.Fields;

public sealed class SurveyTests
{
    private static FieldUnit Rover(string id, string team, int x, int z = 1, int delay = 0, int ready = 0) =>
        new(id, team, "rover", new(x, 1, z), false, delay, ready);

    private static FieldScenario Field()
    {
        const int size = 12, count = size * size;
        var map = new FieldMap(size, size, 0, [.. Enumerable.Repeat(1, count)], [.. Enumerable.Repeat(true, count)]);
        return new(2, "test", FieldScenario.Rule, FieldScenario.Generator,
            new("integrated", size, size, 100, 2, 0, FieldScenario.Generator), 43, 1, map,
            new(map.Land, map.Land, 20, true, true),
            [new("A", "A", "#008800", "manual", "keep"), new("B", "B", "#ffa500", "manual", "keep")],
            [new("rover", "pf.survey:rover", "ground", "truck", "team", "collect-v1", 1),
             new("tilt", "pf.survey:tilt", "air", "vtol", "team", "collect-v1", 1),
             new("boat", "pf.survey:boat", "surface", "boat", "team", "collect-v1", 1),
             new("diver", "pf.survey:diver", "underwater", "sub", "team", "collect-v1", 1)],
            [Rover("az", "B", 2), Rover("za", "A", 0)], [], [new("post", "collect", "any", 1, 1, 0)],
            new(1, 4, 1, "share"), new(12, "clear"), []);
    }

    private static List<SurveyFrame> Play(FieldScenario scenario)
    {
        List<SurveyFrame> frames = [SurveyBoard.Initial(scenario)];
        while (frames[^1].State.Result == null && frames.Count <= scenario.TimeLimitSeconds * FieldScenario.TickHz)
            frames.Add(SurveyBoard.Step(scenario, frames[^1].State));
        Assert.NotNull(frames[^1].State.Result);
        return frames;
    }

    [Theory]
    [InlineData("share", 1, null)]
    [InlineData("first", 0, "A")]
    public void SameCellArrivalAwardsEachTeamAtMostOnce(string simultaneous, int scoreB, string? winner)
    {
        var s = Field();
        s = s with { Roster = s.Roster.Add(Rover("zz", "A", 1, 2)), ScoreRule = s.ScoreRule with { Simultaneous = simultaneous } };
        var end = Play(s)[1];
        Assert.All(end.State.Units, u => Assert.Equal(new Cell(1, 1, 1), u.Position));
        Assert.Equal(new SurveyResult(1, "score", winner), end.State.Result);
        Assert.Equal([1, scoreB], end.State.Teams.Select(t => t.Score));
        Assert.Single(end.State.Collected);
        Assert.Equal(1 + scoreB, end.Events.Count(e => e.Reason == "point"));
        Assert.Throws<InvalidOperationException>(() => SurveyBoard.Step(s, end.State));
    }

    [Theory]
    [InlineData("score", 1, "post")]
    [InlineData("bonus", 4, "extra")]
    public void ChangedPolicySelectsOneKindAtTheNextTick(string policy, int points, string chosen)
    {
        var s = Field();
        s = s with { Tasks = s.Tasks.Add(new("extra", "bonus", "any", 1, 1, 0)), ScoreRule = new(1, 4, 50, "share") };
        var start = SurveyBoard.Initial(s).State;
        var updated = start with { Teams = start.Teams.SetItem(0, start.Teams[0] with { Policy = policy }) };
        var frame = SurveyBoard.Step(s, updated);
        Assert.Equal("score", start.Teams[0].Policy);
        Assert.Equal(chosen, frame.State.Units.Single(u => u.Team == "A").TargetId);
        Assert.Equal([points, 1], frame.State.Teams.Select(t => t.Score));
        Assert.Equal(2, frame.State.Collected.Length);
        var next = SurveyBoard.Step(s, frame.State);
        Assert.DoesNotContain(next.Events, e => e.Reason == "point");
        Assert.Equal(frame.State.Teams, next.State.Teams.AsEnumerable());
    }

    [Fact]
    public void CompletionDoesNotChangeAnUninformedUnitOrLeakFutureNotices()
    {
        var s = Field() with
        {
            Roster = [Rover("A1", "A", 0), Rover("B1", "B", 4, delay: 3)],
            ScoreRule = new(1, 4, 50, "share")
        };
        var early = Play(s);
        var late = Play(s with { Roster = [Rover("A1", "A", 9), s.Roster[1]] });
        Assert.Single(early[1].State.Collected);
        Assert.Empty(early[2].State.Units[1].Known);
        for (int t = 0; t <= 3; t++)
            Assert.Equal(JsonData.Text(early[t].State.Units[1]), JsonData.Text(late[t].State.Units[1]));
        var stale = early[3].State.Units[1];
        Assert.Equal(3, stale.Position.X);
        Assert.Equal("open:post", stale.NoticeId);
        Assert.Equal(0, Assert.Single(stale.Known).Created);
        var informed = early[4].State.Units[1];
        Assert.Equal(3, informed.Position.X);
        Assert.Equal("closed", Assert.Single(informed.Known).Kind);
        Assert.Equal(2, late[4].State.Units[1].Position.X);
        Assert.Equal(new SurveyResult(10, "time", "A"), early[^1].State.Result);
    }

    [Fact]
    public void DelayedSameTickOpenAndCloseResolveInOrder()
    {
        var s = Field() with
        {
            Roster = [Rover("A1", "A", 1), Rover("B1", "B", 3, delay: 3)],
            Tasks = [new("post", "collect", "ground", 1, 1, 2)], ScoreRule = new(1, 4, 50, "share")
        };
        var frames = Play(s);
        Assert.Empty(frames[1].State.Pending);
        Assert.All(frames[1].State.Units, u => Assert.Empty(u.Known));
        Assert.Equal(["open", "closed"], frames[2].State.Pending.Select(n => n.Kind));
        Assert.Equal(["open:post", "closed:post"], frames[5].Events
            .Where(e => e.Reason == "received" && e.UnitId == "B1").Select(e => e.NoticeId));
        Assert.Equal("closed", Assert.Single(frames[5].State.Units[1].Known).Kind);
        Assert.Equal(3, frames[5].State.Units[1].Position.X);
    }

    [Fact]
    public void ReadyTimeAndIntervalsPreserveTheLastDecisionAndDoNotSpamEvents()
    {
        var s = Field();
        s = s with
        {
            Roster = [Rover("A1", "A", 0, ready: 4), Rover("B1", "B", 10, delay: 10)],
            UnitCatalog = s.UnitCatalog.SetItem(0, s.UnitCatalog[0] with { StepTicks = 3 }),
            Tasks = [new("post", "collect", "any", 3, 1, 2), new("other", "bonus", "any", 4, 1, 5)]
        };
        var frames = Play(s);
        Assert.Equal("not-ready", frames[3].State.Units[0].Reason);
        Assert.Equal([0, 0, 0, 0, 1, 1, 1, 2, 2, 2, 3], frames.Select(f => f.State.Units[0].Position.X));
        Assert.Equal(2, frames[5].State.Units[0].Known.Length);
        Assert.All(frames.Skip(4), f => Assert.Equal("toward-known", f.State.Units[0].Reason));
        Assert.Single(frames.SelectMany(f => f.Events), e => e.UnitId == "A1" && e.After == "move");
        Assert.Equal(new SurveyResult(10, "score", "A"), frames[^1].State.Result);
    }

    [Fact]
    public void GroundTakesShortestDetourOrReportsAnUnreachableTaskWhileAirCanPass()
    {
        var s = Field();
        s = s with
        {
            Roster = [Rover("A1", "A", 0), new("B1", "B", "tilt", new(0, 12, 1), false, 0, 10)],
            Tasks = [new("post", "collect", "any", 2, 1, 0)],
            Regions = s.Regions with { Ground = s.Regions.Ground.SetItem(13, false) }
        };
        var detour = Play(s);
        Assert.Equal(4, detour[^1].State.Tick);
        Assert.All(detour, f => Assert.True(FieldDomain.Contains(s.Map, s.Regions, "ground", f.State.Units[0].Position)));
        s = s with
        {
            Regions = s.Regions with { Ground = [.. Enumerable.Range(0, 144).Select(i => i % 12 != 1)] },
            Roster = [s.Roster[0], s.Roster[1] with { ReadyTick = 0 }]
        };
        var blocked = Play(s);
        Assert.Equal("unreachable", blocked[1].State.Units[0].Reason);
        Assert.Contains(blocked.SelectMany(f => f.Events), e => e.Reason == "unreachable" && e.NoticeId == "open:post");
        Assert.Equal(new SurveyResult(2, "score", "B"), blocked[^1].State.Result);
        Assert.Throws<ArgumentException>(() => SurveyBoard.Initial(s with { Roster = [Rover("bad", "A", 1)] }));
    }

    [Fact]
    public void SurfaceUnderwaterAndAirUseIndependentHeightsOnTheSameSea()
    {
        var s = Field() with
        {
            Map = new(12, 12, 0, [.. Enumerable.Range(0, 144).Select(i => i == 13 ? -3 : -8)],
                [.. Enumerable.Repeat(false, 144)]),
            Roster = [new("A1", "A", "boat", new(0, 0, 1), false, 0),
                new("A2", "A", "diver", new(0, -6, 1), false, 0),
                new("B1", "B", "tilt", new(0, 9, 1), false, 0)]
        };
        var frame = Play(s)[1];
        Assert.Equal([0, -2, 9], frame.State.Units.Select(u => u.Position.Y));
        Assert.All(frame.State.Units, u => Assert.True(FieldDomain.Contains(s.Map, s.Regions, u.Layer, u.Position)));
        Assert.Equal([1, 1], frame.State.Teams.Select(t => t.Score));
        Assert.Null(frame.State.Result!.Winner);
    }

    [Fact]
    public void OrderedReplayFromSerializedStatePreservesQueuesAndEventSequence()
    {
        var s = Field() with
        {
            Tasks = [new("x", "collect", "ground", 3, 3, 2), new("a", "collect", "ground", 2, 2, 2)],
            Roster = [Rover("B", "B", 3, delay: 10), Rover("A", "A", 0, delay: 2)],
            ScoreRule = new(1, 4, 50, "share")
        };
        var frames = Play(s);
        var reversed = Play(s with { Roster = [.. s.Roster.Reverse()], Teams = [.. s.Teams.Reverse()],
            Tasks = [.. s.Tasks.Reverse()], UnitCatalog = [.. s.UnitCatalog.Reverse()] });
        Assert.Equal(JsonData.Text(frames), JsonData.Text(reversed));
        var sequence = frames.SelectMany(f => f.Events).Select(e => e.Sequence);
        Assert.Equal(Enumerable.Range(0, (int)frames[^1].State.NextSequence).Select(i => (long)i), sequence);
        for (int i = 1; i < frames.Count; i++)
        {
            var restored = JsonData.Read<SurveyState>(JsonData.Write(frames[i - 1].State));
            Assert.Equal(JsonData.Text(frames[i]), JsonData.Text(SurveyBoard.Step(s, restored)));
        }
        Assert.NotEmpty(frames[^1].State.Pending);
    }

    [Fact]
    public void AScorelessMatchEndsAtTheDeadline()
    {
        var s = Field() with { Tasks = [new("post", "collect", "any", 5, 1, 10)] };
        Assert.Equal(new SurveyResult(10, "time", null), Play(s)[^1].State.Result);
    }
}
