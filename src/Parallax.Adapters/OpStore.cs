using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;
using Parallax.Adapters.Planning;
using Parallax.App;
using Parallax.Core.Operations;

namespace Parallax.Adapters;

/// <summary>
/// Operation records contain the exact starting inputs, policy changes and an event journal
/// indexed by tick range. Playback recomputes the match, verifying checkpoints and the journal
/// rather than trusting potentially stale or edited model state from disk.
/// </summary>
public static class OpStore
{
    private const int Interval = 300;
    private const int ScenarioLimit = 64 * 1024 * 1024;
    private const int DirectiveLimit = 8 * 1024 * 1024;
    private const int JournalLimit = 256 * 1024 * 1024;
    private const int MaxChunks = 121; // At most 3,600 seconds at 10 Hz, including tick 0.
    private const string ScenarioFile = "scenario.json", Commands = "directives.json", Header = "match.json";
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new KindName() },
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        MaxDepth = 32
    };

    // The MOD schema allows exact, named kinds. The default enum converter also accepts
    // case-insensitive names and comma-separated flag combinations for non-flag enums.
    private sealed class KindName : JsonConverter<Kind>
    {
        public override Kind Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.String && reader.GetString() is { } name &&
                Enum.TryParse<Kind>(name, out var kind) && Enum.GetName(kind) == name)
                return kind;
            throw new JsonException("Unknown unit kind.");
        }

        public override void Write(Utf8JsonWriter writer, Kind kind, JsonSerializerOptions options) =>
            writer.WriteStringValue(kind.ToString());
    }

    private sealed record Manifest(int Format, string Ruleset, int Tick, string Digest,
        string ScenarioHash, string DirectivesHash, Dictionary<int, string> Checkpoints, int EventCount);

    // v2 and v3 share the planner audit and object journal. The ruleset selects
    // how the initial inputs are simulated, including v3 base and sortie state.
    private static int Format(string ruleset) => ruleset switch
    {
        "operation-v1" => 1,
        "operation-v2" => 2,
        "operation-v3" => 3,
        _ => throw new ArgumentException("Unknown operation ruleset.")
    };

    private sealed record Inputs(Directive[] Directives, PlannerEntry[] Plans);
    private sealed record Block(IEnumerable<Incident> Events, IEnumerable<ObjectEvent> Objects);

    public static void SaveScenario(string path, Scenario scenario)
    {
        Formation.Validate(scenario);
        byte[] bytes = Encode(scenario, ScenarioLimit);
        WriteNew(path, stream => stream.Write(bytes));
    }

    public static Scenario LoadScenario(string path) => Checked(() =>
    {
        var result = Decode<Scenario>(BoundedFiles.Read(path, ScenarioLimit));
        Formation.Validate(result);
        return result;
    });

    private static byte[] Encode<T>(T data, int limit)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(data, Options);
        Require(bytes.Length <= limit, "size");
        return bytes;
    }

    private static T Decode<T>(byte[] bytes) where T : class =>
        JsonSerializer.Deserialize<T>(bytes, Options) ?? throw new ArgumentException("Empty data.");

    private static T Checked<T>(Func<T> read)
    {
        try { return read(); }
        catch (Exception e) when (e is ValidationError or JsonException or InvalidDataException or
            EndOfStreamException or OverflowException)
        {
            throw new ArgumentException("Invalid operation file.", e);
        }
    }

    private static void Require(bool valid, string field)
    {
        if (!valid) throw new ArgumentException($"Invalid operation record ({field}).");
    }

    private static void WriteNew(string path, Action<Stream> write)
    {
        path = Path.GetFullPath(path);
        try { OutputFiles.RequireUnused(path); }
        catch (ValidationError e) { throw new ArgumentException(e.Message, e); }
        string folder = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(folder);
        string temp = Path.Combine(folder, $".{Guid.NewGuid():N}.tmp");
        var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            using (output)
            {
                write(output);
                output.Flush(true);
            }
            File.Move(temp, path);
        }
        catch
        {
            File.Delete(temp);
            throw;
        }
    }

    public static void Save(string path, Operation game)
    {
        Formation.Validate(game.Scenario);
        int format = Format(game.Scenario.Ruleset);
        // On rewind the parent timeline can still be present in memory. A phase is
        // decided now, but its command is queued for the following tick.
        var inputs = new Inputs(
            [.. game.Directives.Where(d => d.Tick <= game.Tick + 1)],
            [.. game.Plans.Where(p => p.Tick <= game.Tick)]);
        if (format >= 2) ValidatePlans(game.Scenario, inputs, game.Tick);
        else Require(inputs.Plans.Length == 0, "v1 planner history");
        WriteNew(path, stream =>
        {
            using var zip = new ZipArchive(stream, ZipArchiveMode.Create, true);
            string Put<T>(string name, T data, int limit)
            {
                var bytes = Encode(data, limit);
                using var entry = zip.CreateEntry(name, CompressionLevel.Fastest).Open();
                entry.Write(bytes);
                return JsonData.Digest(bytes);
            }

            var scenario = Put(ScenarioFile, game.Scenario, ScenarioLimit);
            var directives = format >= 2 ? Put(Commands, inputs, DirectiveLimit) : Put(Commands, inputs.Directives, DirectiveLimit);
            foreach (var (name, events) in Journal(game))
                Put(name, events, JournalLimit);
            Put(Header, new Manifest(format, game.Scenario.Ruleset, game.Tick, game.Digest(), scenario,
                directives, Checkpoints(game), game.Events.Count), BoundedFiles.ManifestLimit);
        });
    }

    private static Dictionary<int, string> Checkpoints(Operation game) =>
        game.Hashes.Where(p => p.Key <= game.Tick).OrderBy(p => p.Key).ToDictionary();

    // Only the normalized game choices and token counts may enter the audit. Untrusted
    // records must never select a live provider or install connection settings.
    private static void ValidatePlans(Scenario scenario, Inputs inputs, int tick)
    {
        Require(inputs.Plans.Length <= 2 * (1 + tick / 10), "planner count");
        if (inputs.Plans.Length == 0) return;
        var commands = inputs.Directives.ToHashSet();
        int last = -1;
        HashSet<(int Tick, int Team)> seen = [];
        foreach (var p in inputs.Plans)
        {
            if (p == null || p.Team is < 0 or > 1 || p.Tick < 0 || p.Tick < last || p.Tick > tick ||
                !seen.Add((p.Tick, p.Team)) || p.Provider is not ("ollama" or "openai") ||
                p.ModelId is not { Length: 64 } || !p.ModelId.All(char.IsAsciiHexDigitLower) ||
                p.InputTokens < 0 || p.OutputTokens < 0)
                throw new ArgumentException("Invalid planner entry.");
            last = p.Tick;
            if (p.Purpose == "placement")
            {
                Require(p.Tick == 0 && p.Reason == "ok" && OperationPlanner.ValidLayout(scenario, p.Team, p.Choice),
                    "placement decision");
                continue;
            }

            Require(p.Purpose == "phase" && p.Tick > 0 && p.Tick % 10 == 0 &&
                p.Choice is "keep" or "normal" or "support", "phase decision");
            Require(p.Reason == "ok" || (p.Choice == "keep" && p.Reason is "timeout" or "disconnected" or
                "limit" or "key" or "auth" or "rate" or "refusal" or "http" or "invalid" or "stale" or "cancelled"),
                "decision reason");
            if (p.Choice != "keep")
                Require(commands.Contains(new(p.Tick + 1, p.Team, p.Choice == "support")), "decision command");
        }
    }

    // Lazily serialize one block at a time. No snapshot or second event timeline is retained.
    private static IEnumerable<(string Name, object Entries)> Journal(Operation game)
    {
        var events = game.Events;
        var objects = game.ObjectEvents;
        bool withObjects = Format(game.Scenario.Ruleset) >= 2;
        int cursor = 0, objectCursor = 0;
        for (int start = 0; start <= game.Tick; start += Interval)
        {
            int first = cursor;
            while (cursor < events.Count && events[cursor].Tick < start + Interval) cursor++;
            var incidents = events.Skip(first).Take(cursor - first);
            int objectFirst = objectCursor;
            while (objectCursor < objects.Count && objects[objectCursor].Tick < start + Interval) objectCursor++;
            yield return ($"events/{start:D5}.json", withObjects
                ? new Block(incidents, objects.Skip(objectFirst).Take(objectCursor - objectFirst))
                : incidents);
        }
        Require(cursor == events.Count && objectCursor == objects.Count, "journal");
    }

    public static Operation Load(string path) => Checked(() =>
    {
        BoundedFiles.NoLinks(path);
        using var file = File.OpenRead(path);
        using var zip = new ZipArchive(file, ZipArchiveMode.Read);
        Require(zip.Entries.Count is >= 4 and <= MaxChunks + 3, "file count");
        var entries = zip.Entries.ToDictionary(entry => entry.FullName, StringComparer.Ordinal);

        byte[] Read(string name, int limit)
        {
            if (!entries.Remove(name, out var entry) || entry.Length > limit)
                throw new ArgumentException($"Missing or oversized record ({name}).");
            using var source = entry.Open();
            var bytes = new byte[checked((int)entry.Length)];
            source.ReadExactly(bytes);
            Require(source.ReadByte() == -1, name);
            return bytes;
        }

        var header = Decode<Manifest>(Read(Header, BoundedFiles.ManifestLimit));
        Require(header.Format == Format(header.Ruleset) && header.Tick is >= 0 and <= 36000, Header);
        var bytes = Read(ScenarioFile, ScenarioLimit);
        Require(header.ScenarioHash == JsonData.Digest(bytes), ScenarioFile);
        var scenario = Decode<Scenario>(bytes);
        Formation.Validate(scenario);
        Require(scenario.Ruleset == header.Ruleset, "ruleset");
        Require(header.Tick <= scenario.Seconds * 10 && entries.Count == header.Tick / Interval + 2, "tick");

        bytes = Read(Commands, DirectiveLimit);
        Require(header.DirectivesHash == JsonData.Digest(bytes), Commands);
        var inputs = header.Format >= 2 ? Decode<Inputs>(bytes) : new Inputs(Decode<Directive[]>(bytes), []);
        if (header.Format >= 2) ValidatePlans(scenario, inputs, header.Tick);
        var directives = inputs.Directives;
        var game = new Operation(scenario);
        foreach (var input in directives)
        {
            if (input == null || input.Team is < 0 or > 1 || input.Tick <= game.Tick || input.Tick > header.Tick + 1)
                throw new ArgumentException("Invalid policy change.");
            game.RunTo(input.Tick - 1);
            Require(game.Tick == input.Tick - 1 && game.Winner < 0, "directive tick");
            game.SetPolicy(input.Team, input.Support);
        }
        game.RunTo(header.Tick);
        Require(game.Tick == header.Tick && game.Digest() == header.Digest, "state");
        Require(game.Directives.SequenceEqual(directives), Commands);
        Require(game.Events.Count == header.EventCount, "event count");
        Require(Checkpoints(game).SequenceEqual(header.Checkpoints.OrderBy(p => p.Key)), "checkpoints");

        foreach (var (name, events) in Journal(game))
        {
            // Compare against the canonical event stream without constructing a second list.
            var expected = Encode(events, JournalLimit);
            if (!entries.Remove(name, out var entry) || entry.Length != expected.Length)
                throw new ArgumentException($"Missing or unexpected event data ({name}).");
            using var source = entry.Open();
            Span<byte> buffer = new byte[8192];
            for (int offset = 0; offset < expected.Length; offset += buffer.Length)
            {
                var block = buffer[..Math.Min(buffer.Length, expected.Length - offset)];
                source.ReadExactly(block);
                Require(block.SequenceEqual(expected.AsSpan(offset, block.Length)), name);
            }
            Require(source.ReadByte() == -1, name);
        }
        Require(entries.Count == 0, "unknown entries");
        // External decisions are evidence, not live requests. Directives already reproduced
        // their consequences above. Install only verified history after the full replay.
        foreach (var plan in inputs.Plans)
        {
            Require(plan.Tick < game.Tick || game.Winner < 0, "decision after match");
            game.RecordPlan(plan);
        }
        return game;
    });
}
