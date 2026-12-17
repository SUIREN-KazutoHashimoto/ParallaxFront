using System.Globalization;
using Parallax.App;
using Parallax.App.Fields;
using Parallax.Core.Fields;
using static Parallax.Adapters.BoundedFiles;

namespace Parallax.Adapters.Fields;

/// <summary>Publish a complete edited grid under a new identity, without writing to its dependencies.</summary>
public static class FieldExporter
{
    private const string Version = "1.0.0";

    public static FieldContent Publish(FieldLibrary library, FieldContent source, FieldScenario draft,
        string packId, string displayName, IReadOnlyDictionary<string, string>? names = null)
    {
        PackResolver.CheckPublicationId(packId);
        if (string.IsNullOrWhiteSpace(displayName) || displayName.Length > 80 || displayName.Any(char.IsControl))
            throw new ValidationError("BAD_SHAPE", "Invalid display name.", "$.name");
        if (source.Lock.Packs.Any(p => p.Id == packId))
            throw new ValidationError("DUP_ID", "Choose a new pack ID.", "$.id");
        if (source.Lock.Packs.Length >= MaxPacks)
            throw new ValidationError("SIZE", "No remaining pack slot for the new publication.");
        FieldValidator.Validate(draft);
        string target = Inside(library.Mods, packId);
        string profilePath = Inside(library.Profiles, packId + ".json");
        OutputFiles.RequireUnused(target);
        OutputFiles.RequireUnused(profilePath);

        var (scenario, locale) = Translate(source, draft, packId, names);
        var palette = new Palette(
            draft.Teams.FirstOrDefault(t => t.Id == "A")?.Color ?? draft.Teams[0].Color,
            draft.Teams.FirstOrDefault(t => t.Id == "B")?.Color ?? draft.Teams[1].Color,
            source.Palette.Marker);
        var pinned = source.Lock.Packs.Select(p => new PackRef(p.Id, p.Version)).ToArray();
        // A manifest permits 32 direct references. Keep any further active packs pinned in the profile.
        var manifest = new Manifest(1, packId, Version, displayName, [.. pinned.Take(32)],
            [new("scenario", scenario.ScenarioId, "scenarios/grid.json"),
             new("palette", "colors", "palettes/teams.json"), new("locale", "labels", "locales/ja.json")]);
        var profile = new Profile(1, [new(packId, Version), .. pinned.Skip(32)],
            packId + ":" + scenario.ScenarioId, packId + ":colors");

        EnsureDirectory(library.UserRoot);
        EnsureDirectory(library.Mods);
        EnsureDirectory(library.Profiles);
        string stage = Path.Combine(library.UserRoot, ".publication-" + Guid.NewGuid().ToString("N"));
        string pack = Inside(stage, packId);
        string selection = Inside(stage, "selection");
        bool movedPack = false, movedProfile = false;
        Directory.CreateDirectory(stage);
        try
        {
            NoLinks(stage);
            OutputFiles.WriteNew(Inside(pack, "manifest.json"), JsonData.Write(manifest));
            OutputFiles.WriteNew(Inside(pack, manifest.Content[0].File), JsonData.Write(scenario));
            OutputFiles.WriteNew(Inside(pack, manifest.Content[1].File), JsonData.Write(palette));
            OutputFiles.WriteNew(Inside(pack, manifest.Content[2].File), JsonData.Write(locale));
            OutputFiles.WriteNew(selection, JsonData.Write(profile));
            var preview = new PackResolver(library.Mods, Path.Combine(library.DataRoot, "mods"), packId, stage)
                .ResolveField(PackResolver.LoadProfile(selection));
            Verify(preview, source, scenario, packId, palette, locale);

            // The profile is published last. Both moves fail if the destination appeared since preflight.
            NoLinks(library.Mods);
            NoLinks(library.Profiles);
            Directory.Move(pack, target);
            movedPack = true;
            File.Move(selection, profilePath);
            movedProfile = true;
            var published = library.Installed.ResolveField(PackResolver.LoadProfile(profilePath));
            Verify(published, source, scenario, packId, palette, locale);
            if (!published.Lock.Packs.SequenceEqual(preview.Lock.Packs))
                throw new ValidationError("CHANGED", "Content changed during publication.");
            return published;
        }
        catch
        {
            if (movedProfile) File.Move(profilePath, selection);
            if (movedPack) Directory.Move(target, pack);
            throw;
        }
        finally
        {
            Directory.Delete(stage, recursive: true);
        }
    }

    private static void EnsureDirectory(string path)
    {
        string? existing = Path.GetFullPath(path);
        while (existing != null && !Path.Exists(existing))
            existing = Path.GetDirectoryName(existing);
        if (existing != null) NoLinks(existing);
        Directory.CreateDirectory(path);
        NoLinks(path);
    }

    private static (FieldScenario Scenario, FieldLocale Locale) Translate(FieldContent source, FieldScenario draft,
        string id, IReadOnlyDictionary<string, string>? names)
    {
        if (names != null && names.Keys.Any(key => draft.UnitCatalog.All(t => t.Id != key)))
            throw new ValidationError("REFERENCE", "Unknown unit label.");
        Dictionary<string, string> table = new(StringComparer.Ordinal);
        int serial = 0;
        var types = draft.UnitCatalog.ToBuilder();
        for (int i = 0; i < types.Count; i++)
        {
            var type = types[i];
            string name = names != null && names.TryGetValue(type.Id, out var label) ? label : source.NameOf(type);
            FieldDefinitions.CheckText(name);
            string key = id + ":" + type.Id.ToLowerInvariant();
            // Scenario type IDs are case-sensitive. Locale keys are lower-case and must remain distinct.
            while (!table.TryAdd(key, name))
                key = id + ":unit-" + (++serial).ToString(CultureInfo.InvariantCulture);
            types[i] = type with { NameKey = key };
        }
        var scenario = draft with
        {
            ScenarioId = "grid-" + Guid.NewGuid().ToString("N"),
            UnitCatalog = types.ToImmutable()
        };
        return (scenario, new("ja", table));
    }

    private static void Verify(FieldContent saved, FieldContent source, FieldScenario scenario, string packId,
        Palette palette, FieldLocale locale)
    {
        if (!saved.Lock.Packs.Where(p => p.Id != packId).SequenceEqual(source.Lock.Packs) ||
            source.Files.Any(p => !saved.Files.TryGetValue(p.Key, out var bytes) || !p.Value.AsSpan().SequenceEqual(bytes.AsSpan())))
            throw new ValidationError("CHANGED", "A source pack changed. Reload it before publishing.");
        // Compare every simulation input without running a long match on the UI thread.
        if (saved.Palette != palette || !JsonData.Write(saved.Draft).AsSpan().SequenceEqual(JsonData.Write(scenario)) ||
            scenario.UnitCatalog.Any(t => saved.NameOf(t) != locale.Strings[t.NameKey]))
            throw new ValidationError("CHANGED", "The published scenario could not be reproduced.");
    }
}
