using Parallax.Adapters;
using Parallax.App;
using Parallax.Core;

namespace Parallax.Tests;

public class SessionTests
{
    [Theory]
    [InlineData("boundary")]
    [InlineData("late-bell")]
    public void DifferentClocksMatchWithoutSkippingAnySteps(string name)
    {
        using var box = new Sandbox();
        box.CopyPacks();
        var content = box.Resolver.Resolve(box.Profile(name));
        var headless = new MatchSession(content);
        headless.Finish();

        var expectedFile = Sandbox.Input(name == "boundary" ? "fixtures/p0/boundary.ndjson" : "fixtures/mods/late-bell.ndjson");
        var expected = File.ReadAllLines(expectedFile).Select(s =>
            System.Text.Json.Nodes.JsonNode.Parse(s)!["sha256"]!.GetValue<string>()).ToArray();
        static string[] Hashes(MatchSession game) => game.Frames.Select(f => TraceRow.Project(f.State).Sha256).ToArray();
        Assert.Equal(expected, Hashes(headless));
        foreach (int speed in new[] { 1, 4 })
        {
            var game = new MatchSession(content);
            game.SetSpeed(speed);
            game.Play();
            int[] deltaMs = [16, 50, 85, 172, 100, 2, 5];
            for (int i = 0; i < 1000 && game.Status == Progress.Running; i++)
            {
                game.Advance(TimeSpan.FromMilliseconds(deltaMs[i % deltaMs.Length]));
                game.Observe(i % 2 == 0 ? new(Perspective.Unit, "B1") : new(Perspective.All));
            }
            Assert.Equal(Progress.Finished, game.Status);
            Assert.Equal(headless.Result, game.Result);
            Assert.Equal(expected, Hashes(game));
            Assert.NotEqual(headless.Id, game.Id);
            var replay = game.Replay();
            Assert.Equal(game.Id, replay.Id);
            Assert.True(replay.IsReplay);
            replay.Seek(70);
            var view = replay.Observe(new(Perspective.Unit, "B1"));
            Assert.Equal(60, view.MarkerX);
            Assert.DoesNotContain(view.History, e => e.Tick > 70 || e.UnitId == "A1" || e.Reason == "marker");
            Assert.Equal(80, replay.Observe(new(Perspective.All)).MarkerX);
            replay.Finish();
            Assert.Equal(game.Result, replay.Result);
            Assert.Equal(expected, Hashes(replay));
        }
    }

    [Fact]
    public void PauseDoesNotAccumulateTimeAndTheFinalStepEnds()
    {
        using var box = new Sandbox();
        box.CopyPacks();
        var game = new MatchSession(box.Resolver.Resolve(box.Profile("boundary")));
        Assert.Throws<ArgumentOutOfRangeException>(() => game.SetSpeed(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => game.Seek(1));
        game.Play();
        game.Advance(TimeSpan.FromMilliseconds(99));
        Assert.Equal(0, game.Tick);
        game.Pause();
        game.Advance(TimeSpan.FromDays(1));
        Assert.Equal(0, game.Tick);
        game.SingleStep();
        Assert.Equal(1, game.Tick);
        Assert.Equal(Progress.Paused, game.Status);
        game.Play();
        game.Advance(TimeSpan.FromMilliseconds(8800));
        game.Pause();
        Assert.Equal(89, game.Tick);
        game.SingleStep();
        Assert.Equal(Progress.Finished, game.Status);
        Assert.Equal(90, game.Tick);
        Assert.Throws<InvalidOperationException>(() => game.SingleStep());
        game.Play();
        game.Advance(TimeSpan.MaxValue);
        Assert.Equal(90, game.Tick);
        var replay = game.Replay();
        replay.Play();
        replay.Advance(TimeSpan.MaxValue);
        Assert.Equal(game.Tick, replay.Tick);
        replay.Seek(0);
        Assert.Equal(Progress.Paused, replay.Status);
        Assert.Null(replay.Result);
    }
}
