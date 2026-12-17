using System.Collections.Immutable;
using System.Text;
using System.Text.RegularExpressions;
using Parallax.App;
using Parallax.App.Fields;
using Parallax.Core.Fields;
using static Parallax.Adapters.BoundedFiles;

namespace Parallax.Adapters;

public sealed record PackInfo(string Folder, string? Name, string? Version, string? Error);

/// <summary>
/// An explicit root is a complete workspace (CLI and frozen recordings).
/// Installed content resolves built-in packs in the application's read-only directory.
/// </summary>
public sealed partial class PackResolver : IContentSource
{
    private const string PackPattern = @"[a-z][a-z0-9]*(\.[a-z][a-z0-9]*)+";
    private const string LocalPattern = @"[a-z][a-z0-9_-]*";
    private const string Semver = @"(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)";
    private const string FilePattern = LocalPattern + "/" + LocalPattern + @"\.json";
    private const string RefPattern = PackPattern + ":" + LocalPattern;
    private const string Base = "pf.base";

    private readonly string root;
    private readonly string baseRoot;
    private readonly (string Id, string Root)? staged;

    public PackResolver(string root, string? standardRoot = null)
    {
        this.root = Path.GetFullPath(root);
        baseRoot = standardRoot == null ? this.root : Path.GetFullPath(standardRoot);
    }

    public static Profile LoadProfile(string path) => JsonData.Read<Profile>(Read(path, ManifestLimit));

    // Validate a new publication against installed dependencies, without installing it first.
    internal PackResolver(string root, string standardRoot, string stagedId, string stagedRoot)
        : this(root, standardRoot) => staged = (stagedId, stagedRoot);

    internal static void CheckPublicationId(string id)
    {
        Require(Matches(id, 64, PackPattern), "ID", "Invalid pack ID.", "$.id");
        Require(id is not (Base or Survey or Exercise or Arena), "RESERVED", "A built-in ID is reserved.", "$.id");
    }

    private static bool Matches(string text, int max, string regex) =>
        text.Length <= max && Regex.IsMatch(text, @"\A" + regex + @"\z", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    private static void Require(bool pass, string code, string detail, string? path = null)
    {
        if (!pass) throw new ValidationError(code, detail, path);
    }

    private static void CheckRefs(ImmutableArray<PackRef> references, int min, int max)
    {
        Require(references.Length >= min && references.Length <= max, "SIZE", "Invalid number of pack references.");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in references)
        {
            if (item == null || !Matches(item.Id, 64, PackPattern))
                throw new ValidationError("BAD_SHAPE", "Invalid pack reference.");
            Require(Matches(item.Version, 32, Semver), "VERSION", "Expected an exact three-part version.");
            Require(seen.Add(item.Id), "DUP_ID", "Duplicate pack reference.");
        }
    }

    private static Manifest ValidateManifest(byte[] bytes, string id, bool fields)
    {
        var pack = JsonData.Read<Manifest>(bytes);
        Require(pack.ModApi == 1, "API", "Only data MOD API 1 is supported.", "$.modApi");
        Require(Matches(pack.Id, 64, PackPattern) && pack.Id == id, "ID", "Pack ID must match its folder.", "$.id");
        Require(Matches(pack.Version, 32, Semver), "VERSION", "Invalid version.", "$.version");
        Require(pack.Name.Length is >= 1 and <= 80 && !pack.Name.Any(char.IsControl), "BAD_SHAPE", "Invalid name.", "$.name");
        CheckRefs(pack.Requires, 0, 32);
        Require(pack.Content.Length is > 0 and <= MaxEntries, "SIZE", "Invalid content count.", "$.content");
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var paths = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < pack.Content.Length; i++)
        {
            var entry = pack.Content[i];
            string at = $"$.content[{i}]";
            if (entry == null) throw new ValidationError("BAD_SHAPE", "Missing content entry.", at);
            Require(Matches(entry.File, 120, FilePattern), "PATH", "Invalid data path.", at + ".file");
            Require(paths.Add(entry.File), "DUP_PATH", "Duplicate file path.", at + ".file");
            Require(Matches(entry.Id, 48, LocalPattern), "ID", "Invalid local ID.", at + ".id");
            Require(ids.Add(entry.Id), "DUP_ID", "Duplicate local ID.", at + ".id");
            Require(entry.Kind is "scenario" or "palette" || fields && FieldDefinitions.Supports(entry.Kind), "UNSUPPORTED_KIND", "Unsupported data type.", at + ".kind");
        }
        return pack;
    }

    public IEnumerable<PackInfo> Inspect(bool fields = false)
    {
        IEnumerable<string> Candidates()
        {
            if (baseRoot != root)
            {
                yield return Inside(baseRoot, Base);
                if (fields && Directory.Exists(Inside(baseRoot, Survey))) yield return Inside(baseRoot, Survey);
                if (fields && Directory.Exists(Inside(baseRoot, Exercise))) yield return Inside(baseRoot, Exercise);
                if (fields && Directory.Exists(Inside(baseRoot, Arena))) yield return Inside(baseRoot, Arena);
            }
            if (!Directory.Exists(root)) yield break;
            NoLinks(root);
            foreach (var path in Directory.EnumerateDirectories(root).Order(StringComparer.Ordinal))
                yield return path;
        }
        foreach (string dir in Candidates())
        {
            string id = Path.GetFileName(dir);
            PackInfo result;
            try
            {
                Require(dir == DirectoryFor(id, fields), "RESERVED", "A built-in ID is reserved.");
                var manifest = ValidateManifest(ReadInside(dir, "manifest.json", ManifestLimit), id, fields);
                result = new(id, manifest.Name, manifest.Version, null);
            }
            catch (ValidationError e) { result = new(id, null, null, e.Code); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { result = new(id, null, null, "MISSING"); }
            yield return result;
        }
    }

    private const string Survey = "pf.survey", Exercise = "pf.exercise", Arena = "pf.arena";
    private string DirectoryFor(string id, bool fields) =>
        Inside(id == Base || fields && id is (Survey or Exercise or Arena) ? baseRoot :
            fields && staged is { } candidate && candidate.Id == id ? candidate.Root : root, id);
    private sealed record Selection(ContentLock Lock, ImmutableDictionary<string, ImmutableArray<byte>> Files,
        ScenarioDraft? Draft, Palette Palette, FieldScenario? Field, FieldDefinitions? Definitions);


    public MatchContent Resolve(Profile profile)
    {
        var config = Load(profile, false);
        return new(config.Lock, config.Files, config.Draft!, config.Palette);
    }

    public FieldContent ResolveField(Profile profile, FieldScenario? snapshot = null, bool unfinished = false)
    {
        var config = Load(profile, true, snapshot, unfinished);
        return new(config.Lock, config.Files, config.Field!, config.Palette) { Locales = config.Definitions!.Locales };
    }

    private Selection Load(Profile profile, bool fields, FieldScenario? snapshot = null, bool unfinished = false)
    {
        Require(profile.ProfileVersion == 1, "VERSION", "Expected profile version 1.");
        CheckRefs(profile.Enabled, 1, MaxPacks);
        Require(Matches(profile.Scenario, 113, RefPattern) && Matches(profile.Palette, 113, RefPattern),
            "REFERENCE", "Invalid profile reference.");
        Dictionary<string, (Manifest Manifest, byte[] Bytes)> selected = new(StringComparer.Ordinal);
        var pending = new Queue<(PackRef Ref, string Route)>(profile.Enabled.Select(p => (p, p.Id)));
        while (pending.TryDequeue(out var next))
        {
            string id = next.Ref.Id;
            try
            {
                if (selected.TryGetValue(id, out var existing))
                {
                    Require(existing.Manifest.Version == next.Ref.Version, "VERSION", $"Version conflict along {next.Route}.");
                    continue;
                }
                Require(selected.Count < MaxPacks, "SIZE", "Too many active packs.");
                string dir = DirectoryFor(id, fields);
                // Do not silently resolve folder aliases on case-insensitive file systems.
                NoLinks(dir);
                Require(Directory.EnumerateDirectories(Path.GetDirectoryName(dir)!, id)
                    .Any(p => Path.GetFileName(p) == id), "ID", "Folder spelling must match the pack ID.");
                var bytes = ReadInside(dir, "manifest.json", ManifestLimit);
                var pack = ValidateManifest(bytes, id, fields);
                Require(pack.Version == next.Ref.Version, "VERSION",
                    $"{next.Route}: expected {next.Ref.Version}, found {pack.Version}.");
                selected.Add(id, (pack, bytes));
                foreach (var dep in pack.Requires) pending.Enqueue((dep, next.Route + " → " + dep.Id));
            }
            catch (ValidationError e) { throw e.At(id, "manifest.json"); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            { throw new ValidationError("MISSING", $"Cannot read dependency {next.Route}.", packId: id, file: "manifest.json"); }
        }
        Require(selected.ContainsKey(Base), "MISSING", "The profile must include pf.base.");
        var order = new List<string>();
        var remaining = new SortedSet<string>(selected.Keys, StringComparer.Ordinal);
        while (remaining.Count > 0)
        {
            string? ready = remaining.FirstOrDefault(k => selected[k].Manifest.Requires.All(r => !remaining.Contains(r.Id)));
            if (ready == null)
            {
                var cycle = new List<string>();
                string current = remaining.Min!;
                while (!cycle.Contains(current))
                {
                    cycle.Add(current);
                    current = selected[current].Manifest.Requires.First(r => remaining.Contains(r.Id)).Id;
                }
                cycle.Add(current);
                throw new ValidationError("CYCLE", string.Join(" → ", cycle), packId: current, file: "manifest.json");
            }
            order.Add(ready);
            remaining.Remove(ready);
        }

        var files = ImmutableDictionary.CreateBuilder<string, ImmutableArray<byte>>(StringComparer.Ordinal);
        var locks = ImmutableArray.CreateBuilder<LockedPack>();
        ScenarioDraft? scenario = null;
        var definitions = fields ? new FieldDefinitions() : null;
        Palette? palette = null;
        long total = 0;
        foreach (string id in order)
        {
            var (pack, manifest) = selected[id];
            var hashes = new SortedDictionary<string, string>(StringComparer.Ordinal);
            long packSize = 0;
            void Capture(string path, byte[] bytes)
            {
                total += bytes.Length;
                packSize += bytes.Length;
                Require(packSize <= PackLimit && total <= CollectionLimit, "SIZE", "Active content exceeds its limit.");
                files.Add(id + "/" + path, ImmutableArray.Create(bytes));
                // Only line endings are canonicalized. Keep whitespace, property order and final LF.
                var normalized = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(bytes).Replace("\r\n", "\n", StringComparison.Ordinal));
                hashes.Add(path, JsonData.Digest(normalized));
            }
            Capture("manifest.json", manifest);
            foreach (var entry in pack.Content)
            {
                try
                {
                    var bytes = ReadInside(DirectoryFor(id, fields), entry.File, DataLimit);
                    string key = id + ":" + entry.Id;
                    bool survey = definitions != null && entry.Kind != "palette" && definitions.Add(pack, entry, key, bytes);
                    if (!survey && entry.Kind == "scenario")
                    {
                        var draft = JsonData.Scenario(bytes);
                        Require(draft.ScenarioId == entry.Id, "ID", "Scenario and definition IDs differ.");
                        if (profile.Scenario == key) scenario = draft;
                    }
                    else if (entry.Kind == "palette")
                    {
                        var colors = JsonData.Read<Palette>(bytes);
                        foreach (var color in new[] { colors.TeamA, colors.TeamB, colors.Marker })
                            Require(Matches(color, 7, "#[A-Fa-f0-9]{6}"), "COLOR", "Expected #RRGGBB.");
                        if (profile.Palette == key) palette = colors;
                    }
                    Capture(entry.File, bytes);
                }
                catch (ValidationError e) { throw e.At(id, entry.File); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                { throw new ValidationError("MISSING", "Cannot open declared content.", packId: id, file: entry.File); }
            }
            string lines = string.Concat(hashes.Select(h => $"{h.Key}\t{h.Value}\n"));
            locks.Add(new(id, pack.Version, JsonData.Digest(Encoding.ASCII.GetBytes(lines))));
        }
        if (!fields && scenario == null || palette == null)
            throw new ValidationError("REFERENCE", "Select an enabled scenario and palette of the required type.");
        var field = fields ? definitions!.Resolve(profile.Scenario, palette, snapshot, unfinished) : null;
        return new(new(1, locks.ToImmutable(), profile.Scenario, profile.Palette), files.ToImmutable(), scenario, palette, field, definitions);
    }
}
