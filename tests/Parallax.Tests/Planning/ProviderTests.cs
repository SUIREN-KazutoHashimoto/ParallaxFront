using System.Net;
using System.Text.Json;
using Parallax.Adapters;
using Parallax.Adapters.Planning;
using Parallax.App;
using Parallax.App.Planning;
using static Parallax.Tests.Planning.PlacementTests;

namespace Parallax.Tests.Planning;

public sealed class ProviderTests
{
    private const string Credential = "fake-test-credential";
    private static readonly PlannerRoute Route = new("West", "phase", "openai", "example-mini");
    private static readonly TeamPhaseView Survey = new("West", 100, 9, "score",
        ["keep", "score", "bonus"], ["bonus", "canaryPrivateTask"]);
    private static RequestKey Key(string purpose) => new(Guid.NewGuid(), 1, "West", purpose, "canaryHiddenPhase");
    private static PlacementInput Draft => new("West", [
        new("canaryPiece1", ["canarySlotX", "canarySlotY"]),
        new("canaryPiece2", ["canarySlotX", "canarySlotY"]),
        new("canaryPiece3", ["canarySlotZ"]) ]);

    private static HttpResponseMessage Answer(string text, string status = "completed", string part = "output_text")
        => new(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(JsonData.Write(new
            {
                status,
                usage = new { input_tokens = 13, output_tokens = 4, total_tokens = 17 },
                output = new object[] {
                    new { type = "reasoning", summary = Array.Empty<int>() },
                    new { type = "message", role = "assistant", status = "completed",
                        content = new[] { new { type = part, text } } } }
            }))
        };

    [Fact]
    public async Task ResponsesAnonSlotAssignmentAndPolicyAreValidatedAndBoundToTicket()
    {
        int n = 0;
        using var router = new PlannerRouter([Route, Route with { Purpose = "placement" }],
            maxOutputTokens: 390, apiKey: () => Credential, transport: new FakeHandler(async (request, ct) =>
            {
                Assert.Equal(HttpMethod.Post, request.Method);
                Assert.Equal("https://api.openai.com/v1/responses", request.RequestUri!.AbsoluteUri);
                Assert.Equal("Bearer", request.Headers.Authorization!.Scheme);
                Assert.Equal(Credential, request.Headers.Authorization.Parameter);
                string raw = await request.Content!.ReadAsStringAsync(ct);
                Assert.DoesNotContain(Credential, raw);
                Assert.DoesNotContain("canary", raw);
                Assert.DoesNotContain("West", raw);
                using var parsed = JsonDocument.Parse(raw);
                var root = parsed.RootElement;
                Assert.False(root.GetProperty("stream").GetBoolean());
                Assert.False(root.GetProperty("store").GetBoolean());
                Assert.False(root.TryGetProperty("tools", out _));
                Assert.Equal("example-mini", root.GetProperty("model").GetString());
                Assert.Equal(390, root.GetProperty("max_output_tokens").GetInt32());
                var format = root.GetProperty("text").GetProperty("format");
                Assert.True(format.GetProperty("strict").GetBoolean());
                Assert.Equal("json_schema", format.GetProperty("type").GetString());
                var schema = format.GetProperty("schema");
                Assert.False(schema.GetProperty("additionalProperties").GetBoolean());
                using var form = JsonDocument.Parse(root.GetProperty("input").GetString()!);
                if (n++ == 0)
                {
                    Assert.Equal("[0,0,1]", form.RootElement.GetProperty("units").GetRawText());
                    Assert.Equal("[[0,1],[2]]", form.RootElement.GetProperty("groups").GetRawText());
                    return Answer("""{"slots":[1,0,2]}""");
                }
                Assert.Equal(100L, form.RootElement.GetProperty("tick").GetInt64());
                Assert.Equal("bonus", form.RootElement.GetProperty("publicTasks")[0].GetString());
                return Answer("""{"choice":"score"}""");
            }));
        var ticket = Key("placement");
        var placement = await router.PlaceAsync(ticket, Draft, default);
        Assert.Equal(ticket, placement.Key);
        Assert.Equal("canarySlotY", placement.Answer.Assignments[0].SlotId);
        Assert.Equal("canaryPiece3", placement.Answer.Assignments[2].UnitId);
        var first = router.Usage;
        var answer = await router.ChooseAsync(Key("phase"), Survey, default);
        Assert.Equal("score", answer.Answer);
        Assert.Single(first);
        Assert.Equal(2, router.Calls);
        Assert.All(router.Usage, row => Assert.Equal(
            new PlannerUsage("West", row.Purpose, "openai", Route.ModelId, "ok", 13, 4)
            { Tick = row.Purpose == "phase" ? Survey.Tick : 0 }, row));
        Assert.DoesNotContain(Credential, JsonData.Text(router.Usage));
    }

    [Theory]
    [InlineData("""{"slots":[0,0,2]}""")]
    [InlineData("""{"slots":[0,2,1]}""")]
    [InlineData("""{"slots":[1,0,3]}""")]
    [InlineData("""{"slots":[1,0]}""")]
    [InlineData("""{"slots":[1,0,2],"canaryPrivateProperty":true}""")]
    [InlineData("""{"slots":[1,0,2],"slots":[0,1,2]}""")]
    public async Task PlacementRejectsDuplicatesMissingWrongLayerAndExtraFields(string content)
    {
        using var router = new PlannerRouter([Route with { Purpose = "placement" }], apiKey: () => Credential,
            transport: new FakeHandler((_, _) => Task.FromResult(Answer(content))));
        var error = await Assert.ThrowsAsync<ValidationError>(() => router.PlaceAsync(Key("placement"), Draft, default));
        Assert.Null(error.JsonPath);
        Assert.Equal("invalid", router.LastUsage!.Reason);
    }

    [Fact]
    public async Task MixedProvidersUseSeparateHostsAndOneSharedSpendLimit()
    {
        int reads = 0;
        using var router = new PlannerRouter([Route, new("East", "placement", "ollama", "local:example")], 2,
            apiKey: () => { reads++; return Credential; },
            transport: new FakeHandler(async (request, token) =>
            {
                string text = await request.Content!.ReadAsStringAsync(token);
                Assert.DoesNotContain(Credential, text);
                if (request.RequestUri!.IsLoopback)
                {
                    Assert.Null(request.Headers.Authorization);
                    Assert.Equal("http://127.0.0.1:11434/api/chat", request.RequestUri.AbsoluteUri);
                    return Envelope("""{"choices":[0,2,0,1]}""");
                }
                Assert.Equal("api.openai.com", request.RequestUri.Host);
                Assert.Equal(Credential, request.Headers.Authorization!.Parameter);
                return Answer("""{"choices":[2]}""");
            }));
        var initial = await router.SelectAsync("East", "placement", [1,800,80,40,16], [1,3,1,3], default);
        Assert.Equal(new[] { 0,2,0,1 }, initial);
        Assert.Equal(0, reads);
        var pick = await router.SelectAsync("West", "phase", [0,200,0,936,0,0,1], [3], default);
        Assert.Equal(2, Assert.Single(pick));
        var blocked = await Assert.ThrowsAsync<ValidationError>(() => router.ChooseAsync(Key("phase"), Survey, default));
        Assert.Equal("CALL_LIMIT", blocked.Code);
        Assert.Equal(1, reads);
        Assert.Equal(2, router.Calls);
        Assert.Equal("limit", router.LastUsage!.Reason);
        Assert.False(router.LastUsage!.Sent);
    }

    [Theory]
    [InlineData(401, "auth")]
    [InlineData(403, "auth")]
    [InlineData(429, "rate")]
    [InlineData(500, "http")]
    [InlineData(307, "http")]
    public async Task NoRetriesOrRawBodiesOnProviderErrors(int status, string reason)
    {
        int sends = 0;
        using var router = new PlannerRouter([Route], apiKey: () => Credential, transport: new FakeHandler((_, _) =>
        {
            sends++;
            return Task.FromResult(new HttpResponseMessage((HttpStatusCode)status)
                { Content = new StringContent(Credential) });
        }));
        var error = await Assert.ThrowsAsync<ValidationError>(() => router.ChooseAsync(Key("phase"), Survey, default));
        Assert.DoesNotContain(Credential, error.ToString());
        Assert.Equal(1, sends);
        Assert.Equal(reason, router.LastUsage!.Reason);
        Assert.True(router.LastUsage!.Sent);
    }

    [Theory]
    [InlineData("incomplete", "output_text", "invalid")]
    [InlineData("completed", "refusal", "refusal")]
    [InlineData("completed", "output_text", "invalid")]
    public async Task IncompleteDeclinedOrOutOfBoundsChoicesAreNotApplied(string status, string kind, string reason)
    {
        using var router = new PlannerRouter([Route], apiKey: () => Credential,
            transport: new FakeHandler((_, _) => Task.FromResult(Answer("""{"choices":[3]}""", status, kind))));
        await Assert.ThrowsAsync<ValidationError>(() =>
            router.SelectAsync("West", "phase", [0,1,2,10,3,1,1], [3], default));
        Assert.Equal(reason, router.LastUsage!.Reason);
        Assert.Equal(4, router.LastUsage!.OutputTokens);
    }

    [Fact]
    public async Task UnselectedOrMissingCredentialsNeverMakeRequests()
    {
        var reads = 0;
        using var router = new PlannerRouter([Route], apiKey: () => { reads++; return "bad\nkey"; },
            transport: new FakeHandler((_, _) => throw new InvalidOperationException("Unexpected call")));
        await Assert.ThrowsAsync<ValidationError>(() => router.PlaceAsync(Key("placement"), Draft, default));
        await Assert.ThrowsAsync<ValidationError>(() => router.ChooseAsync(Key("phase") with { TeamId = "East" }, Survey, default));
        Assert.Equal(0, reads);
        var error = await Assert.ThrowsAsync<ValidationError>(() => router.ChooseAsync(Key("phase"), Survey, default));
        Assert.Equal("OPENAI_KEY", error.Code);
        Assert.Equal(0, router.Calls);
        Assert.Equal(1, reads);
        Assert.False(router.LastUsage!.Sent);
    }

    [Fact]
    public async Task CallerCanCancelWithoutReceivingAnAnswer()
    {
        using var stop = new CancellationTokenSource();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var router = new PlannerRouter([Route], apiKey: () => Credential,
            transport: new FakeHandler(async (_, token) =>
            {
                started.SetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
                return Answer("""{"choice":"score"}""");
            }));
        var pending = router.ChooseAsync(Key("phase"), Survey, stop.Token);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.Equal("cancelled", router.LastUsage!.Reason);
    }

    [Fact]
    public async Task AProviderIgnoringCancellationCannotHoldTheClockOrPublishALateReply()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var delayed = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var router = new PlannerRouter([Route with { Seconds = 1 }], apiKey: () => Credential,
            transport: new FakeHandler((_, _) =>
            {
                started.SetResult();
                return delayed.Task;
            }));
        var call = router.ChooseAsync(Key("phase"), Survey, default);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        try
        {
            var error = await Assert.ThrowsAsync<ValidationError>(() => call.WaitAsync(TimeSpan.FromSeconds(4)));
            Assert.Equal("TIMEOUT", error.Code);
            Assert.Equal("timeout", Assert.Single(router.Usage).Reason);
        }
        finally
        {
            delayed.TrySetResult(Answer("""{"choice":"bonus"}"""));
        }
    }

    [Fact]
    public async Task ConcurrentRequestsCannotOverspendTheSharedBudget()
    {
        int sent = 0;
        using var router = new PlannerRouter([Route], 1, apiKey: () => Credential,
            transport: new FakeHandler(async (_, ct) =>
            {
                Interlocked.Increment(ref sent);
                await Task.Yield();
                ct.ThrowIfCancellationRequested();
                return Answer("""{"choice":"keep"}""");
            }));

        async Task<bool> Try()
        {
            try { await router.ChooseAsync(Key("phase"), Survey, default); return true; }
            catch (ValidationError e) when (e.Code == "CALL_LIMIT") { return false; }
        }
        var done = await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => Try()));
        Assert.Single(done, b => b);
        Assert.Equal(1, sent);
        Assert.Single(router.Usage, u => u.Sent);
        Assert.Equal(12, router.Usage.Count);
    }
}
