using System.Collections.Immutable;
using System.Net;
using System.Text;
using System.Text.Json;
using Parallax.Adapters;
using Parallax.Adapters.Fields;
using Parallax.Adapters.Planning;
using Parallax.App;
using Parallax.App.Fields;
using Parallax.App.Planning;
using Parallax.Core.Fields;

namespace Parallax.Tests.Planning;

public sealed class PlacementTests
{
    private static PlacementInput Input => JsonData.Read<PlacementInput>(File.ReadAllBytes(Sandbox.Input("fixtures/llm/placement.input.json")));
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);
    private static readonly LocalSettings Settings = new("example:local");
    private static readonly RequestKey Key = new(Guid.NewGuid(), 42, "A", "placement", null);

    internal static FieldContent Automatic(Sandbox box, string mode = "integrated")
    {
        var original = new FieldLibrary(Sandbox.Input("content"), box.At("user")).BuiltIn(mode);
        return original.Edit(original.Draft with
        {
            Teams = [.. original.Draft.Teams.Select(t => t with { Placement = "localLlm" })]
        });
    }

    private static PlacementReply Choose(PlacementInput options)
    {
        var taken = new HashSet<string>();
        return new([.. options.Units.Select(u => new Assignment(u.UnitId, u.AllowedSlots.Reverse().First(taken.Add)))]);
    }

    public static IEnumerable<object[]> Cases()
    {
        using var fixtures = JsonDocument.Parse(File.ReadAllBytes(Sandbox.Input("fixtures/llm/cases.json")));
        foreach (var item in fixtures.RootElement.EnumerateArray())
            yield return [item.GetProperty("kind").GetString()!, item.GetProperty("name").GetString()!,
                item.GetProperty("reply").GetRawText(), item.GetProperty("expect").GetString()!];
    }

    [Theory, MemberData(nameof(Cases))]
    public async Task SuppliedCases(string kind, string name, string reply, string expect)
    {
        Assert.NotEmpty(name);
        string result = "OK";
        try
        {
            if (kind == "placement")
            {
                using var chat = new OllamaChat(Settings, new FakeHandler((_, _) => Task.FromResult(Envelope(reply))));
                var answer = await chat.PlaceAsync(Key, Input, CancellationToken.None);
                Assert.Equal(Key, answer.Key);
                PlacementRules.Validate(Input, answer.Answer);
            }
            else Assert.Equal(name == "keep" ? "keep" : "bonus", PlannerJson.Choice(Encoding.UTF8.GetBytes(reply)));
        }
        catch (ValidationError e) { result = e.Code; }
        Assert.Equal(expect, result);
    }

    [Theory]
    [InlineData("ignore")]
    [InlineData("null")]
    [InlineData("{\"assignments\":[]}")]
    [InlineData("{\"assignments\":[null]}")]
    [InlineData("{\"assignments\":null}")]
    [InlineData("{\"assignments\":[{\"unitId\":4,\"slotId\":\"B\"}]}")]
    [InlineData("{\"assignments\":[{\"unitId\":\"A\",\"unitId\":\"A\",\"slotId\":\"B\"}]}")]
    [InlineData("{\"assignments\":[{\"unitId\":\"A\",\"slotId\":\"B\"}],\"assignments\":[]}")]
    [InlineData("{\"assignments\":[{\"unitId\":\"A\",\"slotId\":\"B\",\"mode\":true}]}")]
    [InlineData("{\"assignments\":[{\"unitId\":\"A\",\"slotId\":\"B\"}]} {}")]
    [InlineData("{\"assignments\":[{\"unitId\":\"A\",\"slotId\":\"B\\n\"}]}")]
    public void RejectsAmbiguousTextBeforeSemantics(string json) =>
        Assert.Equal("BAD_SHAPE", Assert.Throws<ValidationError>(() => PlannerJson.Placement(Encoding.UTF8.GetBytes(json))).Code);

    [Fact]
    public void SizeAndSemanticErrorPriority()
    {
        var huge = Enumerable.Repeat(new Assignment("A1", "S1"), 257);
        Assert.Equal("BAD_SHAPE", Assert.Throws<ValidationError>(() => PlacementRules.Validate(Input, new([.. huge]))).Code);
        void Check(string code, params Assignment[] assignments) =>
            Assert.Equal(code, Assert.Throws<ValidationError>(() => PlacementRules.Validate(Input, new([.. assignments]))).Code);
        Check("UNIT_UNKNOWN", new("A1", "BAD"), new("A1", "BAD"), new("X", "BAD"));
        Check("UNIT_DUPLICATE", new("A1", "BAD"), new("A1", "BAD"));
        Check("UNIT_MISSING", new Assignment("A1", "BAD"));
        Check("SLOT_DENIED", new("A1", "BAD"), new("A2", "BAD"));
        Check("SLOT_DUPLICATE", new("A1", "S1"), new("A2", "S1"));
    }

    [Fact]
    public async Task OnlyEligibleIdsCrossHttpAndNoCallAfterCommit()
    {
        using var box = new Sandbox();
        var original = Automatic(box);
        var locked = original.Draft.Roster[0] with { Fixed = true, Id = "locked" };
        var task = original.Draft.Tasks[0] with { Id = "observerOnly" };
        var s = original.Draft with
        {
            Tasks = original.Draft.Tasks.SetItem(0, task), Roster = original.Draft.Roster.SetItem(0, locked)
        };
        var copy = JsonData.Text(s);
        var fixedSlot = s.Slots.Single(p => p.Position == locked.Position);
        var incoming = new List<string>();
        using var chat = new OllamaChat(Settings, new FakeHandler(async (request, token) =>
        {
            Assert.Equal("http://127.0.0.1:11434/api/chat", request.RequestUri?.AbsoluteUri);
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Null(request.Headers.Authorization);
            var data = await request.Content!.ReadAsStringAsync(token);
            foreach (var secret in new[] { "locked", fixedSlot.Id, task.Id, "draftRevision", "position", "requestId", "roster", "territory" })
                Assert.DoesNotContain(secret, data, StringComparison.OrdinalIgnoreCase);
            using var record = JsonDocument.Parse(data);
            var json = record.RootElement;
            Assert.False(json.GetProperty("stream").GetBoolean());
            Assert.Equal(Settings.Model, json.GetProperty("model").GetString());
            var options = JsonData.Read<PlacementInput>(Encoding.UTF8.GetBytes(json.GetProperty("messages")[1].GetProperty("content").GetString()!));
            Assert.Equal(options.Units.Length, json.GetProperty("format").GetProperty("properties").GetProperty("assignments").GetProperty("maxItems").GetInt32());
            Assert.All(options.Units, u =>
            {
                Assert.StartsWith(options.TeamId, u.UnitId);
                Assert.All(u.AllowedSlots, v => Assert.StartsWith("slot-" + options.TeamId + "-", v));
            });
            incoming.Add(options.TeamId);
            return Envelope(JsonData.Text(Choose(options)));
        }));
        var proposal = await new PlacementCoordinator().ProposeAsync(original.Edit(s), chat, Timeout);
        Assert.Equal(["A", "B"], incoming);
        Assert.Equal(locked, proposal.Draft.Roster[0]);
        Assert.NotEqual(s.Roster[1], proposal.Draft.Roster[1]);
        Assert.Equal(copy, JsonData.Text(s));
        var game = new FieldSession(proposal);
        var store = new FieldRecording(box.At("match"), game);
        game.Finish();
        store.Commit();
        var playback = FieldRecording.Verify(store.Target).Replay();
        playback.Seek(12);
        playback.Finish();
        Assert.Equal(game.Result, playback.Result);
        Assert.Equal(2, chat.Calls);
        foreach (var file in Directory.GetFiles(store.Target, "*", SearchOption.AllDirectories))
        {
            var text = File.ReadAllText(file);
            foreach (var hidden in new[] { Settings.Model, "allowedSlots", "/api/chat", "messages", "127.0.0.1", "Authorization" })
                Assert.DoesNotContain(hidden, text, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task InvalidSecondResponseRejectsWholeDraftThenAllowsManualFallback()
    {
        using var box = new Sandbox();
        var source = Automatic(box);
        var edited = source.Edit(source.Draft with
        {
            Roster = source.Draft.Roster.SetItem(2, source.Draft.Roster[2] with { DelayTicks = 212, Fixed = true })
        });
        string before = JsonData.Text(edited.Draft);
        var model = new FakeModel((key, options, _) => Task.FromResult(new ModelReply<PlacementReply>(key,
            key.TeamId == "A" ? Choose(options) : new([new("A1", "S2")]))));
        var plan = new PlacementCoordinator();
        var error = await Assert.ThrowsAsync<ValidationError>(() => plan.ProposeAsync(edited, model, Timeout));
        Assert.Equal("UNIT_UNKNOWN", error.Code);
        Assert.Equal(before, JsonData.Text(edited.Draft));
        var manual = edited.Edit(edited.Draft with { Teams = [.. edited.Draft.Teams.Select(t => t with { Placement = "manual" })] });
        var result = await plan.ProposeAsync(manual, model, Timeout);
        Assert.Equal(JsonData.Text(manual.Draft), JsonData.Text(result.Draft));
        Assert.Equal(2, model.Calls);
    }

    [Fact]
    public async Task NoRequestIfEverythingIsFixedOrCapacityInvalid()
    {
        using var box = new Sandbox();
        var source = Automatic(box);
        var fixedAll = source.Draft with { Roster = [.. source.Draft.Roster.Select(u => u with { Fixed = true })] };
        var model = new FakeModel((_, _, _) => throw new InvalidOperationException("Unexpected request"));
        var plan = new PlacementCoordinator();
        await plan.ProposeAsync(source.Edit(fixedAll), model, Timeout);
        var problem = await Assert.ThrowsAsync<ValidationError>(() => plan.ProposeAsync(source.Edit(source.Draft with { Slots = [] }), model, Timeout));
        Assert.Equal("CAPACITY", problem.Code);
        Assert.Equal(0, model.Calls);
    }

    [Fact]
    public async Task RetryAndChangedRevisionIgnoreLateReplies()
    {
        using var box = new Sandbox();
        var source = Automatic(box);
        var plan = new PlacementCoordinator();
        var pending = new TaskCompletionSource<ModelReply<PlacementReply>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var keys = new List<RequestKey>();
        var model = new FakeModel((key, options, _) =>
        {
            keys.Add(key);
            return keys.Count == 1 ? pending.Task : Task.FromResult(new ModelReply<PlacementReply>(key, Choose(options)));
        });
        var old = plan.ProposeAsync(source, model, Timeout);
        Assert.False(old.IsCompleted);
        var current = await plan.ProposeAsync(source, model, Timeout);
        pending.SetResult(new(keys[0], new([])));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => old);
        Assert.Equal(3, keys.Count);
        Assert.True(keys[1].DraftRevision > keys[0].DraftRevision);
        Assert.Equal(keys[2].DraftRevision, keys[1].DraftRevision);
        Assert.Equal(3, keys.DistinctBy(k => k.RequestId).Count());
        Assert.All(keys, k => { Assert.Equal("placement", k.Purpose); Assert.Null(k.PhaseId); });
        Assert.NotEqual(JsonData.Text(source.Draft), JsonData.Text(current.Draft));
        var mismatch = new FakeModel((_, options, _) => Task.FromResult(new ModelReply<PlacementReply>(keys[1], Choose(options))));
        var stale = await Assert.ThrowsAsync<ValidationError>(() => plan.ProposeAsync(source, mismatch, Timeout));
        Assert.Equal("STALE", stale.Code);
        var blocked = new TaskCompletionSource<ModelReply<PlacementReply>>();
        var discarded = plan.ProposeAsync(source, new FakeModel((_, _, _) => blocked.Task), Timeout);
        plan.Invalidate();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => discarded);
    }

    [Theory]
    [InlineData("a:cloud")]
    [InlineData("a-cloud:24b")]
    [InlineData("a/b/c")]
    [InlineData("http://host")]
    [InlineData("../file")]
    [InlineData("")]
    public void LocalModelNamesAreNotEndpoints(string name) =>
        Assert.Equal("LOCAL_SETTINGS", Assert.Throws<ValidationError>(() => new LocalSettings(name).Validate()).Code);

    [Theory]
    [InlineData("HTTP")]
    [InlineData("DISCONNECTED")]
    [InlineData("SIZE")]
    [InlineData("BAD_SHAPE")]
    public async Task HttpFaultsAreBoundedAndDoNotLeakMessages(string code)
    {
        using var box = new Sandbox();
        var source = Automatic(box);
        using var chat = new OllamaChat(Settings, new FakeHandler((_, _) => Task.FromResult(code switch
        {
            "HTTP" => new HttpResponseMessage(HttpStatusCode.Redirect) { Content = new StringContent("private") },
            "SIZE" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[OllamaChat.Limit + 1]) },
            "BAD_SHAPE" => Envelope("private"),
            _ => throw new HttpRequestException("private")
        })));
        var error = await Assert.ThrowsAsync<ValidationError>(() => new PlacementCoordinator().ProposeAsync(source, chat, Timeout));
        Assert.Equal(code, error.Code);
        Assert.Equal(1, chat.Calls);
        Assert.DoesNotContain("private", error.Message);
    }

    internal static HttpResponseMessage Envelope(string text) => new(HttpStatusCode.OK)
    {
        Content = new ByteArrayContent(JsonData.Write(new { message = new { content = text, role = "assistant" }, done = true, total_duration = 0 }))
    };

    internal sealed class FakeHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) => send(request, token);
    }

    private sealed class FakeModel(Func<RequestKey, PlacementInput, CancellationToken, Task<ModelReply<PlacementReply>>> reply) : IPlacementModel
    {
        public int Calls { get; private set; }
        public Task<ModelReply<PlacementReply>> PlaceAsync(RequestKey key, PlacementInput input, CancellationToken token)
        {
            Calls++;
            return reply(key, input, token);
        }
    }
}
