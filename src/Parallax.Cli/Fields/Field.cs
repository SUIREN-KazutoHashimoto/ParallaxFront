using System.Globalization;
using Parallax.Adapters;
using Parallax.Adapters.Fields;
using Parallax.App;
using Parallax.App.Fields;
using Parallax.Core.Fields;

namespace Parallax.Cli;

internal static partial class Program
{
    private static readonly string[] FieldHelp =
    [
        "field generate [generation options] --out <new.json>",
        "field validate <scenario.json>",
        "field mods validate [--root <mods>] [--profile <profile>] [--lock <new file>]",
        "field run [generation options | --scenario <file> | --profile <profile> [--root <mods>]] [--trace <new file>] [--out <new folder>]",
        "field replay <recording> --verify [--trace <new file>]",
        "generation options: --preset ground|sea|integrated --width 12..128 --depth 12..128 --land 0..100 --relief 2..24 --seed N --match-seed N --count 1..256"
    ];
    private static readonly string[] GenerationOptions =
        ["--preset", "--width", "--depth", "--land", "--relief", "--seed", "--match-seed", "--count"];

    private static object Field(string[] args) => args switch
    {
        ["generate", .. var options] => GenerateField(Parse(options, [.. GenerationOptions, "--out"])),
        ["validate", var file] => FieldInfo(ReadInput(() => FieldLibrary.Read(file))),
        ["mods", "validate", .. var options] => FieldMods(Parse(options, "--root", "--profile", "--lock")),
        ["run", .. var options] => RunField(Parse(options, [.. GenerationOptions, "--scenario", "--root", "--profile", "--trace", "--out"])),
        ["replay", var folder, "--verify", .. var options] => ReplayField(folder, Parse(options, "--trace")),
        _ => throw new ValidationError("USAGE", "Run with --help to list field commands.")
    };

    private static int Number(Dictionary<string, string> opts, string key, int fallback)
    {
        if (!opts.TryGetValue(key, out var value)) return fallback;
        if (int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int n)) return n;
        throw new ValidationError("USAGE", $"Expected a non-negative integer for {key}.");
    }

    private static object FieldInfo(FieldScenario scenario) => new
    {
        valid = true, scenario.ScenarioId, scenario.Ruleset, scenario.Generation, scenario.MatchSeed,
        terrainHash = JsonData.Digest(JsonData.Write(scenario.Map)),
        scenarioHash = JsonData.Digest(JsonData.Write(scenario)),
        teams = scenario.Teams.Length, units = scenario.Roster.Length, tasks = scenario.Tasks.Length
    };

    private static FieldContent ReadField(Dictionary<string, string> opts) => ReadInput(() =>
    {
        var library = new FieldLibrary(Path.Combine(AppContext.BaseDirectory, "content"));
        bool input = opts.ContainsKey("--scenario");
        if (opts.ContainsKey("--root") || opts.ContainsKey("--profile"))
        {
            if (input || GenerationOptions.Any(opts.ContainsKey)) throw new ValidationError("USAGE", "Choose one scenario source.");
            var resolver = opts.TryGetValue("--root", out string? dir) ? new PackResolver(dir) : library.Installed;
            var profile = opts.GetValueOrDefault("--profile") ?? Path.Combine(library.DataRoot, "profiles/integrated.json");
            return resolver.ResolveField(PackResolver.LoadProfile(profile));
        }
        if (input)
        {
            if (GenerationOptions.Any(opts.ContainsKey)) throw new ValidationError("USAGE", "Saved maps cannot be regenerated on load.");
            var draft = FieldLibrary.Read(opts["--scenario"]);
            return library.LoadSnapshot(draft);
        }
        string name = opts.GetValueOrDefault("--preset") ?? "integrated";
        if (!GenerationOptions.Skip(1).Any(opts.ContainsKey)) return library.BuiltIn(name);
        var p = FieldGenerator.Default(name);
        return library.Generate(p with
        {
            Width = Number(opts, "--width", p.Width), Depth = Number(opts, "--depth", p.Depth),
            LandPercent = Number(opts, "--land", p.LandPercent), Relief = Number(opts, "--relief", p.Relief),
            Seed = Number(opts, "--seed", p.Seed)
        }, Number(opts, "--count", 4), Number(opts, "--match-seed", 42));
    });

    private static object GenerateField(Dictionary<string, string> opts)
    {
        if (!opts.TryGetValue("--out", out var dest)) throw new ValidationError("USAGE", "Specify --out.");
        var s = ReadField(opts).Draft;
        FieldLibrary.WriteNew(dest, s);
        return FieldInfo(s);
    }

    private static ContentLock FieldMods(Dictionary<string, string> opts)
    {
        var content = ReadField(opts);
        if (opts.TryGetValue("--lock", out var file)) OutputFiles.WriteNew(file, JsonData.Write(content.Lock));
        return content.Lock;
    }

    private static object RunField(Dictionary<string, string> opts)
    {
        var content = ReadField(opts);
        if (content.Draft.Teams.Any(t => t.Placement != "manual"))
            throw new ValidationError("PLACEMENT", "Local placement requires an explicit local configuration.");
        var session = new FieldSession(content);
        string output = opts.GetValueOrDefault("--out") ?? Path.Combine(Product.UserDirectory, "fields", session.Id.ToString("N"));
        OutputFiles.RequireUnused(output);
        using var trace = TraceFile(opts);
        var store = new FieldRecording(output, session);
        Capture(trace, session.State);
        if (trace != null) session.Committed += f => Capture(trace, f.State);
        session.Finish();
        store.Commit();
        return new { build = Product.Build, matchId = session.Id, session.Scenario.ScenarioId, session.Result, session.State.Teams, recording = output };
    }

    private static FileStream? TraceFile(Dictionary<string, string> opts)
    {
        if (!opts.TryGetValue("--trace", out var path)) return null;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        return new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
    }

    private static void Capture(FileStream? stream, SurveyState state)
    {
        if (stream == null) return;
        stream.Write(JsonData.Write(new { state.Tick, state, sha256 = JsonData.Digest(JsonData.Write(state)) }));
        stream.WriteByte((byte)'\n');
    }

    private static object ReplayField(string folder, Dictionary<string, string> opts)
    {
        var session = FieldRecording.Verify(folder);
        using var trace = TraceFile(opts);
        if (trace != null)
        {
            var replay = session.Replay();
            Capture(trace, replay.State);
            while (replay.Result == null)
            {
                replay.SingleStep();
                Capture(trace, replay.State);
            }
        }
        return new { verified = true, matchId = session.Id, states = session.Tick + 1, session.Result, session.State.Teams };
    }
}
