using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Parallax.Core.Fields;

// Version 2 stores the edited grid, not a recipe which would erase local changes on reload.
// Cell index is z * width + x. Y is the vertical coordinate, positive upward.
// Force the three required constructor arguments even when zero is a legal coordinate.
[method: JsonConstructor]
public readonly record struct Cell(int X, int Y, int Z);
public sealed record MapPreset(string Preset, int Width, int Depth, int LandPercent, int Relief, int Seed,
    string GeneratorVersion);
public sealed record FieldMap(int Width, int Depth, int SeaLevel, ImmutableArray<int> Heights,
    ImmutableArray<bool> Land);
public sealed record Regions(ImmutableArray<bool> Ground, ImmutableArray<bool> Air, int AirCeiling,
    bool Surface, bool Underwater);
public sealed record UnitType(string Id, string NameKey, string Layer, string ShapeId, string ColorKey,
    string RuleId, int StepTicks);
public sealed record FieldTeam(string Id, string Name, string Color, string Placement, string Phase,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Budget = null);
public sealed record FieldUnit(string Id, string Team, string Type, Cell Position, bool Fixed, int DelayTicks,
    int ReadyTick = 0, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] GearNode? Equipment = null);
public sealed record FieldSlot(string Id, string Team, string Layer, Cell Position);
public sealed record FieldTask(string Id, string Kind, string Layer, int X, int Z, int OpensAt);
public sealed record ScoreRule(int CollectPoints, int BonusPoints, int Limit, string Simultaneous);
public sealed record Lighting(int Hour, string Weather);
public sealed record FieldScenario(int SchemaVersion, string ScenarioId, string Ruleset, string GeneratorVersion,
    MapPreset Generation, int MatchSeed, int TimeLimitSeconds, FieldMap Map, Regions Regions,
    ImmutableArray<FieldTeam> Teams, ImmutableArray<UnitType> UnitCatalog, ImmutableArray<FieldUnit> Roster,
    ImmutableArray<FieldSlot> Slots, ImmutableArray<FieldTask> Tasks, ScoreRule ScoreRule, Lighting Environment,
    ImmutableArray<int> PhaseTimesSeconds)
{
    public const string Rule = "survey-v1";
    public const string Generator = "islands-v1";
    public const int TickHz = 10;
}
