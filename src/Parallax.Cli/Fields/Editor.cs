using Parallax.Adapters;
using Parallax.Adapters.Fields;
using Parallax.App;
using Parallax.App.Fields;

namespace Parallax.Cli;

internal static partial class Program
{
    private static FieldLibrary FieldFiles(Dictionary<string, string> opts) =>
        new(Path.Combine(AppContext.BaseDirectory, "content"), opts.GetValueOrDefault("--user"));

    private static string Required(Dictionary<string, string> opts, string key) =>
        opts.TryGetValue(key, out var value) ? value : throw new ValidationError("USAGE", $"Specify {key}.");

    private static object EmptyField(Dictionary<string, string> opts)
    {
        string file = Required(opts, "--out");
        if (!opts.ContainsKey("--width") || !opts.ContainsKey("--depth"))
            throw new ValidationError("USAGE", "Specify --width and --depth.");
        var grid = FieldGenerator.Empty(Number(opts, "--width", 0), Number(opts, "--depth", 0));
        FieldLibrary.WriteNew(file, grid);
        return new { saved = true, path = file, grid.Map.Width, grid.Map.Depth, canPlay = false };
    }

    private static object SaveFieldDraft(Dictionary<string, string> opts)
    {
        string file = Required(opts, "--scenario");
        string name = Required(opts, "--name");
        Required(opts, "--user");
        var library = FieldFiles(opts);
        // A plain grid carries no lock file. Bind the matching standard profile without regenerating terrain.
        var origin = ReadInput(() =>
        {
            var grid = FieldLibrary.Read(file, draft: true);
            var profile = Path.Combine(library.DataRoot, "profiles", grid.Generation.Preset + ".json");
            return library.Installed.ResolveField(PackResolver.LoadProfile(profile), grid, unfinished: true);
        });
        var issues = FieldValidator.Inspect(origin.Draft);
        string path = new DraftStore(library).SaveAs(name, origin, origin.Draft);
        return new { saved = true, path, canPlay = issues.IsEmpty, issues };
    }

    private static object ExportField(Dictionary<string, string> opts)
    {
        string packId = Required(opts, "--id");
        string name = Required(opts, "--name");
        Required(opts, "--user");
        if (!opts.ContainsKey("--scenario") && !opts.ContainsKey("--draft") && !opts.ContainsKey("--profile"))
            throw new ValidationError("USAGE", "Specify --draft, --scenario or --profile.");
        var library = FieldFiles(opts);
        var source = ReadField(opts);
        var published = FieldExporter.Publish(library, source, source.Draft, packId, name);
        return new
        {
            published = true, packId, folder = Path.Combine(library.Mods, packId),
            profile = Path.Combine(library.Profiles, packId + ".json"), scenario = FieldInfo(published.Draft)
        };
    }
}
