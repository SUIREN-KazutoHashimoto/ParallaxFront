using System.Collections.Immutable;
using System.Text.Json;
using Parallax.App;
using Parallax.App.Fields;
using Parallax.Core.Fields;

namespace Parallax.Adapters;

/// <summary>Reserved API 1 kinds are interpreted only in a survey catalog.</summary>
internal sealed class FieldDefinitions
{
    private readonly Dictionary<string, MapPreset> maps = new(StringComparer.Ordinal);
    private readonly Dictionary<string, UnitType> types = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ScoreRule> scores = new(StringComparer.Ordinal);
    private readonly Dictionary<string, FieldScenario> scenarios = new(StringComparer.Ordinal);
    private readonly List<(Manifest Pack, Entry Entry, string Key, FieldRecipe Recipe)> recipes = [];

    public static bool Supports(string kind) => kind is "unit" or "mapPreset" or "scoreRule";

    private static void Ref(Manifest pack, string key)
    {
        if (!FieldValidator.IsKey(key)) throw new ValidationError("REFERENCE", "Expected a qualified definition ID.");
        string owner = key[..key.IndexOf(':')];
        if (owner != pack.Id && !pack.Requires.Any(r => r.Id == owner))
            throw new ValidationError("REFERENCE", "Reference to an undeclared dependency.");
    }

    // A marker-v1 scenario is validated by the original reader, even when in a dependency.
    public bool Add(Manifest pack, Entry entry, string key, byte[] bytes)
    {
        switch (entry.Kind)
        {
            case "mapPreset":
                var preset = JsonData.Read<MapPreset>(bytes);
                FieldValidator.ValidatePreset(preset);
                maps.Add(key, preset);
                break;
            case "unit":
                var type = JsonData.Read<UnitType>(bytes);
                FieldValidator.ValidateType(type);
                Ref(pack, type.NameKey);
                if (type.Id != entry.Id) throw new ValidationError("ID", "Unit definition ID mismatch.");
                types.Add(key, type);
                break;
            case "scoreRule":
                var score = JsonData.Read<ScoreRule>(bytes);
                FieldValidator.ValidateScore(score);
                scores.Add(key, score);
                break;
            case "scenario":
                var metadata = JsonData.Read<JsonElement>(bytes);
                if (metadata.ValueKind != JsonValueKind.Object) throw new ValidationError("BAD_SHAPE", "Expected a scenario object.");
                if (metadata.TryGetProperty("schemaVersion", out var v) && v.ValueKind == JsonValueKind.Number &&
                    v.TryGetInt32(out int version) && version == 1) return false;
                if (metadata.TryGetProperty("mapPreset", out _))
                {
                    var recipe = JsonData.Read<FieldRecipe>(bytes);
                    if (recipe.SchemaVersion != 2 || recipe.Ruleset != FieldScenario.Rule || recipe.ScenarioId != entry.Id ||
                        recipe.CountPerTeam is < 1 or > 256 || recipe.MatchSeed < 0 || recipe.TimeLimitSeconds is < 1 or > 3600 ||
                        recipe.UnitCatalog.Length is < 1 or > 128)
                        throw new ValidationError("FIELD", "Invalid survey recipe.");
                    Ref(pack, recipe.MapPreset);
                    Ref(pack, recipe.ScoreRule);
                    foreach (var id in recipe.UnitCatalog) Ref(pack, id);
                    recipes.Add((pack, entry, key, recipe));
                }
                else
                {
                    var field = FieldValidator.Validate(JsonData.Read<FieldScenario>(bytes));
                    if (field.ScenarioId != entry.Id) throw new ValidationError("ID", "Scenario definition ID mismatch.");
                    foreach (var t in field.UnitCatalog) Ref(pack, t.NameKey);
                    scenarios.Add(key, field);
                }
                break;
            default:
                throw new ValidationError("UNSUPPORTED_KIND", "Unsupported survey definition.");
        }
        return true;
    }

    public FieldScenario Resolve(string key, Palette palette, FieldScenario? snapshot)
    {
        foreach (var (pack, entry, name, recipe) in recipes)
        {
            try
            {
                if (!maps.TryGetValue(recipe.MapPreset, out var map) || !scores.TryGetValue(recipe.ScoreRule, out var score)
                    || recipe.UnitCatalog.Any(id => !types.ContainsKey(id)))
                    throw new ValidationError("REFERENCE", "Unresolved map, unit or scoring definition.");
                var catalog = recipe.UnitCatalog.Select(id => types[id]).ToImmutableArray();
                if (catalog.Select(t => t.Id).Distinct(StringComparer.Ordinal).Count() != catalog.Length)
                    throw new ValidationError("DUP_ID", "Catalog contains ambiguous unit identifiers.");
                if (name != key || snapshot != null) continue;
                var generated = FieldGenerator.Generate(map, recipe.CountPerTeam, recipe.MatchSeed);
                var roster = generated.Roster.Select(unit =>
                {
                    var kind = generated.UnitCatalog.Single(t => t.Id == unit.Type);
                    var chosen = catalog.Where(t => t.Layer == kind.Layer).ToArray();
                    if (chosen.Length == 0) throw new ValidationError("REFERENCE", "No unit type for the selected layer.");
                    return unit with { Type = chosen[0].Id };
                }).ToImmutableArray();
                scenarios.Add(name, FieldValidator.Validate(generated with
                {
                    ScenarioId = recipe.ScenarioId, UnitCatalog = catalog, Roster = roster,
                    ScoreRule = score, TimeLimitSeconds = recipe.TimeLimitSeconds,
                    Tasks = [.. generated.Tasks.Where(t => t.OpensAt <= recipe.TimeLimitSeconds * FieldScenario.TickHz)],
                    Teams = generated.Teams.Select(t => t with { Color = t.Id == "A" ? palette.TeamA : palette.TeamB }).ToImmutableArray()
                }));
            }
            catch (ValidationError e) { throw e.At(pack.Id, entry.File); }
        }
        if (snapshot != null && (scenarios.ContainsKey(key) || recipes.Any(r => r.Key == key)))
            return FieldValidator.Validate(snapshot);
        if (!scenarios.TryGetValue(key, out var s))
            throw new ValidationError("REFERENCE", "Select an enabled survey-v1 scenario.");
        return s;
    }
}
