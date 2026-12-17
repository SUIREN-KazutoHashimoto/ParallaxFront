using Parallax.App;
using Parallax.App.Fields;
using Parallax.Core.Fields;

namespace Parallax.Adapters.Fields;

/// <summary>Entry points shared by CLI and UI. Saved maps enter through Read, never through Generate.</summary>
public sealed class FieldLibrary(string contentRoot, string? userRoot = null)
{
    public string UserRoot { get; } = userRoot ?? Product.UserDirectory;
    public string DataRoot { get; } = contentRoot;
    public string Drafts => Path.Combine(UserRoot, "drafts");
    public string Matches => Path.Combine(UserRoot, "fields");
    public string Mods => Path.Combine(UserRoot, "mods");
    public string Profiles => Path.Combine(UserRoot, "profiles");
    public PackResolver Installed => new(Mods, Path.Combine(DataRoot, "mods"));

    public FieldContent BuiltIn(string preset)
    {
        if (preset is not ("ground" or "sea" or "integrated" or "exercise" or "arena"))
            throw new ValidationError("PRESET", "Unknown preset.");
        return Installed.ResolveField(PackResolver.LoadProfile(Path.Combine(DataRoot, "profiles", preset + ".json")));
    }

    public FieldContent LoadSnapshot(FieldScenario draft)
    {
        FieldValidator.Validate(draft);
        // A fixed terrain can have a different content owner than its generation recipe.
        // Preserve the entire dependency lock when a built-in exercise makes a JSON round trip.
        string owner = draft.ScenarioId is "exercise" or "arena" && draft.UnitCatalog.Any(t =>
            t.NameKey.StartsWith("pf.exercise:", StringComparison.Ordinal)) ? draft.ScenarioId : draft.Generation.Preset;
        var profile = PackResolver.LoadProfile(Path.Combine(DataRoot, "profiles", owner + ".json"));
        return Installed.ResolveField(profile, draft);
    }

    public FieldContent Generate(MapPreset preset, int count = 4, int matchSeed = 42)
    {
        var standard = BuiltIn(preset.Preset);
        var scenario = FieldGenerator.Generate(preset, count, matchSeed);
        return standard.Edit(scenario with { UnitCatalog = standard.Draft.UnitCatalog, ScoreRule = standard.Draft.ScoreRule });
    }

    public static FieldScenario Read(string path, bool draft = false)
    {
        var scenario = JsonData.Read<FieldScenario>(BoundedFiles.Read(path, BoundedFiles.DataLimit));
        if (draft) FieldValidator.ValidateShape(scenario);
        else FieldValidator.Validate(scenario);
        return scenario;
    }

    public static void WriteNew(string path, FieldScenario scenario)
    {
        FieldValidator.ValidateShape(scenario);
        var data = JsonData.Write(scenario);
        if (data.Length > BoundedFiles.DataLimit) throw new ValidationError("SIZE", "Scenario is too large.");
        OutputFiles.RequireUnused(path);
        OutputFiles.WriteNew(path, data);
    }

    public string Match(Guid id) => Path.Combine(Matches, id.ToString("N"));
}
