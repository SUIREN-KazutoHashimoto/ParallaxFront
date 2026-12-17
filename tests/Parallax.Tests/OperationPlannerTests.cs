using System.Net;
using System.Text.Json;
using Parallax.Adapters;
using Parallax.Adapters.Planning;
using Parallax.App;
using Parallax.Core.Operations;

namespace Parallax.Tests;

public sealed class OperationPlannerTests
{
    private static PlannerRoute Remote(string team, string purpose) => new(team, purpose, "openai", "example-remote");
    private static PlannerRoute Local(string team, string purpose) => new(team, purpose, "ollama", "example-local");
    private static string TestCredential() => "test-transport-only";

    // Both providers are simulated in memory. Decode what would have been sent at the HTTP boundary.
    private sealed class FakeModels(Func<int[], int[]> choose) : HttpMessageHandler
    {
        public readonly List<int[]> Inputs = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            string body = await request.Content!.ReadAsStringAsync(token);
            Assert.DoesNotContain("HiddenTag", body);
            using var envelope = JsonDocument.Parse(body);
            var root = envelope.RootElement;
            bool remote = request.RequestUri!.Host == "api.openai.com";
            var raw = remote ? root.GetProperty("input") : root.GetProperty("messages")[1].GetProperty("content");
            using var projection = JsonDocument.Parse(raw.GetString()!);
            var fields = projection.RootElement;
            Assert.Equal(new[] { "choiceCounts", "facts" }, fields.EnumerateObject().Select(f => f.Name).Order());
            int[] counters = fields.GetProperty("facts").EnumerateArray().Select(v => v.GetInt32()).ToArray();
            Inputs.Add(counters);
            string answer = JsonSerializer.Serialize(new { choices = choose(counters) });
            string json = remote ? JsonSerializer.Serialize(new
            {
                status = "completed",
                output = new[] { new { type = "message", content = new[] { new { type = "output_text", text = answer } } } },
                usage = new { input_tokens = 10, output_tokens = 5 }
            }) : JsonSerializer.Serialize(new
            {
                message = new { content = answer }, done = true, prompt_eval_count = 10, eval_count = 5
            });
            return new(HttpStatusCode.OK) { Content = new StringContent(json) };
        }
    }

    [Fact]
    public async Task StandardMixedProviders()
    {
        using var folder = new Sandbox();
        var initial = Formation.StandardV2();
        var fake = new FakeModels(facts => facts.Length == 5
            ? facts[0] == 0 ? [1, 2, 0, 1] : [0, 1, 1, 2]
            : [facts[1] switch { 100 => 2, 300 => 1, _ => facts[0] == 0 ? 2 : 0 }]);
        using var planner = new OperationPlanner(
            [Remote("A", "placement"), Local("B", "placement"), Remote("A", "phase"), Local("B", "phase")],
            [10, 30, 70], apiKey: TestCredential, transport: fake);
        var game = await planner.StartAsync(initial);
        Assert.Equal(new[] { 0, 800, 80, 40, 16 }, fake.Inputs[0]);
        Assert.Equal(new[] { 1, 800, 80, 40, 16 }, fake.Inputs[1]);
        Assert.Equal(1872, game.Units.Length);
        Assert.Equal(initial.Roster[799].X, game.Scenario.Roster[0].X);
        Assert.Equal(initial.Roster[799].Z, game.Scenario.Roster[0].Z);
        Assert.Equal(initial.Roster.Select(e => e.Id), game.Scenario.Roster.Select(e => e.Id));
        Assert.Equal(Formation.Cost(initial, 0), Formation.Cost(game.Scenario, 0));
        Assert.Equal(Formation.Cost(initial, 1), Formation.Cost(game.Scenario, 1));
        var end = initial.Seconds * 10;
        while (game.Winner < 0)
        {
            game.RunTo(planner.Clip(game, end));
            if (planner.Due(game)) await planner.DecideAsync(game);
        }
        Assert.Equal(8, planner.Calls);
        Assert.Equal(8, game.Plans.Count);
        Assert.Equal(new[] { 101, 101, 301, 301, 701 }, game.Directives.Select(d => d.Tick));
        Assert.Equal(new[] { 1, 1, 2, 2, 1, 1 }, fake.Inputs.Skip(2).Select(row => row[^1]));
        Assert.All(game.Plans, p =>
        {
            Assert.Equal("ok", p.Reason);
            Assert.Equal(p.Team == 0 ? "openai" : "ollama", p.Provider);
            Assert.Equal(64, p.ModelId.Length);
            Assert.Equal(10, p.InputTokens);
            Assert.Equal(5, p.OutputTokens);
        });

        string file = folder.At("mixed.pfop");
        OpStore.Save(file, game);
        var copy = OpStore.Load(file);
        Assert.Equal(game.Digest(), copy.Digest());
        Assert.Equal(game.Plans, copy.Plans);
        game.Seek(100);
        Assert.False(planner.Due(game));
        game.RunTo(end);
        Assert.Equal(8, planner.Calls);
        Assert.Equal(copy.Digest(), game.Digest());

        // Explicitly requested release artifact only. Ordinary test runs stay in the sandbox.
        if (Environment.GetEnvironmentVariable("PF_TEST_OPERATION_LLM_REPLAY") is { Length: > 0 } output)
            File.Copy(file, output, overwrite: false);
    }

    [Fact]
    public async Task V3PlacementStaysInBaseAndReplayRestoresOperatingCosts()
    {
        using var folder = new Sandbox();
        var initial = Formation.StandardV3();
        var fake = new FakeModels(facts => facts.Length == 5 ? [1, 2, 1, 2] : [2]);
        using var planner = new OperationPlanner(
            [Remote("A", "placement"), Local("B", "placement"), Remote("A", "phase"), Local("B", "phase")],
            [30], apiKey: TestCredential, transport: fake);
        var game = await planner.StartAsync(initial);
        Formation.Validate(game.Scenario);
        Assert.Equal(new[] { 0, 800, 80, 40, 16 }, fake.Inputs[0]);
        Assert.Equal(new[] { 1, 800, 80, 40, 16 }, fake.Inputs[1]);
        Assert.Equal(initial.Roster[799].Z, game.Scenario.Roster[0].Z);
        static (float, float)[] CargoSlots(Scenario scenario, int team) => scenario.Roster
            .Where(e => e.Team == team && e.Kind == Kind.Cargo).Select(e => (e.X, e.Z)).Order().ToArray();
        for (int team = 0; team < 2; ++team)
            Assert.Equal(CargoSlots(initial, team), CargoSlots(game.Scenario, team));

        game.RunTo(planner.Clip(game, 315));
        Assert.Equal(300, game.Tick);
        var ledger = game.View().Teams;
        Assert.Equal(2, ledger.Length);
        Assert.All(ledger, row => Assert.InRange(row.Spent, 1L, row.Budget));
        await planner.DecideAsync(game);
        Assert.All(fake.Inputs.Skip(2), row => Assert.Equal(7, row.Length));
        game.RunTo(315);
        string path = folder.At("v3.pfop");
        OpStore.Save(path, game);
        var replay = OpStore.Load(path);
        Assert.Equal(game.Plans, replay.Plans);
        Assert.Equal(game.Digest(), replay.Digest());
        replay.Seek(300);
        Assert.Equal(ledger, replay.View().Teams);
        var branch = replay.Fork();
        Assert.Equal(ledger, branch.View().Teams);
        Assert.Empty(branch.Directives);
        replay.RunTo(315);
        Assert.Equal(game.View().Units.Select(u => u.Service), replay.View().Units.Select(u => u.Service));
        Assert.Equal(game.Digest(), replay.Digest());
        Assert.Equal(4, planner.Calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NoOtherTeamDetailsOrIdsEnterPlacementOrPhaseProjection(bool bases)
    {
        async Task<int[][]> Capture(int opponents)
        {
            var fake = new FakeModels(f => f.Length == 5 ? [0, 0, 0, 0] : [0]);
            using var planner = new OperationPlanner([Remote("A", "placement"), Remote("A", "phase")],
                [1], apiKey: TestCredential, transport: fake);
            var sample = bases ? Formation.StressV3(2) : Formation.StressV2(2);
            var silent = sample.Roster[0].Gear.Where(m => Catalog.Get(m.Part).Family != "radio").ToArray();
            var own = sample.Roster[0] with { Id = "OwnHiddenTag", Gear = silent };
            var others = Enumerable.Range(1, opponents).Select(i =>
                sample.Roster[1] with { Id = "TheirHiddenTag" + i, X = (bases ? 3900 : 3200) + i * 10 });
            var game = await planner.StartAsync(sample with { Roster = [own, .. others] });
            game.RunTo(10);
            await planner.DecideAsync(game);
            // Even the team's own piece cannot contribute a report without a radio.
            Assert.Equal(new[] { 0, 0, 0 }, fake.Inputs[1][3..6]);
            return fake.Inputs.ToArray();
        }
        var one = await Capture(1);
        var several = await Capture(5);
        Assert.Equal(one[0], several[0]);
        Assert.Equal(one[1], several[1]);
    }

    [Fact]
    public async Task InvalidSecondPlacementLeavesWholeDraftUntouched()
    {
        var initial = Formation.StressV2(8);
        string before = JsonData.Text(initial);
        var fake = new FakeModels(f => f[0] == 0 ? [1, 0, 0, 0] : [0, 1, 0, 0]);
        using var planner = new OperationPlanner([Remote("A", "placement"), Local("B", "placement")],
            [], apiKey: TestCredential, transport: fake);
        await Assert.ThrowsAsync<ValidationError>(() => planner.StartAsync(initial));
        Assert.Equal(2, planner.Calls);
        Assert.Equal(before, JsonData.Text(initial));
    }

    [Fact]
    public async Task InvalidPhaseKeepsOneTeamAndAppliesTheOtherAtNextTick()
    {
        var fake = new FakeModels(f => f[0] == 0 ? [3] : [2]);
        using var planner = new OperationPlanner([Remote("A", "phase"), Local("B", "phase")],
            [1], apiKey: TestCredential, transport: fake);
        var game = await planner.StartAsync(Formation.StressV2(2));
        game.RunTo(10);
        await planner.DecideAsync(game);
        Assert.Equal("invalid", game.Plans[0].Reason);
        Assert.Equal("keep", game.Plans[0].Choice);
        Assert.Equal("support", game.Plans[1].Choice);
        Assert.Equal(new Directive(11, 1, true), Assert.Single(game.Directives));
        Assert.False(planner.Due(game));
    }

    [Fact]
    public async Task InsufficientPlacementBudgetMakesNoRequests()
    {
        var fake = new FakeModels(_ => [0, 0, 0, 0]);
        using var planner = new OperationPlanner([Local("A", "placement"), Remote("B", "placement")],
            [], maxCalls: 1, apiKey: TestCredential, transport: fake);
        await Assert.ThrowsAsync<ValidationError>(() => planner.StartAsync(Formation.StressV2(8)));
        Assert.Empty(fake.Inputs);
        Assert.Equal(0, planner.Calls);
    }

    [Fact]
    public async Task SeekingPastFirstDecisionStillStopsAtNext()
    {
        var fake = new FakeModels(_ => [2]);
        using var planner = new OperationPlanner([Local("A", "phase")], [1, 3], transport: fake);
        var game = await planner.StartAsync(Formation.StressV2(2));
        game.Seek(20);
        game.RunTo(planner.Clip(game, 40));
        Assert.Equal(30, game.Tick);
        await planner.DecideAsync(game);
        Assert.Single(fake.Inputs);
    }

    [Fact]
    public async Task CeilingAndEndOfMatchCauseNoExtraCalls()
    {
        var fake = new FakeModels(_ => [2]);
        using var planner = new OperationPlanner([Remote("A", "phase")], [1, 2, 3],
            maxCalls: 1, apiKey: TestCredential, transport: fake);
        var game = await planner.StartAsync(Formation.StressV2(2) with { Seconds = 3 });
        for (int i = 1; i <= 3; ++i)
        {
            game.RunTo(planner.Clip(game, 30));
            Assert.Equal(10 * i, game.Tick);
            if (planner.Due(game)) await planner.DecideAsync(game);
        }
        Assert.Single(fake.Inputs);
        Assert.Equal(2, game.Plans.Count);
        Assert.Equal("keep", game.Plans[1].Choice);
        Assert.Equal("limit", game.Plans[1].Reason);
        Assert.False(planner.Usage[1].Sent);
        Assert.True(Assert.Single(game.Directives).Support);
        Assert.False(planner.Due(game));
    }

    [Fact]
    public async Task CancellationDuringSecondDecisionAppliesNeitherReply()
    {
        using var cancel = new CancellationTokenSource();
        var fake = new FakeModels(f =>
        {
            if (f[0] == 1) cancel.Cancel();
            return [2];
        });
        using var planner = new OperationPlanner([Remote("A", "phase"), Remote("B", "phase")], [1],
            apiKey: TestCredential, transport: fake);
        var game = await planner.StartAsync(Formation.StressV2(2));
        game.RunTo(10);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => planner.DecideAsync(game, cancel.Token));
        Assert.Equal(2, fake.Inputs.Count);
        Assert.Empty(game.Plans);
        Assert.Empty(game.Directives);
    }

    [Fact]
    public async Task LegacyMatchAndBadScheduleAreRejectedBeforeNetwork()
    {
        var fake = new FakeModels(_ => []);
        using var planner = new OperationPlanner([Remote("A", "placement"), Remote("A", "phase")],
            [40], apiKey: TestCredential, transport: fake);
        await Assert.ThrowsAsync<ValidationError>(() => planner.StartAsync(Formation.Stress(2)));
        await Assert.ThrowsAsync<ValidationError>(() =>
            planner.StartAsync(Formation.StressV2(2) with { Seconds = 20 }));
        Assert.Empty(fake.Inputs);
    }
}
