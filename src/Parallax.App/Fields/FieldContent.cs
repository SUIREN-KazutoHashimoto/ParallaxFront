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
    public ImmutableDictionary<string, ImmutableDictionary<string, string>> Locales { get; init; }
        = ImmutableDictionary.Create<string, ImmutableDictionary<string, string>>(StringComparer.OrdinalIgnoreCase);

    // The UI displays these strings in plain text labels. Never interpret markup or format directives.
    public string NameOf(UnitType type, string language = "ja")
    {
        while (true)
        {
            if (Locales.TryGetValue(language, out var entries) && entries.TryGetValue(type.NameKey, out var name))
                return name;
            int dash = language.LastIndexOf('-');
            if (dash < 0) break;
            language = language[..dash];
        }
        if (!language.Equals("ja", StringComparison.OrdinalIgnoreCase)) return type.Id;
        return type.NameKey switch
        {
            "pf.exercise:infantry" => "歩兵",
            "pf.exercise:tank" => "戦車",
            "pf.exercise:carrier" => "装甲車",
            "pf.exercise:jet" => "戦闘機",
            "pf.exercise:ship" => "軍艦",
            "pf.survey:rover" => "調査車",
            "pf.survey:skimmer" => "調査艇",
            "pf.survey:diver" => "水中探査艇",
            "pf.survey:tilt" => "垂直離着陸機",
            _ => type.Id
        };
    }

    public FieldContent Edit(FieldScenario candidate) => this with { Draft = FieldValidator.Validate(candidate) };
}
