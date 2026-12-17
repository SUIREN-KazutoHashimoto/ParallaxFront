using System.Text;
using Parallax.App;
using Parallax.App.Fields;
using Parallax.App.Planning;

namespace Parallax.Adapters.Planning;

public sealed record PlannerRoute(string TeamId, string Purpose, string Provider, string Model,
    int Port = 11434, int Seconds = 60)
{
    public string ModelId => JsonData.Digest(Encoding.UTF8.GetBytes(Model));

    public void Validate()
    {
        if (!FieldValidator.IsId(TeamId) || Purpose is not ("placement" or "phase") ||
            Provider is not ("ollama" or "openai") || Seconds is < 1 or > 600 ||
            Model is not { Length: >= 1 and <= 128 } || Model.StartsWith("sk-", StringComparison.OrdinalIgnoreCase))
            throw new ValidationError("ROUTE", "Invalid controller, model or timeout.");
        if (Provider == "ollama") new LocalSettings(Model, Port, Seconds).Validate();
        else if (!char.IsAsciiLetterOrDigit(Model[0]) ||
                 Model.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_' or '.' or ':')))
            throw new ValidationError("ROUTE", "Choose an OpenAI model identifier.");
    }
}

public sealed record PlannerUsage(string TeamId, string Purpose, string Provider, string ModelId,
    string Reason, int InputTokens, int OutputTokens)
{
    public bool Sent { get; init; } = true;
    public long Tick { get; init; }
}

/// <summary>Explicit per-match routes and budget. No route is inferred from a save, MOD or credential.</summary>
public sealed partial class PlannerRouter : IPlacementModel, IPhaseModel, IDisposable
{
    private readonly Dictionary<(string Team, string Purpose), PlannerRoute> routes = [];
    private readonly object gate = new();
    private readonly List<PlannerUsage> usage = [];
    private readonly int maxCalls, maxOutputTokens;
    private readonly Func<string?> keySource;
    private readonly OpenAiResponses openAi;
    private readonly HttpMessageHandler? transport;
    private readonly CancellationTokenSource shutdown = new();
    private int calls;

    public int Calls => Volatile.Read(ref calls);
    public PlannerUsage? LastUsage { get { lock (gate) return usage.LastOrDefault(); } }
    public IReadOnlyList<PlannerUsage> Usage { get { lock (gate) return usage.ToArray(); } }

    public PlannerRouter(IEnumerable<PlannerRoute> routes, int maxCalls = 12, int maxOutputTokens = 8192,
        Func<string?>? apiKey = null, HttpMessageHandler? transport = null)
    {
        if (maxCalls is < 0 or > 30000 || maxOutputTokens is < 16 or > 32768)
            throw new ValidationError("MODEL_LIMIT", "Expected 0–30000 requests and 16–32768 output tokens per request.");
        foreach (var route in routes)
        {
            route.Validate();
            if (!this.routes.TryAdd((route.TeamId, route.Purpose), route))
                throw new ValidationError("ROUTE", "Only one provider per team and purpose is allowed.");
        }
        this.maxCalls = maxCalls;
        this.maxOutputTokens = maxOutputTokens;
        keySource = apiKey ?? ApiKeyVault.Resolve;
        this.transport = transport;
        openAi = new(transport);
    }

    // Injected transports are shared by all test routes. Only the router owns them.
    private sealed class Relay(HttpMessageHandler handler) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            using var invoker = new HttpMessageInvoker(handler, disposeHandler: false);
            return await invoker.SendAsync(request, ct).ConfigureAwait(false);
        }
    }

    private string ResolveKey()
    {
        string? key;
        try { key = keySource(); }
        catch (Exception) { throw new ValidationError("OPENAI_KEY", "Could not read the OpenAI credential."); }
        OpenAiResponses.ValidateKey(key ?? "");
        return key!;
    }

    private static string Reason(string code) => code switch
    {
        "TIMEOUT" => "timeout", "DISCONNECTED" => "disconnected", "STALE" => "stale",
        "CALL_LIMIT" => "limit", "OPENAI_KEY" => "key", "OPENAI_AUTH" => "auth", "OPENAI_RATE" => "rate",
        "OPENAI_REFUSAL" => "refusal", "OPENAI_HTTP" or "HTTP" => "http", _ => "invalid"
    };

    private delegate Task<byte[]> Send(string instructions, object input, object schema);
    private async Task<T> Decide<T>(string teamId, string purpose, Func<OllamaChat, CancellationToken, Task<T>> local,
        Func<Send, Task<T>> cloud, CancellationToken token, long tick = 0)
    {
        token.ThrowIfCancellationRequested();
        if (!routes.TryGetValue((teamId, purpose), out var route))
            throw new ValidationError("ROUTE", "No model selected for this team and purpose.");
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token, shutdown.Token);
        stop.CancelAfter(TimeSpan.FromSeconds(route.Seconds));
        var ct = stop.Token;
        bool sent = false;
        int input = 0, output = 0;
        string reason = "invalid";

        static ValidationError Limit() => new("CALL_LIMIT", "The match request limit has been reached.");
        void Reserve()
        {
            ct.ThrowIfCancellationRequested();
            lock (gate)
            {
                if (calls >= maxCalls || sent) throw Limit();
                calls++;
                sent = true;
            }
        }
        void Account(int usedInput, int usedOutput) => (input, output) = (usedInput, usedOutput);
        try
        {
            if (Calls >= maxCalls) throw Limit();
            T result;
            if (route.Provider == "ollama")
            {
                using var model = new OllamaChat(new(route.Model, route.Port, route.Seconds),
                    transport == null ? null : new Relay(transport)) { BeforeSend = Reserve, CountTokens = Account };
                result = await local(model, ct).WaitAsync(ct).ConfigureAwait(false);
            }
            else
            {
                // Opening a locked OS credential store may block. Never do that on the UI thread.
                var secret = await Task.Run(ResolveKey, ct).WaitAsync(ct).ConfigureAwait(false);
                result = await cloud((prompt, data, schema) =>
                    openAi.SendAsync(route.Model, secret, prompt, data, schema,
                        maxOutputTokens, Reserve, Account, ct)).WaitAsync(ct).ConfigureAwait(false);
            }
            ct.ThrowIfCancellationRequested();
            reason = "ok";
            return result;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested || shutdown.IsCancellationRequested)
        {
            reason = "cancelled";
            throw new OperationCanceledException(ct);
        }
        catch (OperationCanceledException)
        {
            reason = "timeout";
            throw new ValidationError("TIMEOUT", "Model request timed out.");
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException)
        {
            reason = "disconnected";
            throw new ValidationError("DISCONNECTED", "Model unavailable.");
        }
        catch (ValidationError error)
        {
            reason = Reason(error.Code);
            // A malformed provider JSON property name can itself contain private data.
            if (error.JsonPath != null) throw new ValidationError(error.Code, "Invalid model response.");
            throw;
        }
        finally
        {
            lock (gate)
                usage.Add(new(teamId, purpose, route.Provider, route.ModelId, reason, input, output) { Sent = sent, Tick = tick });
        }
    }

    public void Dispose()
    {
        if (shutdown.IsCancellationRequested) return;
        shutdown.Cancel();
        openAi.Dispose();
        shutdown.Dispose();
    }
}
