using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Parallax.App;
using Parallax.App.Planning;

namespace Parallax.Adapters.Planning;

public sealed partial record LocalSettings(string Model, int Port = 11434, int Seconds = 60)
{
    [GeneratedRegex(@"\A[A-Za-z0-9_][A-Za-z0-9_.-]*(?:/[A-Za-z0-9_][A-Za-z0-9_.-]*)?(?::[A-Za-z0-9_][A-Za-z0-9_.-]*)?\z",
        RegexOptions.CultureInvariant)]
    private static partial Regex LocalName();

    // Identify the configured model across recordings without copying the local alias or endpoint.
    public string ModelId => JsonData.Digest(Encoding.UTF8.GetBytes(Model));
    public TimeSpan Timeout => TimeSpan.FromSeconds(Seconds);

    public void Validate()
    {
        if (Model.Length is < 1 or > 128 || !LocalName().IsMatch(Model) || Model.Contains("cloud", StringComparison.OrdinalIgnoreCase) ||
            Port is < 1 or > 65535 || Seconds is < 1 or > 600)
            throw new ValidationError("LOCAL_SETTINGS", "Choose a local model name, port 1–65535 and timeout 1–600 seconds.");
    }
}

public sealed record ChoiceReply(string Choice);

public static class PlannerJson
{
    public static PlacementReply Placement(ReadOnlySpan<byte> input) =>
        PlacementRules.Shape(JsonData.Read<PlacementReply>(input));

    public static string Choice(ReadOnlySpan<byte> input) =>
        JsonData.Read<ChoiceReply>(input).Choice switch
        {
            "score" => "score", "bonus" => "bonus", "keep" => "keep",
            _ => throw new ValidationError("BAD_SHAPE", "Expected one permitted choice.")
        };
}

/// <summary>Explicit, loopback-only inference. No model discovery, proxy, redirects, credentials or background retries.</summary>
public sealed partial class OllamaChat : IPlacementModel, IDisposable
{
    public const int Limit = 1024 * 1024;
    private readonly HttpClient client;
    private readonly LocalSettings settings;
    private int calls;
    public int Calls => Volatile.Read(ref calls);
    private static readonly UriBuilder Local = new(Uri.UriSchemeHttp, IPAddress.Loopback.ToString()) { Path = "/api/chat" };

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Skip)]
    private sealed record ChatMessage(string Content);
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Skip)]
    private sealed record ChatResponse(ChatMessage Message, bool Done = true,
        [property: JsonPropertyName("prompt_eval_count")] int? Input = null,
        [property: JsonPropertyName("eval_count")] int? Output = null);

    internal Action? BeforeSend { get; init; }
    internal Action<int, int>? CountTokens { get; init; }

    public OllamaChat(LocalSettings config, HttpMessageHandler? transport = null)
    {
        config.Validate();
        settings = config;
        client = new(transport ?? new SocketsHttpHandler
        {
            AllowAutoRedirect = false, UseProxy = false, UseCookies = false, AutomaticDecompression = DecompressionMethods.None,
            MaxResponseHeadersLength = 32
        })
        {
            Timeout = Timeout.InfiniteTimeSpan, MaxResponseContentBufferSize = Limit,
            BaseAddress = new UriBuilder(Local.Uri) { Port = config.Port }.Uri
        };
    }

    private static object Format(PlacementInput input)
    {
        // List each ID exactly once in the grammar. Every offered slot remains selectable by the model.
        var choices = input.Units.Select(u => new
        {
            type = "object", additionalProperties = false, required = new[] { "unitId", "slotId" },
            properties = new
            {
                unitId = new { type = "string", @enum = new[] { u.UnitId } },
                slotId = new { type = "string", @enum = u.AllowedSlots }
            }
        }).ToArray();
        return new
        {
            type = "object", additionalProperties = false, required = new[] { "assignments" },
            properties = new
            {
                assignments = new { type = "array", minItems = choices.Length, maxItems = choices.Length,
                    prefixItems = choices }
            }
        };
    }

    public async Task<ModelReply<PlacementReply>> PlaceAsync(RequestKey key, PlacementInput input, CancellationToken token)
    {
        const string instruction = "Place each game piece exactly once, in the given order. For each unitId pick a different " +
            "slotId from that unit's allowedSlots. Reply with only the requested JSON assignments.";
        var data = await ChatAsync(input, Format(input), instruction, token).ConfigureAwait(false);
        return new(key, PlannerJson.Placement(data));
    }

    internal async Task<byte[]> ChatAsync<T>(T input, object format, string instruction, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var payload = JsonData.Write(new
        {
            settings.Model, stream = false, format,
            messages = new[]
            {
                new { role = "system", content = instruction },
                new { role = "user", content = JsonData.Text(input) }
            },
            options = new { temperature = 0 }
        });
        if (payload.Length > Limit * 4) throw new ValidationError("SIZE", "Placement input is too large.");
        using var request = new HttpRequestMessage(HttpMethod.Post, client.BaseAddress) { Content = new ByteArrayContent(payload) };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
        BeforeSend?.Invoke();
        Interlocked.Increment(ref calls);
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw new ValidationError("HTTP", "Local inference failed. Check the running service and installed model.");
        if (response.Content.Headers.ContentLength > Limit)
            throw new ValidationError("SIZE", "Local response exceeded 1 MiB.");
        await using var body = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var data = new MemoryStream();
        var buffer = new byte[8192];
        while (true)
        {
            int read = await body.ReadAsync(buffer, token).ConfigureAwait(false);
            if (read == 0) break;
            if (data.Length + read > Limit) throw new ValidationError("SIZE", "Local response exceeded 1 MiB.");
            data.Write(buffer, 0, read);
        }
        var envelope = JsonData.Read<ChatResponse>(data.GetBuffer().AsSpan(0, (int)data.Length));
        CountTokens?.Invoke(Math.Max(0, envelope.Input ?? 0), Math.Max(0, envelope.Output ?? 0));
        if (!envelope.Done) throw new ValidationError("BAD_SHAPE", "Incomplete local response.");
        return Encoding.UTF8.GetBytes(envelope.Message.Content);
    }

    public void Dispose() => client.Dispose();
}
