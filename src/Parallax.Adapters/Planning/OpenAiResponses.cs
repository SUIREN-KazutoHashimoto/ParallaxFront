using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Parallax.App;

namespace Parallax.Adapters.Planning;

/// <summary>One outbound request per explicit decision. No conversation, tools, redirects or background retries.</summary>
internal sealed class OpenAiResponses(HttpMessageHandler? transport) : IDisposable
{
    private const string Endpoint = "https://api.openai.com/v1/responses";
    private const int ResponseLimit = 1024 * 1024;
    private readonly HttpClient client = new(transport ?? new SocketsHttpHandler
    {
        AllowAutoRedirect = false, UseCookies = false, UseProxy = false, AutomaticDecompression = DecompressionMethods.None,
        MaxResponseHeadersLength = 32, ActivityHeadersPropagator = null
    }) { Timeout = Timeout.InfiniteTimeSpan };

    internal static void ValidateKey(string key)
    {
        if (key is not { Length: >= 1 and <= 2048 } || key.Any(c => c < '!' || c > '~'))
            throw new ValidationError("OPENAI_KEY", "Set an OpenAI API key for this session.");
    }

    internal async Task<byte[]> SendAsync(string model, string key, string instructions, object projection,
        object schema, int maxOutput, Action reserve, Action<int, int> account, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        ValidateKey(key);
        var payload = JsonData.Write(new
        {
            model, instructions, input = JsonData.Text(projection), stream = false, store = false,
            max_output_tokens = maxOutput,
            text = new { format = new { type = "json_schema", name = "game_choice", strict = true, schema } }
        });
        if (payload.Length > 4 * ResponseLimit)
            throw new ValidationError("SIZE", "Decision input exceeds 4 MiB.");
        using var request = new HttpRequestMessage(HttpMethod.Post, Endpoint) { Content = new ByteArrayContent(payload) };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        token.ThrowIfCancellationRequested();
        reserve();
        try
        {
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token)
                .ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                throw response.StatusCode switch
                {
                    HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden =>
                        new ValidationError("OPENAI_AUTH", "OpenAI authentication or project access failed."),
                    HttpStatusCode.TooManyRequests =>
                        new ValidationError("OPENAI_RATE", "OpenAI rate or usage limit reached."),
                    _ => new ValidationError("OPENAI_HTTP", "OpenAI request failed. Check model and account settings.")
                };

            if (response.Content.Headers.ContentLength > ResponseLimit) throw Oversized();
            await using var body = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
            using var data = new MemoryStream();
            var buffer = new byte[8192];
            while (true)
            {
                int read = await body.ReadAsync(buffer, token).ConfigureAwait(false);
                if (read == 0) break;
                if (data.Length + read > ResponseLimit) throw Oversized();
                data.Write(buffer, 0, read);
            }
            token.ThrowIfCancellationRequested();
            return Extract(data.GetBuffer().AsMemory(0, (int)data.Length), account);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Do not surface raw network exceptions or request details to the UI or log.
            throw new OperationCanceledException(token);
        }
        catch (Exception e) when (e is IOException or HttpRequestException or OperationCanceledException)
        {
            throw new ValidationError("DISCONNECTED", "Cannot reach OpenAI.");
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
        {
            throw Invalid();
        }
    }

    private static ValidationError Oversized() => new("SIZE", "OpenAI response exceeds 1 MiB.");
    private static ValidationError Invalid() => new("BAD_SHAPE", "Expected one complete OpenAI response.");

    private static byte[] Extract(ReadOnlyMemory<byte> data, Action<int, int> account)
    {
        using var doc = JsonDocument.Parse(data, new JsonDocumentOptions { MaxDepth = 32, AllowDuplicateProperties = false });
        var root = doc.RootElement;
        if (root.TryGetProperty("usage", out var usage) && usage.ValueKind != JsonValueKind.Null)
        {
            int input = usage.GetProperty("input_tokens").GetInt32(), output = usage.GetProperty("output_tokens").GetInt32();
            if (input < 0 || output < 0) throw Invalid();
            // Usage can be billed even for incomplete or refused answers.
            account(input, output);
        }
        if (root.GetProperty("status").GetString() != "completed" ||
            root.TryGetProperty("error", out var error) && error.ValueKind != JsonValueKind.Null ||
            root.TryGetProperty("incomplete_details", out var details) && details.ValueKind != JsonValueKind.Null)
            throw Invalid();

        string? text = null;
        foreach (var item in root.GetProperty("output").EnumerateArray())
        {
            var kind = item.GetProperty("type").GetString();
            if (kind == "reasoning") continue;
            if (kind != "message" || text != null ||
                item.TryGetProperty("role", out var role) && role.GetString() != "assistant" ||
                item.TryGetProperty("status", out var state) && state.GetString() != "completed")
                throw Invalid();
            var content = item.GetProperty("content");
            if (content.GetArrayLength() != 1) throw Invalid();
            var part = content[0];
            if (part.GetProperty("type").GetString() == "refusal")
                throw new ValidationError("OPENAI_REFUSAL", "Model declined this game request.");
            if (part.GetProperty("type").GetString() != "output_text") throw Invalid();
            text = part.GetProperty("text").GetString() ?? throw Invalid();
        }
        return Encoding.UTF8.GetBytes(text ?? throw Invalid());
    }

    public void Dispose() => client.Dispose();
}
