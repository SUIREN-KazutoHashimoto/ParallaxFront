using System.Collections.Immutable;
using Parallax.Core.Fields;

namespace Parallax.App.Fields;

// Unlike a saved grid, a recipe is explicitly regenerated on use.
public sealed record FieldRecipe(int SchemaVersion, string ScenarioId, string Ruleset,
    string MapPreset, ImmutableArray<string> UnitCatalog, string ScoreRule, int CountPerTeam,
    int MatchSeed, int TimeLimitSeconds);

public sealed record FieldContent(ContentLock Lock, ImmutableDictionary<string, ImmutableArray<byte>> Files,
    FieldScenario Draft, Palette Palette)
{
    public FieldContent Edit(FieldScenario candidate) => this with { Draft = FieldValidator.Validate(candidate) };
}
