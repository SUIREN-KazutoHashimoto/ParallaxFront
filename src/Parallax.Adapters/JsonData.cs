using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Parallax.App;
using Parallax.Core;

namespace Parallax.Adapters;

public static class JsonData
{
    // The default serializer also rejects comments, trailing commas and extra root values.
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = false,
        MaxDepth = 64,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true
    };

    public static T Read<T>(ReadOnlySpan<byte> bytes) where T : notnull
    {
        try
        {
            return JsonSerializer.Deserialize<T>(bytes, Options) ?? throw new JsonException();
        }
        catch (JsonException e)
        {
            throw new ValidationError("BAD_SHAPE", "Expected strict UTF-8 JSON matching the declared schema.", e.Path ?? "$");
        }
    }

    public static byte[] Write<T>(T value) => JsonSerializer.SerializeToUtf8Bytes(value, Options);
    public static string Text<T>(T value) => Encoding.UTF8.GetString(Write(value));
    public static string Digest(ReadOnlySpan<byte> bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    public static ScenarioDraft Scenario(ReadOnlySpan<byte> bytes)
    {
        var draft = Read<ScenarioDraft>(bytes);
        ScenarioCompiler.Compile(draft);
        return draft;
    }
}

public sealed record TraceRow(long Tick, object?[] State, string Sha256)
{
    public static TraceRow Project(WorldState state)
    {
        var units = state.Units.Select(u => new object[]
        {
            u.Self.Id, u.Self.X, u.Self.Y, u.Self.Z, u.Known.X, u.Known.Created,
            u.Known.Received, MarkerBoard.ModeName(u.Mode)
        }).ToArray();
        var pending = state.Pending.Select(n => new object[] { n.Due, n.Recipient, n.Created, n.X }).ToArray();
        object?[] projected = [state.Tick, state.MarkerX, units, pending, new[] {state.Scores.A, state.Scores.B},
            state.Result?.Reason, state.Result?.Winner];
        return new(state.Tick, projected, JsonData.Digest(JsonData.Write(projected)));
    }
}
