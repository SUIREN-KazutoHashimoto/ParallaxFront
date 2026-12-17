using System.Collections.Immutable;
using System.Text.RegularExpressions;
using Parallax.Core;

namespace Parallax.App;

public sealed class ValidationError(string code, string detail, string? jsonPath = null,
    string? packId = null, string? file = null) : Exception(detail)
{
    public string Code { get; } = code;
    public string? JsonPath { get; } = jsonPath;
    public string? PackId { get; } = packId;
    public string? File { get; } = file;

    public ValidationError At(string pack, string path) =>
        new(Code, Message, JsonPath, PackId ?? pack, File ?? path);
}

public sealed record TeamSpec(string Id, string Placement, string Phase);
public sealed record UnitSpec(string Id, string Team, string Layer, int X, int Y, int Z);
public sealed record DeliverySpec(string UnitId, long Tick);
public sealed record ChangeSpec(long Tick, int X, ImmutableArray<DeliverySpec> Deliveries);
public sealed record MarkerSpec(int X, int Z, ChangeSpec Change);

/// <summary>Wire format for schemaVersion 1. Edits produce new records, never mutating a pack.</summary>
public sealed record ScenarioDraft(int SchemaVersion, string Ruleset, string ScenarioId, string MapSource,
    int MatchSeed, int TickHz, int TimeLimitSeconds, int ScoreLimit, ImmutableArray<int> PhaseTimesSeconds,
    string OnPhaseFailure, bool RecordReplay, Board Map, ImmutableArray<TeamSpec> Teams,
    ImmutableArray<UnitSpec> Units, MarkerSpec Marker)
{
    public ScenarioDraft Place(string id, int x)
    {
        if (!Units.Any(u => u.Id == id)) throw new ValidationError("UNIT_UNKNOWN", "Unknown piece.", "$.units");
        var edited = this with { Units = Units.Select(u => u.Id == id ? u with { X = x } : u).ToImmutableArray() };
        ScenarioCompiler.Compile(edited);
        return edited;
    }
}

public static partial class ScenarioCompiler
{
    [GeneratedRegex(@"\A[A-Za-z][A-Za-z0-9_-]{0,47}\z", RegexOptions.CultureInvariant)]
    private static partial Regex ValidId();

    public static ScenarioSnapshot Compile(ScenarioDraft draft)
    {
        static void Need(bool valid, string path, string message)
        {
            if (!valid) throw new ValidationError("SCENARIO", message, "$." + path);
        }
        Need(draft.SchemaVersion == 1 && draft.Ruleset == MarkerBoard.RuleId, "ruleset", "Expected marker-v1, schema 1.");
        Need(ValidId().IsMatch(draft.ScenarioId), "scenarioId", "Invalid scenario identifier.");
        Need(draft.MapSource == "editor" && draft.MatchSeed >= 0, "mapSource", "Expected an editor map and non-negative seed.");
        Need(draft.TickHz == MarkerBoard.TickHz && draft.TimeLimitSeconds is >= 1 and <= 10 &&
             draft.ScoreLimit == 1, "timeLimitSeconds", "P0 requires 10 Hz, 1–10 seconds and one point.");
        Need(draft.PhaseTimesSeconds.IsEmpty && draft.OnPhaseFailure == "keep" && draft.RecordReplay,
            "phaseTimesSeconds", "P0 requires recording with no phases.");
        Need(draft.Map == new Board(100, 40, 40, 10), "map", "Invalid marker-v1 board.");
        Need(draft.Teams.Length == 2 && draft.Teams.All(t => t is { Id: "A" or "B", Placement: "manual", Phase: "keep" })
            && draft.Teams[0].Id != draft.Teams[1].Id, "teams", "Expected distinct manual teams A and B.");
        var marker = draft.Marker;
        var change = marker.Change;
        Need(marker.X >= 0 && marker.X <= draft.Map.MaxX && marker.Z >= 0 && marker.Z <= draft.Map.MaxZ &&
             change.X >= 0 && change.X <= draft.Map.MaxX, "marker", "Marker outside board.");
        long limit = (long)draft.TimeLimitSeconds * draft.TickHz;
        Need(change.Tick >= 1 && change.Tick <= limit, "marker.change.tick", "Change outside match.");
        Need(draft.Units.Length == 2 && draft.Units.All(u => u is { Team: "A" or "B", Layer: "ground" or "air" })
             && draft.Units[0].Team != draft.Units[1].Team && draft.Units[0].Layer != draft.Units[1].Layer,
            "units", "Expected one ground and one air piece, one per team.");
        HashSet<string> ids = new(StringComparer.Ordinal);
        var pieces = ImmutableArray.CreateBuilder<Piece>();
        for (int i = 0; i < draft.Units.Length; i++)
        {
            var u = draft.Units[i];
            var layer = u.Layer == "ground" ? Layer.Ground : Layer.Air;
            string path = $"units[{i}]";
            Need(ValidId().IsMatch(u.Id) && ids.Add(u.Id), path + ".id", "Invalid or duplicate piece ID.");
            Need(draft.Map.Contains(layer, u.X, u.Y, u.Z), path, "Piece outside permitted region.");
            Need(u.Z == marker.Z && u.X != marker.X, path, "Place on the same lane, away from the marker.");
            pieces.Add(new(u.Id, u.Team, layer, u.X, u.Y, u.Z));
        }
        Need(change.Deliveries.Length == pieces.Count &&
             change.Deliveries.All(d => d != null && ids.Remove(d.UnitId) && d.Tick >= change.Tick && d.Tick <= limit),
            "marker.change.deliveries", "Provide one on-time notification for each piece.");
        var schedule = change.Deliveries.Select(d => new Delivery(d.Tick, d.UnitId, change.Tick, change.X))
            .OrderBy(n => n.Due).ThenBy(n => n.Recipient, StringComparer.Ordinal).ThenBy(n => n.Created).ToImmutableArray();
        return new(draft.ScenarioId, draft.Map, marker.Z, marker.X, change.Tick, change.X, schedule,
            pieces.OrderBy(p => p.Id, StringComparer.Ordinal).ToImmutableArray(), limit, draft.MatchSeed);
    }
}
