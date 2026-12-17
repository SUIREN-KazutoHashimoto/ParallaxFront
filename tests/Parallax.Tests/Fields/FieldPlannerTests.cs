using System.Net;
using Parallax.Adapters;
using Parallax.Adapters.Fields;
using Parallax.Adapters.Planning;
using Parallax.App;
using Parallax.App.Fields;
using Parallax.App.Planning;
using static Parallax.Tests.Planning.PlacementTests;

namespace Parallax.Tests.Fields;

public sealed class FieldPlannerTests
{
    private static FieldContent Example(Sandbox box) =>
        new FieldLibrary(Sandbox.Input("content"), box.At("user")).Generate(FieldGenerator.Default("ground"), 1, 42);

    [Fact]
    public async Task MixedRoutesUseOneBudgetAndRecoverRecordedDecisionsWithNoProvider()
    {
        using var box = new Sandbox();
        var source = Example(box);
        PlannerRoute[] routes =
        [
            new("A", "placement", "openai", "cloud-example"),
            new("A", "phase", "ollama", "test:local"),
            new("B", "phase", "openai", "other-example")
        ];
        var draft = FieldPlanner.Configure(source.Draft, routes, [1, 2], []);
        int sent = 0, credentials = 0;
        var handler = new FakeHandler((request, ct) =>
        {
            ++sent;
            if (request.RequestUri!.IsLoopback)
            {
                Assert.Null(request.Headers.Authorization);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(JsonData.Write(new
                    {
                        message = new { content = """{"choice":"bonus"}""" }, done = true
                    }))
                });
            }
            var text = sent == 1 ? """{"slots":[0]}""" : """{"choice":"score"}""";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(JsonData.Write(new
                {
                    status = "completed", usage = new { input_tokens = 21, output_tokens = 4 },
                    output = new[] { new { type = "message", role = "assistant", status = "completed",
                        content = new[] { new { type = "output_text", text } } } }
                }))
            });
        });
        using var planner = new FieldPlanner(draft, routes, 3, 256,
            apiKey: () => { credentials++; return "fixture-only-key"; }, transport: handler);
        Assert.Equal(5, planner.PlannedCalls);
        Assert.Equal(3, planner.OpenAiCalls);
        Assert.Equal(0, credentials);
        var placed = await new PlacementCoordinator().ProposeAsync(source.Edit(draft), planner.Router, planner.Timeout);
        var match = new FieldSession(placed, modelId: planner.ModelId);
        var store = new FieldRecording(box.At("mixed"), match);
        await match.FinishAsync(planner.Router, planner.Timeout);
        planner.RecordCalls(match);
        store.Commit();
        Assert.Equal("bonus", match.Inputs[0].Choices[0].Applied);
        Assert.Equal("bonus", match.Inputs[1].Choices[0].Applied);
        Assert.Equal("keep", match.Inputs[1].Choices[1].Choice);
        var replay = FieldRecording.Verify(box.At("mixed")).Replay();
        replay.Finish();
        Assert.Equal(match.Result, replay.Result);
        Assert.Collection(replay.ModelCalls,
            c => Assert.True(c is { Tick: 0, TeamId: "A", Provider: "openai", InputTokens: 21, Reason: "ok" }),
            c => Assert.True(c is { Tick: 10, TeamId: "A", Provider: "ollama", Reason: "ok" }),
            c => Assert.True(c is { Tick: 10, TeamId: "B", Provider: "openai", Reason: "ok" }),
            c => Assert.True(c is { Tick: 20, TeamId: "A", Sent: false, Reason: "limit" }),
            c => Assert.True(c is { Tick: 20, TeamId: "B", Sent: false, Reason: "limit" }));
        Assert.Equal(3, sent);
        Assert.Equal(2, credentials);
        foreach (var sourceName in new[] { "cloud-example", "test:local", "other-example", "fixture-only-key" })
            Assert.DoesNotContain(sourceName, JsonData.Text(replay.ModelCalls));
    }

    [Fact]
    public void SavedAutomationCannotSelectCloudAndAtomicPlacementPreflightsItsBudget()
    {
        using var box = new Sandbox();
        var scenario = Example(box).Draft;
        PlannerRoute[] routes = [new("A", "placement", "openai", "test"), new("B", "placement", "openai", "test")];
        var draft = FieldPlanner.Configure(scenario, routes, [], []);
        Assert.DoesNotContain("openai", JsonData.Text(draft));
        Assert.All(FieldPlanner.LocalRoutes(draft, new("offline")), r => Assert.Equal("ollama", r.Provider));
        Assert.Equal("CALL_LIMIT", Assert.Throws<ValidationError>(() => new FieldPlanner(draft, routes, 1, 256)).Code);
        Assert.Equal("ROUTE", Assert.Throws<ValidationError>(() => new FieldPlanner(draft, [], 2, 256)).Code);
        var fixedDraft = draft with { Roster = [.. draft.Roster.Select(u => u with { Fixed = true })] };
        using var planner = new FieldPlanner(fixedDraft, routes, 0, 256);
        Assert.Equal(0, planner.PlannedCalls);
        Assert.Null(planner.ModelId);
    }
}
