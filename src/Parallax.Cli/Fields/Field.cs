using System.Globalization;
using Parallax.Adapters.Planning;
using Parallax.App.Planning;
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
        "field generate [generation options | --preset exercise|arena] --out <new.json>",
        "field costs [--preset exercise|arena | --scenario <file> | --draft <file> | --profile <profile>]",
        "field equip --scenario <file> --unit ID --socket <path> --part <id|none> --out <new.json>",
        "field budget --scenario <file> --team ID --limit N --out <new.json>",
        "field kits",
        "field fit --scenario <file> --unit ID [--kit <1..10|none>] [--pack <1..10|none>] --out <new.json>",
        "field arena <recording> [--tick N]",
        "The fixed exercise and arena presets can also be used with field run and field place.",
        "field empty --width 12..128 --depth 12..128 --out <new.json>",
        "field draft --scenario <file> --name <alias> --user <user directory>",
        "field export (--draft <file> | --scenario <file> | --profile <profile>) --id <pack.id> --name <title> --user <user directory>",
        "field validate <scenario.json>",
        "field mods validate [--root <mods> | --user <user directory>] [--profile <profile>] [--lock <new file>]",
        "field place [generation options | --scenario <file> | --profile <profile>] --auto A,B --model NAME [--port 11434] [--timeout 60] --out <new.json>",
        "field run [generation options | --scenario <file> | --draft <file> | --profile <profile>] [--user <user directory> | --root <all mods>] [--auto A,B|none] [--model NAME --port N --timeout S] [--trace <new file>] [--out <new folder>]",
        "field run is unattended. Set scheduled phases to keep or localLlm. --auto controls placement only. --model is required for local inference.",
        "field place/run: [--place-a ollama|openai] [--place-b ollama|openai] (first and second teams in file order, replaces --auto and --model)",
        "field run: [--phase-a ollama|openai] [--phase-b ollama|openai] --phase-seconds 3,10 (explicit times required for these selectors)",
        "Providers: [--model-a NAME] [--model-b NAME] [--openai-model-a NAME] [--openai-model-b NAME] [--max-calls 12] [--max-output-tokens 8192]",
        "OpenAI sends limited game inputs to an external service and may incur charges. Set your key in the game or OPENAI_API_KEY.",
        "field replay <recording> --verify [--trace <new file>]",
        "field branch <parent> --tick N --team A --choice score|bonus --out <new folder> [--trace <new file>]",
        "field compare <first> <second>",
        "field series [generation options] --runs N --out <new folder>",
        "field measure [generation options] [--air-width N --air-depth N] [--record <new folder>]",
        "generation options: --preset ground|sea|integrated --width 12..128 --depth 12..128 --land 0..100 --relief 2..24 --seed N --match-seed N --count 1..256"
    ];
    private static readonly string[] GenerationOptions =
        ["--preset", "--width", "--depth", "--land", "--relief", "--seed", "--match-seed", "--count"];

    private static string[] FieldOptions =>
        [.. GenerationOptions, "--scenario", "--root", "--profile", "--auto", "--model", "--out", .. PlannerFlags];

    private static object Field(string[] args) => args switch
    {
        ["branch", var folder, .. var options] => BranchField(folder, options),
        ["compare", var first, var second] => CompareFields(first, second),
        ["series", .. var options] => Series(options),
        ["measure", .. var options] => Measure(options),
        ["costs", .. var options] => Charges(ReadField(Parse(options, "--preset", "--scenario", "--draft", "--profile", "--root", "--user")).Draft),
        ["kits"] => ArenaKits(),
        ["fit", .. var options] => FitKit(Parse(options, "--scenario", "--unit", "--kit", "--pack", "--out")),
        ["arena", var folder, .. var options] => ArenaReport(folder, Parse(options, "--tick")),
        ["equip", .. var options] => Refit(Parse(options, "--scenario", "--unit", "--socket", "--part", "--out"), false),
        ["budget", .. var options] => Refit(Parse(options, "--scenario", "--team", "--limit", "--out"), true),
        ["generate", .. var options] => GenerateField(Parse(options, [.. GenerationOptions, "--out"])),
        ["empty", .. var options] => EmptyField(Parse(options, "--width", "--depth", "--out")),
        ["draft", .. var options] => SaveFieldDraft(Parse(options, "--scenario", "--name", "--user")),
        ["export", .. var options] => ExportField(Parse(options, "--scenario", "--draft", "--profile", "--id", "--name", "--user")),
        ["validate", var file] => FieldInfo(ReadInput(() => FieldLibrary.Read(file))),
        ["mods", "validate", .. var options] => FieldMods(Parse(options, "--root", "--user", "--profile", "--lock")),
        ["place", .. var options] => SavePlacement(Parse(options, FieldOptions)),
        ["run", .. var options] => RunField(Parse(options, [.. FieldOptions, "--trace", "--draft", "--user", "--phase-seconds"])),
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
        var library = FieldFiles(opts);
        bool profileSource = opts.ContainsKey("--root") || opts.ContainsKey("--profile");
        if (opts.ContainsKey("--root") && opts.ContainsKey("--user"))
            throw new ValidationError("USAGE", "Use --root for a complete pack set or --user for installed user packs.");
        if ((profileSource ? 1 : 0) + (opts.ContainsKey("--scenario") ? 1 : 0)
            + (opts.ContainsKey("--draft") ? 1 : 0) + (GenerationOptions.Any(opts.ContainsKey) ? 1 : 0) > 1)
            throw new ValidationError("USAGE", "Choose one scenario source.");
        if (profileSource)
        {
            var resolver = opts.TryGetValue("--root", out string? dir) ? new PackResolver(dir) : library.Installed;
            var profile = opts.GetValueOrDefault("--profile") ?? Path.Combine(library.DataRoot, "profiles/integrated.json");
            return resolver.ResolveField(PackResolver.LoadProfile(profile));
        }
        if (opts.TryGetValue("--draft", out var draftPath))
        {
            var saved = new DraftStore(library).Read(draftPath);
            FieldValidator.Validate(saved.Draft);
            return saved;
        }
        if (opts.TryGetValue("--scenario", out var scenario))
            return library.LoadSnapshot(FieldLibrary.Read(scenario));
        string name = opts.GetValueOrDefault("--preset") ?? "integrated";
        if (!GenerationOptions.Skip(1).Any(opts.ContainsKey)) return library.BuiltIn(name);
        if (name is "exercise" or "arena")
            throw new ValidationError("PRESET", $"{name} is a fixed map. Use --preset {name} without generation options.");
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

    private static ContentLock FieldMods(Dictionary<string, string> opts) => SaveLock(ReadField(opts).Lock, opts);

    private static LocalSettings ModelOptions(Dictionary<string, string> opts) =>
        new(opts.GetValueOrDefault("--model") ?? "", Number(opts, "--port", 11434), Number(opts, "--timeout", 60));

    private static FieldPlanner ConfigureField(Dictionary<string, string> opts, ref FieldContent content, bool placeOnly)
    {
        var draft = content.Draft;
        if (HasPlannerOptions(opts) || opts.ContainsKey("--phase-seconds"))
        {
            if (opts.ContainsKey("--auto") || opts.ContainsKey("--model"))
                throw new ValidationError("USAGE", "Use team-specific providers separately from --auto and --model.");
            var args = PlannerArguments(opts, draft.Teams[0].Id, draft.Teams[1].Id);
            bool phase = args.Routes.Any(r => r.Purpose == "phase");
            if (placeOnly && phase || phase != opts.ContainsKey("--phase-seconds"))
                throw new ValidationError("USAGE", "Use field run with --phase-seconds and --phase-a or --phase-b.");
            var times = draft.PhaseTimesSeconds;
            if (opts.TryGetValue("--phase-seconds", out var seconds))
                times = [.. seconds.Split(',').Select(v => int.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out var n)
                    ? n : throw new ValidationError("USAGE", "Specify whole seconds separated by commas."))];
            var manual = draft.Teams.Where(t => t.Phase == "manual" &&
                !args.Routes.Any(r => r.TeamId == t.Id && r.Purpose == "phase")).Select(t => t.Id);
            var candidate = FieldPlanner.Configure(draft, args.Routes, times, manual);
            if (!placeOnly) FieldSession.ValidateUnattended(candidate);
            content = content.Edit(candidate);
            return new(candidate, args.Routes, args.MaxCalls, args.MaxOutputTokens, placeOnly);
        }

        if (!placeOnly) FieldSession.ValidateUnattended(draft);
        if (opts.TryGetValue("--auto", out var teams))
        {
            var ids = teams == "none" ? [] : teams.Split(',');
            if (ids.Length != ids.Distinct(StringComparer.Ordinal).Count() || ids.Any(id => !draft.Teams.Any(t => t.Id == id)))
                throw new ValidationError("TEAM", "Specify distinct team IDs separated by commas or none.");
            content = content.Edit(content.Draft with
            {
                Teams = [.. content.Draft.Teams.Select(t => t with { Placement = ids.Contains(t.Id) ? "localLlm" : "manual" })]
            });
        }
        var settings = ModelOptions(opts);
        bool needed = !PlacementRules.Requests(content.Draft).IsEmpty ||
            !placeOnly && FieldSession.RequiresPhaseModel(content.Draft);
        if (needed) settings.Validate();
        return new(content.Draft, needed ? FieldPlanner.LocalRoutes(content.Draft, settings) : [], 30000, 8192, placeOnly);
    }

    private static FieldContent PlaceField(FieldContent source, FieldPlanner planner) =>
        planner.HasPlacement ? new PlacementCoordinator().ProposeAsync(source, planner.Router, planner.Timeout)
            .GetAwaiter().GetResult() : source;

    private static object SavePlacement(Dictionary<string, string> opts)
    {
        if (!opts.TryGetValue("--out", out var file)) throw new ValidationError("USAGE", "Specify --out.");
        OutputFiles.RequireUnused(file);
        var source = ReadField(opts);
        using var planner = ConfigureField(opts, ref source, true);
        var content = PlaceField(source, planner);
        // The saved layout is ready for offline play without asking the model again.
        var s = content.Draft with { Teams = [.. content.Draft.Teams.Select(t => t with { Placement = "manual" })] };
        FieldLibrary.WriteNew(file, s);
        return new { prepared = true, calls = planner.Router.Calls, modelCalls = planner.Router.Usage, scenario = FieldInfo(s) };
    }

    private static object RunField(Dictionary<string, string> opts)
    {
        var matchId = Guid.NewGuid();
        string output = opts.GetValueOrDefault("--out") ?? Path.Combine(Product.UserDirectory, "fields", matchId.ToString("N"));
        CheckRecordingPaths(output, opts.GetValueOrDefault("--trace"));
        var source = ReadField(opts);
        using var planner = ConfigureField(opts, ref source, false);
        var content = PlaceField(source, planner);
        var session = new FieldSession(content, matchId, planner.ModelId);
        using var trace = TraceFile(opts);
        var store = new FieldRecording(output, session);
        Capture(trace, session.State);
        if (trace != null)
        {
            var boundaries = session.Scenario.PhaseTimesSeconds.Select(t => (long)t * FieldScenario.TickHz).ToHashSet();
            session.Committed += f =>
            {
                Capture(trace, f.State);
                // A reader can inspect the completed tick during a real-time wait for local inference.
                if (boundaries.Contains(f.State.Tick)) trace.Flush();
            };
        }
        session.FinishAsync(planner.Router, planner.Timeout).GetAwaiter().GetResult();
        planner.RecordCalls(session);
        store.Commit();
        return new
        {
            build = Product.Build, matchId = session.Id, session.Scenario.ScenarioId, session.Result, session.State.Teams,
            placementCalls = session.ModelCalls.Count(c => c.Sent && c.Purpose == "placement"),
            phaseCalls = session.ModelCalls.Count(c => c.Sent && c.Purpose == "phase"),
            phases = session.Inputs.Count, session.ModelCalls, recording = output
        };
    }

    private static FileStream? TraceFile(Dictionary<string, string> opts)
    {
        if (!opts.TryGetValue("--trace", out var path)) return null;
        OutputFiles.RequireUnused(path);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        return new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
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
        return new
        {
            verified = true, matchId = session.Id, states = session.Tick + 1, session.Result, session.State.Teams,
            phases = session.Inputs.Count, session.ModelCalls
        };
    }
}
