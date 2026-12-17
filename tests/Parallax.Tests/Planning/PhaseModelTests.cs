using System.Net;
using System.Text.Json;
using Parallax.Adapters;
using Parallax.Adapters.Planning;
using Parallax.App;
using Parallax.App.Planning;
using static Parallax.Tests.Planning.PlacementTests;

namespace Parallax.Tests.Planning;

public sealed class PhaseModelTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(3);
    private static readonly LocalSettings Local = new("example:local", Port: 13519);
    private static readonly TeamPhaseView View = new("A", 30, 2, "score",
        ["keep", "score", "bonus"], ["regular-public", "bonus-public"]);

    private sealed class Model(Func<RequestKey, CancellationToken, Task<ModelReply<string>>> answer) : IPhaseModel
    {
        public List<RequestKey> Sent { get; } = [];

        public Task<ModelReply<string>> ChooseAsync(RequestKey key, TeamPhaseView input, CancellationToken token)
        {
            Sent.Add(key);
            return answer(key, token);
        }
    }

    [Theory]
    [InlineData("keep")]
    [InlineData("score")]
    [InlineData("bonus")]
    public async Task OnlyFrozenTeamDataAndTheThreeChoiceGrammarAreSent(string choice)
    {
        const string privateId = "observerOnlyPhase";
        using var chat = new OllamaChat(Local, new FakeHandler(async (request, token) =>
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("http://127.0.0.1:13519/api/chat", request.RequestUri?.AbsoluteUri);
            Assert.Null(request.Headers.Authorization);
            string body = await request.Content!.ReadAsStringAsync(token);
            Assert.DoesNotContain(privateId, body);
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            Assert.Equal(Local.Model, root.GetProperty("model").GetString());
            Assert.False(root.GetProperty("stream").GetBoolean());
            var messages = root.GetProperty("messages");
            Assert.Equal(2, messages.GetArrayLength());
            Assert.Equal("system", messages[0].GetProperty("role").GetString());
            Assert.Equal("user", messages[1].GetProperty("role").GetString());
            using var info = JsonDocument.Parse(messages[1].GetProperty("content").GetString()!);
            var sent = info.RootElement;
            Assert.Equal(["teamId", "tick", "score", "policy", "allowedChoices", "publicTasks"],
                sent.EnumerateObject().Select(p => p.Name));
            Assert.Equal(JsonData.Text(View), sent.GetRawText());
            var format = root.GetProperty("format");
            Assert.Equal("object", format.GetProperty("type").GetString());
            Assert.False(format.GetProperty("additionalProperties").GetBoolean());
            Assert.Equal("choice", Assert.Single(format.GetProperty("required").EnumerateArray()).GetString());
            var only = Assert.Single(format.GetProperty("properties").EnumerateObject());
            Assert.Equal("choice", only.Name);
            Assert.Equal(["keep", "score", "bonus"], only.Value.GetProperty("enum").EnumerateArray().Select(c => c.GetString()));
            return Envelope(JsonData.Text(new { choice }));
        }));
        var answer = await PhaseModel.RequestAsync(chat, View, privateId, Limit, clock: new ManualTime());
        Assert.Equal(new PhaseAnswer(choice, "ok"), answer);
        Assert.Equal(1, chat.Calls);
    }

    [Theory]
    [InlineData("keep")]
    [InlineData("{}")]
    [InlineData("{\"choice\":\"unknown\"}")]
    [InlineData("{\"choice\":\"score\",\"choice\":\"bonus\"}")]
    [InlineData("{\"choice\":\"bonus\",\"unitId\":\"A1\"}")]
    [InlineData("{\"choice\":\"score\"}{}")]
    [InlineData("{\"choice\":\"score\"}")]
    public async Task MalformedOrUnofferedChoicesAreImmediatelyInvalid(string content)
    {
        var clock = new ManualTime();
        using var chat = new OllamaChat(Local, new FakeHandler((_, _) => Task.FromResult(Envelope(content))));
        var view = View with { AllowedChoices = ["keep", "bonus"] };
        var task = PhaseModel.RequestAsync(chat, view, "p1", Limit, clock: clock);
        Assert.True(task.IsCompletedSuccessfully);
        Assert.Equal(new PhaseAnswer("keep", "invalid"), await task);
        Assert.Equal(0, clock.GetTimestamp());
        Assert.Equal(1, chat.Calls);
    }

    [Fact]
    public async Task RetriesHaveUniqueKeysAndCannotConsumeAnEarlierReply()
    {
        RequestKey? first = null;
        var model = new Model((key, _) =>
        {
            first ??= key;
            return Task.FromResult(new ModelReply<string>(first, "bonus"));
        });
        var clock = new ManualTime();
        var ok = await PhaseModel.RequestAsync(model, View, "p1", Limit, clock: clock);
        var stale = await PhaseModel.RequestAsync(model, View, "p1", Limit, clock: clock);
        Assert.Equal(new PhaseAnswer("bonus", "ok"), ok);
        Assert.Equal(new PhaseAnswer("keep", "stale"), stale);
        Assert.Equal(2, model.Sent.Count);
        Assert.NotEqual(model.Sent[0].RequestId, model.Sent[1].RequestId);
        foreach (var key in model.Sent)
        {
            Assert.NotEqual(Guid.Empty, key.RequestId);
            Assert.Equal(new RequestKey(key.RequestId, View.Tick, View.TeamId, "phase", "p1"), key);
        }
    }

    [Theory]
    [InlineData("other-team")]
    [InlineData("other-phase")]
    [InlineData("other-purpose")]
    [InlineData("other-tick")]
    public async Task EveryPartOfTheRequestKeyIsChecked(string mismatch)
    {
        var model = new Model((key, _) => Task.FromResult(new ModelReply<string>(mismatch switch
        {
            "other-team" => key with { TeamId = "B" },
            "other-phase" => key with { PhaseId = "p2" },
            "other-purpose" => key with { Purpose = "placement" },
            _ => key with { DraftRevision = key.DraftRevision + 1 }
        }, "score")));
        Assert.Equal(new PhaseAnswer("keep", "stale"),
            await PhaseModel.RequestAsync(model, View, "p1", Limit, clock: new ManualTime()));
    }

    [Theory]
    [InlineData(2999, "ok")]
    [InlineData(3000, "timeout")]
    [InlineData(3001, "timeout")]
    public async Task DeadlineTakesPrecedenceOverSimultaneousAnswer(int milliseconds, string reason)
    {
        var clock = new ManualTime();
        var model = new Model((key, _) =>
        {
            clock.Advance(TimeSpan.FromMilliseconds(milliseconds));
            return Task.FromResult(new ModelReply<string>(key, "bonus"));
        });
        var result = await PhaseModel.RequestAsync(model, View, "p1", Limit, clock: clock);
        Assert.Equal(new PhaseAnswer(reason == "ok" ? "bonus" : "keep", reason), result);
    }

    [Theory]
    [InlineData("invalid")]
    [InlineData("disconnected")]
    public async Task DeadlineAlsoWinsWhenAnExceptionArrivesAtTheLimit(string kind)
    {
        var clock = new ManualTime();
        var model = new Model((_, _) =>
        {
            clock.Advance(Limit);
            if (kind == "invalid") throw new ValidationError("BAD_SHAPE", "invalid");
            throw new IOException();
        });
        Assert.Equal(new PhaseAnswer("keep", "timeout"),
            await PhaseModel.RequestAsync(model, View, "p1", Limit, clock: clock));
    }

    [Fact]
    public async Task ATimeoutCancelsThePendingRequestAndRejectsALateSuccess()
    {
        var clock = new ManualTime();
        var delayed = new TaskCompletionSource<ModelReply<string>>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken issued = default;
        var model = new Model((_, ct) => { issued = ct; return delayed.Task; });
        var answer = PhaseModel.RequestAsync(model, View, "p1", Limit, clock: clock);
        clock.Advance(Limit - TimeSpan.FromTicks(1));
        Assert.False(answer.IsCompleted);
        clock.Advance(TimeSpan.FromTicks(1));
        Assert.Equal(new PhaseAnswer("keep", "timeout"), await answer);
        Assert.True(issued.IsCancellationRequested);
        delayed.SetResult(new(Assert.Single(model.Sent), "bonus"));
        Assert.Equal(new PhaseAnswer("keep", "timeout"), await answer);
    }

    [Theory]
    [InlineData("connection")]
    [InlineData("http")]
    public async Task LostServiceWaitsOnlyForTheBalanceOfTheOriginalDeadline(string fault)
    {
        var clock = new ManualTime();
        using var chat = new OllamaChat(Local, new FakeHandler((_, _) =>
        {
            clock.Advance(TimeSpan.FromMilliseconds(725));
            if (fault == "connection") throw new HttpRequestException("offline");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        }));
        var answer = PhaseModel.RequestAsync(chat, View, "p1", Limit, clock: clock);
        Assert.False(answer.IsCompleted);
        clock.Advance(TimeSpan.FromMilliseconds(2274));
        Assert.False(answer.IsCompleted);
        clock.Advance(TimeSpan.FromMilliseconds(1));
        Assert.Equal(new PhaseAnswer("keep", "disconnected"), await answer);
        Assert.Equal(1, chat.Calls);
    }

    [Fact]
    public async Task ASubMillisecondBalanceIsNotTreatedAsAnExpiredDeadline()
    {
        var clock = new ManualTime();
        var model = new Model((_, _) =>
        {
            clock.Advance(Limit - TimeSpan.FromTicks(1));
            throw new IOException();
        });
        var answer = PhaseModel.RequestAsync(model, View, "p1", Limit, clock: clock);
        Assert.False(answer.IsCompleted);
        clock.Advance(TimeSpan.FromTicks(1));
        Assert.Equal(new PhaseAnswer("keep", "disconnected"), await answer);
    }

    [Theory]
    [InlineData("before")]
    [InlineData("pending")]
    [InlineData("disconnected")]
    public async Task ExplicitCancellationNeverProducesAnAnswer(string when)
    {
        using var stop = new CancellationTokenSource();
        var clock = new ManualTime();
        var model = new Model((_, ct) =>
        {
            if (when == "disconnected") throw new IOException();
            return Never(ct);
        });
        if (when == "before") stop.Cancel();
        var answer = PhaseModel.RequestAsync(model, View, "p1", Limit, stop.Token, clock);
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => answer);
        Assert.Equal(when == "before" ? 0 : 1, model.Sent.Count);

        static async Task<ModelReply<string>> Never(CancellationToken token)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            throw new InvalidOperationException();
        }
    }
}
