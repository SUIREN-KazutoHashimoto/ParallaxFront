using Parallax.Adapters;
using Parallax.Adapters.Fields;
using Parallax.App.Fields;
using Parallax.Core;
using Parallax.Core.Fields;
using static Parallax.App.Fields.SurveyHeading;

namespace Parallax.Tests.Fields;

public sealed class HeadingTests
{
    private static FieldSession Match(Sandbox box)
    {
        var library = new FieldLibrary(Sandbox.Input("content"), box.At("home"));
        var scenario = FieldGenerator.Empty(12, 12) with
        {
            TimeLimitSeconds = 8, PhaseTimesSeconds = [1, 5],
            // B3 moves north every four ticks, pauses, then chooses a new direction at T38.
            Roster = [new("B3", "B", "tilt", new(5, 15, 8), true, 0, 2),
                new("A1", "A", "rover", new(5, 1, 4), true, 0),
                new("B1", "B", "rover", new(8, 1, 8), true, 0)],
            Tasks = [new("Coast", "collect", "air", 5, 4, 0),
                new("Valley", "collect", "ground", 5, 7, 0),
                new("Inlet", "collect", "air", 5, 6, 38),
                new("Ridge", "bonus", "air", 3, 4, 38)]
        };
        return new(library.BuiltIn("integrated").Edit(scenario));
    }

    private static SurveyHeading Aircraft(FieldSession session) =>
        Assert.Single(session.Observe(new(Perspective.Unit, "B3"), 0).Headings);

    [Fact]
    public void RewindThenStepMatchesForwardPlaybackEvenBetweenMovementTicks()
    {
        using var box = new Sandbox();
        var game = Match(box);
        var recording = new FieldRecording(box.At("flight"), game);
        var forward = new List<SurveyHeading> { Aircraft(game) };
        game.Committed += _ => forward.Add(Aircraft(game));
        game.Finish();
        recording.Commit();
        Assert.Equal(East, forward[0]);
        Assert.Equal(East, forward[1]);
        Assert.All(forward.GetRange(2, 36), heading => Assert.Equal(North, heading));
        Assert.Equal(South, forward[38]);

        var replay = FieldRecording.Verify(box.At("flight")).Replay();
        replay.Seek(16);
        replay.Seek(13);
        Assert.Equal(5, replay.State.Units.Single(u => u.Id == "B3").Position.Z);
        Assert.Equal(North, Aircraft(replay));
        replay.SingleStep();
        Assert.Equal(4, replay.State.Units.Single(u => u.Id == "B3").Position.Z);
        Assert.Equal(North, Aircraft(replay));
        foreach (int tick in Enumerable.Range(0, forward.Count).Reverse())
        {
            replay.Seek(tick);
            Assert.Equal(forward[tick], Aircraft(replay));
        }
        replay.SetSpeed(4);
        replay.Play();
        replay.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(40, replay.Tick);
        Assert.Equal(South, Aircraft(replay));
    }

    [Fact]
    public void HeadingsStayAlignedWithVisibleUnitsAndOutOfSerializedData()
    {
        using var box = new Sandbox();
        var game = Match(box);
        game.Play();
        game.Advance(TimeSpan.FromMilliseconds(1300));
        var all = game.Observe(new(Perspective.All));
        var team = game.Observe(new(Perspective.Team, "B"));
        var own = game.Observe(new(Perspective.Unit, "B3"));
        Assert.Equal(["A1", "B1", "B3"], all.Units.Select(u => u.Id));
        Assert.Equal([South, West, North], all.Headings.ToArray());
        Assert.Equal(["B1", "B3"], team.Units.Select(u => u.Id));
        Assert.Equal([West, North], team.Headings.ToArray());
        Assert.Equal(North, Assert.Single(own.Headings));
        Assert.DoesNotContain("headings", JsonData.Text(own));
        Assert.DoesNotContain("Ridge", JsonData.Text(own));
        game.Advance(TimeSpan.FromSeconds(3));
        Assert.Equal(South, Aircraft(game));
        Assert.Equal(North, Assert.Single(own.Headings));
        Assert.DoesNotContain("heading", JsonData.Text(game.Checkpoints));
    }

    [Fact]
    public void ForkRetainsEarlierTurnsAndRestoresItsOwnCheckpoints()
    {
        using var box = new Sandbox();
        var game = Match(box);
        game.Finish();
        var parent = game.Replay();
        parent.Seek(7);
        var child = parent.Fork(36, "B", "bonus").Replay();
        Assert.Equal(7, parent.Tick);
        foreach (int tick in new[] { 37, 10, 30, 38, 42, 0, 36, 60, 13, 37 })
        {
            parent.Seek(tick);
            child.Seek(tick);
            if (tick <= 37)
            {
                Assert.Equal(tick == 0 ? East : North, Aircraft(child));
                Assert.Equal(Aircraft(parent), Aircraft(child));
            }
            else if (tick <= 42)
            {
                Assert.Equal(South, Aircraft(parent));
                Assert.Equal(West, Aircraft(child));
            }
            else
            {
                Assert.Equal(North, Aircraft(parent));
                Assert.Equal(South, Aircraft(child));
            }
        }
    }
}
