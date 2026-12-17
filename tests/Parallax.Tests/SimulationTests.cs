using System.Text;
using System.Text.Json.Nodes;
using Parallax.Adapters;
using Parallax.App;
using Parallax.Core;

namespace Parallax.Tests;

public class SimulationTests
{
    internal static string Data(string name) => Path.Combine(AppContext.BaseDirectory, "fixtures/p0", name);
    internal static ScenarioDraft Load(string name = "boundary") => JsonData.Scenario(File.ReadAllBytes(Data(name + ".json")));
    internal static List<CommittedFrame> Simulate(ScenarioDraft draft)
    {
        var scenario = ScenarioCompiler.Compile(draft);
        List<CommittedFrame> frames = [MarkerBoard.Initial(scenario)];
        while (frames[^1].State.Result == null && frames.Count <= scenario.Limit)
            frames.Add(MarkerBoard.Step(scenario, frames[^1].State));
        Assert.NotNull(frames[^1].State.Result);
        return frames;
    }

    [Theory]
    [InlineData("boundary", 91, "B", "score", 0, 1)]
    [InlineData("last-tick", 91, "B", "score", 0, 1)]
    [InlineData("joint", 31, null, "score", 1, 1)]
    [InlineData("timeout", 101, null, "time", 0, 0)]
    public void AllTicksMatchOracleEvenWhenReordered(string name, int count, string? winner, string reason, int a, int b)
    {
        var input = Load(name);
        var reversed = input with
        {
            Teams = [..input.Teams.Reverse()], Units = [..input.Units.Reverse()],
            Marker = input.Marker with { Change = input.Marker.Change with { Deliveries = [..input.Marker.Change.Deliveries.Reverse()] } }
        };
        var expected = File.ReadAllLines(Data(name + ".ndjson"));
        Assert.Equal(count, expected.Length);
        foreach (var scenario in new[] { input, reversed })
        {
            var frames = Simulate(scenario);
            Assert.Equal(count, frames.Count);
            Assert.Equal(new Outcome(count - 1, reason, winner, new(a, b)), frames[^1].State.Result);
            for (int i = 0; i < count; i++)
            {
                var actual = JsonData.Text(TraceRow.Project(frames[i].State));
                Assert.True(JsonNode.DeepEquals(JsonNode.Parse(expected[i]), JsonNode.Parse(actual)),
                    $"tick {i} expected {expected[i]}, actual {actual}");
            }
            Assert.Throws<InvalidOperationException>(() => MarkerBoard.Step(ScenarioCompiler.Compile(scenario), frames[^1].State));
        }
    }

    [Fact]
    public void ProjectionCannotDisclosePendingOrSpectatorInformation()
    {
        var frames = Simulate(Load());
        var events = frames.SelectMany(f => f.Events).Append(new(20, 999, null, "spectator-secret")).ToArray();
        var state = frames[70].State;
        var hash = TraceRow.Project(state).Sha256;
        Assert.Equal(80, Observation.Project(state, events, new(Perspective.All)).MarkerX);
        foreach (var audience in new[] { new Audience(Perspective.Team, "B"), new Audience(Perspective.Unit, "B1") })
        {
            var projection = Observation.Project(state, events, audience);
            Assert.Equal(60, projection.MarkerX);
            var seen = Assert.Single(projection.Units);
            Assert.Equal(Motion.Hold, seen.Mode);
            Assert.Equal(new Belief(60, 0, 0), seen.Known);
            var text = JsonData.Text(projection);
            foreach (string forbidden in new[] { "spectator-secret", "80", "A1", "pending", "marker\"" })
                Assert.DoesNotContain(forbidden, text);
            Assert.All(projection.History, e => Assert.True(e.Tick <= 70));
        }
        Assert.Equal(hash, TraceRow.Project(state).Sha256);
        Assert.Single(state.Pending);
        var updated = frames[71].State.Units[1];
        Assert.Equal(Motion.Move, updated.Mode);
        Assert.Equal(new Belief(80, 20, 71), updated.Known);
        Assert.Contains(frames[71].Events, e => e.Reason == "toward-known" && e.NotificationTick == 20);
        Assert.Equal(Motion.Move, frames[60].State.Units[1].Mode);
        Assert.Equal(Motion.Boundary, frames[41].State.Units[0].Mode);
        Assert.Equal(41, frames[41].State.Units[1].Self.X);
    }

    [Fact]
    public void IdOrderingIsIndependentFromTeamAndLayer()
    {
        var input = Load();
        static string Rename(string id) => id == "A1" ? "z_3" : "Air-01";
        var adjusted = input with
        {
            Units = [..input.Units.Select(u => u with { Id = Rename(u.Id) })],
            Marker = input.Marker with { Change = input.Marker.Change with
            {
                Deliveries = [..input.Marker.Change.Deliveries.Select(d => d with { UnitId = Rename(d.UnitId) })]
            }}
        };
        var frames = Simulate(adjusted.Place("Air-01", 45));
        Assert.Equal("Air-01", frames[0].State.Units[0].Self.Id);
        Assert.Equal(new Outcome(15, "score", "B", new(0, 1)), frames[^1].State.Result);
        Assert.Equal(0, adjusted.Units[1].X);
        Assert.Equal(new Outcome(10, "score", "B", new(0, 1)), Simulate(adjusted.Place("Air-01", 70))[^1].State.Result);
    }

    [Fact]
    public void PlacementUsesMovementBoundsAndRetainsOriginal()
    {
        var draft = Load();
        Assert.Throws<ValidationError>(() => draft.Place("A1", 41));
        Assert.Throws<ValidationError>(() => draft.Place("B1", 60));
        Assert.Throws<ValidationError>(() => draft.Place("B1", 101));
        Assert.Throws<ValidationError>(() => draft.Place("A1", -1));
        Assert.Equal(41, draft.Place("B1", 41).Units[1].X);
        Assert.Equal(Motion.Boundary, Simulate(draft.Place("A1", 40))[1].State.Units[0].Mode);
        Assert.Equal(0, draft.Units[0].X);
    }

    [Theory]
    [InlineData("\"scoreLimit\": 1", "\"scoreLimit\": 1,\"scoreLimit\":1")]
    [InlineData("\"scoreLimit\": 1", "\"extra\": 1")]
    [InlineData("\"maxX\": 100", "\"maxX\": 101")]
    [InlineData("\"groundMaxX\": 40", "\"groundMaxX\": 39")]
    [InlineData("\"A1\"", "\"B1\"")]
    [InlineData("\"team\": \"A\"", "\"team\": \"B\"")]
    [InlineData("\"layer\": \"air\"", "\"layer\": \"ground\"")]
    [InlineData("\"y\": 10", "\"y\": 0")]
    [InlineData("\"tick\": 71", "\"tick\": 19")]
    [InlineData("\"tick\": 71", "\"tick\": 101")]
    [InlineData("\"unitId\": \"B1\"", "\"unitId\": \"unknown\"")]
    [InlineData("\"unitId\": \"B1\"", "\"unitId\": \"A1\"")]
    [InlineData("\"recordReplay\": true", "\"recordReplay\": false")]
    [InlineData("\"phaseTimesSeconds\": []", "\"phaseTimesSeconds\": [1]")]
    [InlineData("\"ruleset\": \"marker-v1\"", "\"ruleset\": null")]
    [InlineData("\"matchSeed\": 42,", "")]
    [InlineData("\"marker\": {", "\"marker\": null, \"junk\": {")]
    public void InvalidShapesAndValuesAreRejected(string search, string replacement)
    {
        string text = File.ReadAllText(Data("boundary.json"));
        Assert.Contains(search, text);
        Assert.Throws<ValidationError>(() => JsonData.Scenario(Encoding.UTF8.GetBytes(text.Replace(search, replacement))));
    }
}
