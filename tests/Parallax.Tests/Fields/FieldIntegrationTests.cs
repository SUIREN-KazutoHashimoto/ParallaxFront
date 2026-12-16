using System.Text.Json.Nodes;
using Parallax.Adapters;
using Parallax.Adapters.Fields;
using Parallax.App;
using Parallax.App.Fields;
using Parallax.Core;
using Parallax.Core.Fields;

namespace Parallax.Tests.Fields;

public sealed class FieldIntegrationTests
{
    private static FieldLibrary Library(Sandbox box)
    {
        Sandbox.Copy(Sandbox.Input("content"), box.At("content"));
        return new(box.At("content"), box.At("user"));
    }

    private static string Hash(SurveyState state) => JsonData.Digest(JsonData.Write(state));

    [Theory]
    [InlineData("roster", "x")]
    [InlineData("roster", "y")]
    [InlineData("roster", "z")]
    [InlineData("slots", "x")]
    [InlineData("slots", "y")]
    [InlineData("slots", "z")]
    public void CellCoordinatesMustBeExplicitEvenWhenZeroIsValid(string list, string coordinate)
    {
        using var box = new Sandbox();
        var grid = FieldGenerator.Empty(12, 12);
        var heights = grid.Map.Heights.SetItem(0, -2);
        var scenario = grid with
        {
            Map = grid.Map with { Heights = heights, Land = grid.Map.Land.SetItem(0, false) },
            Roster = [new("A1", "A", "skimmer", new(0, 0, 0), true, 0),
                new("B1", "B", "rover", new(1, 1, 1), true, 0)],
            Slots = [new("S1", "A", "surface", new(0, 0, 0))],
            Tasks = [new("task", "collect", "ground", 2, 1, 0)]
        };
        string file = box.At("grid.json");
        FieldLibrary.WriteNew(file, scenario);
        Assert.Equal(new Cell(0, 0, 0), FieldLibrary.Read(file).Roster[0].Position);
        var json = JsonNode.Parse(File.ReadAllBytes(file))!;
        Assert.True(json[list]![0]!["position"]!.AsObject().Remove(coordinate));
        File.WriteAllBytes(file, JsonData.Write(json));
        var error = Assert.Throws<ValidationError>(() => FieldLibrary.Read(file));
        Assert.Equal("BAD_SHAPE", error.Code);
        Assert.Equal($"$.{list}[0].position", error.JsonPath);
    }

    private static List<string> Trace(FieldSession game, int speed)
    {
        List<string> trace = [];
        void Capture(SurveyState state)
        {
            Assert.Equal(trace.Count, state.Tick);
            foreach (var unit in state.Units)
                Assert.True(FieldDomain.Contains(game.Scenario.Map, game.Scenario.Regions, unit.Layer, unit.Position));
            trace.Add(Hash(state));
        }
        Capture(game.State);
        game.Committed += frame => Capture(frame.State);
        if (speed == 0)
            game.Finish();
        else
        {
            game.SetSpeed(speed);
            game.Play();
            game.Advance(TimeSpan.FromMilliseconds(100));
            Assert.Equal(speed, game.Tick);
            game.Pause();
            game.Advance(TimeSpan.FromSeconds(10));
            Assert.Equal(speed, game.Tick);
            game.SingleStep();
            Assert.Equal(speed + 1, game.Tick);
            Assert.Equal(Progress.Paused, game.Status);
            game.Play();
            // Mix short frames, fractional ticks and a long frame with multiple commits.
            int[] milliseconds = [17, 29, 163, 41, 9, 314];
            for (int n = 0; n < game.Limit * 10 && game.Result == null; n++)
            {
                game.Advance(TimeSpan.FromMilliseconds(milliseconds[n % milliseconds.Length]));
                var unit = game.State.Units[n % game.State.Units.Length];
                _ = game.Observe(new(Perspective.Unit, unit.Id), 8);
                _ = game.Observe(new(Perspective.Team, unit.Team), 8);
                _ = game.Observe(new(Perspective.All), 8);
            }
        }
        Assert.Equal(Progress.Finished, game.Status);
        Assert.NotNull(game.Result);
        Assert.Equal(game.Tick, game.LastTick);
        Assert.Equal(game.Tick + 1, trace.Count);
        return trace;
    }

    [Theory]
    [InlineData("ground")]
    [InlineData("sea")]
    [InlineData("integrated")]
    public void DefaultRecipeAndGeneratedTerrainAgreeAcrossClocksAndSeek(string preset)
    {
        using var box = new Sandbox();
        var library = Library(box);
        var content = library.BuiltIn(preset);
        var generated = library.Generate(FieldGenerator.Default(preset));
        Assert.Empty(FieldValidator.Inspect(content.Draft));
        Assert.Equal(JsonData.Write(generated.Draft.Map), JsonData.Write(content.Draft.Map));
        Assert.Equal(8, content.Draft.Roster.Length);
        Assert.True(content.Draft.Tasks.Select(t => t.OpensAt).Distinct().Count() >= 3);
        var game = new FieldSession(content);
        var reference = Trace(game, 0);
        Assert.Contains(game.Events, e => e.Reason == "open" && e.Tick > 0);
        Assert.Contains(game.Events, e => e.Reason == "point");
        foreach (int speed in new[] { 1, 4 })
        {
            var other = new FieldSession(content);
            Assert.Equal(reference, Trace(other, speed));
            Assert.Equal(game.Events, other.Events);
            Assert.Equal(game.Result, other.Result);
        }

        var replay = game.Replay();
        Assert.Throws<ArgumentOutOfRangeException>(() => replay.Seek(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => replay.Seek(game.Tick + 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => game.Seek(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => replay.SetSpeed(2));
        int end = reference.Count - 1, interval = game.SnapshotInterval;
        Assert.True(end > interval);
        var random = new Random(413);
        int[] positions = [end, 1, interval, interval - 1, interval + 1, end - 1, 0,
            .. Enumerable.Range(0, 10).Select(_ => random.Next(end + 1))];
        foreach (int tick in positions)
        {
            replay.Seek(tick);
            Assert.Equal(reference[tick], Hash(replay.State));
            Assert.Equal(tick == end ? Progress.Finished : Progress.Paused, replay.Status);
            Assert.All(replay.Observe(new(Perspective.All)).History, e => Assert.True(e.Tick <= tick));
            if (tick == end) continue;
            replay.SingleStep();
            Assert.Equal(reference[tick + 1], Hash(replay.State));
        }
        replay.Seek(interval - 1);
        replay.SetSpeed(4);
        replay.Play();
        replay.Advance(TimeSpan.FromMinutes(10));
        Assert.Equal(reference[^1], Hash(replay.State));
        Assert.Equal(game.Result, replay.Result);
    }

    [Fact]
    public void RewindingAndSwitchingPerspectivesDoNotRevealUndeliveredTasksOrClosures()
    {
        using var box = new Sandbox();
        var content = Library(box).BuiltIn("ground");
        var scenario = FieldGenerator.Empty(12, 12) with
        {
            Roster = [new("BlueObserver", "A", "rover", new(0, 1, 1), false, 0),
                new("Remote", "B", "rover", new(9, 1, 1), false, 4)],
            Tasks = [new("HiddenPost", "collect", "ground", 1, 1, 0),
                new("LaterPost", "bonus", "ground", 7, 3, 8)],
            TimeLimitSeconds = 2
        };
        var game = new FieldSession(content.Edit(scenario));
        game.Finish();
        var replay = game.Replay();
        var observer = new Audience(Perspective.All);
        replay.Seek(8);
        Assert.Contains("LaterPost", JsonData.Text(replay.Observe(observer)));
        replay.Seek(3);
        Assert.Contains(replay.Observe(observer).History, e => e.Reason == "closed" && e.TaskId == "HiddenPost");
        Assert.DoesNotContain("LaterPost", JsonData.Text(replay.Observe(observer)));
        foreach (var audience in new[] { new Audience(Perspective.Team, "B"), new Audience(Perspective.Unit, "Remote") })
        {
            replay.Seek(3);
            var view = replay.Observe(audience);
            Assert.Empty(Assert.Single(view.Units).Known);
            Assert.Empty(view.OpenTasks);
            Assert.Equal("B", Assert.Single(view.Teams).Id);
            foreach (string blocked in new[] { "HiddenPost", "LaterPost", "BlueObserver", "pending" })
                Assert.DoesNotContain(blocked, JsonData.Text(view));
            _ = replay.Observe(observer);
            Assert.Equal(JsonData.Write(view), JsonData.Write(replay.Observe(audience)));
            replay.SingleStep();
            var stale = replay.Observe(audience);
            Assert.Empty(replay.Observe(observer).OpenTasks);
            Assert.Equal("HiddenPost", Assert.Single(stale.OpenTasks).Id);
            Assert.Equal("open", Assert.Single(Assert.Single(stale.Units).Known).Kind);
            Assert.DoesNotContain("closed:HiddenPost", JsonData.Text(stale));
            replay.SingleStep();
            var current = replay.Observe(audience);
            Assert.Empty(current.OpenTasks);
            Assert.Equal("closed", Assert.Single(Assert.Single(current.Units).Known).Kind);
            Assert.DoesNotContain("LaterPost", JsonData.Text(current));
        }
        Assert.Throws<ArgumentException>(() => replay.Observe(new(Perspective.Unit, "none")));
    }

    [Theory]
    [InlineData("ground")]
    [InlineData("air")]
    [InlineData("surface")]
    [InlineData("underwater")]
    public void InvalidRegionsMayBeSavedAsDraftsButCannotStart(string layer)
    {
        using var box = new Sandbox();
        var content = Library(box).BuiltIn("integrated");
        var s = content.Draft;
        var unit = s.Roster.First(u => s.UnitCatalog.Single(t => t.Id == u.Type).Layer == layer);
        int i = unit.Position.Z * s.Map.Width + unit.Position.X;
        var regions = s.Regions;
        var disabled = layer switch
        {
            "ground" => regions with { Ground = regions.Ground.SetItem(i, false) },
            "air" => regions with { Air = regions.Air.SetItem(i, false) },
            "surface" => regions with { Surface = false },
            _ => regions with { Underwater = false }
        };
        var invalid = s with { Regions = disabled };
        string path = box.At("draft.json");
        FieldLibrary.WriteNew(path, invalid);
        Assert.Equal(JsonData.Write(invalid), JsonData.Write(FieldLibrary.Read(path, draft: true)));
        Assert.Equal("DOMAIN", Assert.Throws<ValidationError>(() => FieldLibrary.Read(path)).Code);
        Assert.Equal("DOMAIN", Assert.Throws<ValidationError>(() => content.Edit(invalid)).Code);
        Assert.Equal("DOMAIN", Assert.Throws<ValidationError>(() => new FieldSession(content with { Draft = invalid })).Code);
        Assert.Same(s, content.Draft);
    }

    [Fact]
    public void SavedEditsAndRecordingSurviveRemovalOfTheSourceLibrary()
    {
        using var destination = new Sandbox();
        string copy = destination.At("detached");
        byte[] scenario;
        List<string> states;
        Guid id;
        using (var source = new Sandbox())
        {
            var library = Library(source);
            var content = library.Generate(FieldGenerator.Default("integrated", 73));
            var s = content.Draft;
            int index = Enumerable.Range(0, s.Map.Heights.Length).First(i =>
                s.Map.Land[i] && s.Slots.All(p => p.Position.Z * s.Map.Width + p.Position.X != i));
            var edited = s with
            {
                Map = s.Map with { Heights = s.Map.Heights.SetItem(index, 17) },
                Environment = new(18, "rain"),
                Roster = s.Roster.SetItem(0, s.Roster[0] with { Fixed = true, DelayTicks = 15 })
            };
            string path = Path.Combine(library.Drafts, "edited.json");
            FieldLibrary.WriteNew(path, edited);
            Assert.Throws<IOException>(() => FieldLibrary.WriteNew(path, s));
            var loaded = FieldLibrary.Read(path);
            scenario = JsonData.Write(edited);
            Assert.Equal(scenario, JsonData.Write(loaded));
            var game = new FieldSession(content.Edit(loaded));
            id = game.Id;
            var output = new FieldRecording(library.Match(id), game);
            Assert.Throws<InvalidOperationException>(() => output.Commit());
            Assert.False(Directory.Exists(output.Target));
            states = Trace(game, 4);
            output.Commit();
            Assert.Throws<InvalidOperationException>(() => output.Commit());
            Sandbox.Copy(output.Target, copy);
        }
        var verified = FieldRecording.Verify(copy);
        Assert.Equal(id, verified.Id);
        Assert.Equal(scenario, JsonData.Write(verified.Scenario));
        var replay = verified.Replay();
        for (int i = 0; i < states.Count; i++)
        {
            if (i > 0) replay.SingleStep();
            Assert.Equal(states[i], Hash(replay.State));
        }
        Assert.Equal(verified.Result, replay.Result);
        Assert.Throws<ReplayError>(() => ReplayStore.Verify(copy));
        File.AppendAllText(Path.Combine(copy, "events.ndjson"), " ");
        Assert.Equal("events.ndjson", Assert.Throws<ReplayError>(() => FieldRecording.Verify(copy)).Target);
    }

    [Fact]
    public void MarkerAndSurveyProfilesAndRecordingsUseSeparateReaders()
    {
        using var box = new Sandbox();
        var library = Library(box);
        var marker = PackResolver.LoadProfile(Path.Combine(library.DataRoot, "profiles/boundary.json"));
        var survey = PackResolver.LoadProfile(Path.Combine(library.DataRoot, "profiles/integrated.json"));
        Assert.Throws<ValidationError>(() => library.Installed.Resolve(survey));
        Assert.Throws<ValidationError>(() => library.Installed.ResolveField(marker));
        var p0 = new MatchSession(library.Installed.Resolve(marker));
        var store = new ReplayStore(box.At("p0"), p0);
        p0.Finish();
        store.Commit();
        Assert.Equal(90, p0.Tick);
        Assert.Equal("compatibility", Assert.Throws<ReplayError>(() => FieldRecording.Verify(box.At("p0"))).Target);
        Assert.Equal(p0.Result, ReplayStore.Verify(box.At("p0")).Result);
    }
}
