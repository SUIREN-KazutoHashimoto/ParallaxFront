using System.Text;
using Parallax.Adapters;
using Parallax.App;
using Parallax.Core;

namespace Parallax.Cli;

internal static partial class Program
{
    private static int Main(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        try
        {
            object result = args switch
            {
                [] or ["--help"] or ["help"] => new
                {
                    build = Product.Build,
                    operationCommands = OperationHelp,
                    fieldCommands = FieldHelp,
                    commands = new[]
                    {
                        "validate <scenario.json>", "verify-suite <folder> --trace-dir <new folder>",
                        "mods validate [--root <mods>] [--profile <profile>] [--lock <new file>]",
                        "run [--root <mods>] [--profile <profile>] [--trace <new file>] [--out <new folder>]",
                        "replay <recording> --verify"
                    }
                },
                ["validate", var file] => Validate(file),
                ["verify-suite", var folder, "--trace-dir", var dest] => Suite(folder, dest),
                ["operation", .. var operation] => Operations(operation),
                ["field", .. var field] => Field(field),
                ["mods", "validate", .. var options] => Mods(Parse(options, "--root", "--profile", "--lock")),
                ["run", .. var options] => Run(Parse(options, "--root", "--profile", "--trace", "--out")),
                ["replay", var folder, "--verify"] => Replay(folder),
                _ => throw new ValidationError("USAGE", "Run with --help to list commands.")
            };
            Console.WriteLine(JsonData.Text(result));
            return 0;
        }
        catch (ValidationError e)
        {
            // A failed local connection is distinct from an invalid placement proposal.
            int exit = e.Code is "DISCONNECTED" or "HTTP" or "TIMEOUT" ? 4 : 2;
            return Error(exit, new { e.Code, e.PackId, e.File, e.JsonPath, detail = e.Message });
        }
        catch (ReplayError e)
        {
            return Error(3, new { code = "REPLAY_MISMATCH", e.Target, e.Tick, e.Expected, e.Actual });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Error(4, new { code = "SAVE", detail = "Could not save. Check access and choose unused output paths." });
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException)
        {
            return Error(2, new { code = "INPUT", detail = "Invalid input or path." });
        }
        catch (Exception e)
        {
            return Error(1, new { code = "UNEXPECTED", detail = e.GetType().Name });
        }
    }

    private static int Error(int value, object message)
    {
        Console.Error.WriteLine(JsonData.Text(message));
        return value;
    }

    private static Dictionary<string, string> Parse(string[] options, params string[] valid)
    {
        Dictionary<string, string> result = new(StringComparer.Ordinal);
        for (int i = 0; i < options.Length; i += 2)
        {
            if (!valid.Contains(options[i]) || i + 1 == options.Length || options[i + 1].StartsWith("--", StringComparison.Ordinal)
                || string.IsNullOrWhiteSpace(options[i + 1]) || !result.TryAdd(options[i], options[i + 1]))
                throw new ValidationError("USAGE", "Invalid, duplicate or incomplete option.");
        }
        return result;
    }

    private static T ReadInput<T>(Func<T> read)
    {
        try { return read(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        { throw new ValidationError("INPUT", "Input is missing or unreadable."); }
    }

    private static ScenarioDraft Load(string path) =>
        ReadInput(() => JsonData.Scenario(BoundedFiles.Read(path, BoundedFiles.DataLimit)));

    private static object Validate(string path)
    {
        var draft = Load(path);
        return new { valid = true, draft.ScenarioId, draft.Ruleset };
    }

    private static object Suite(string folder, string destination)
    {
        var scenarios = ReadInput(() => Directory.GetFiles(folder, "*.json").Order(StringComparer.Ordinal).Select(Load).ToList());
        if (scenarios.Count != 4 || scenarios.Select(s => s.ScenarioId).Distinct(StringComparer.OrdinalIgnoreCase).Count() != 4)
            throw new ValidationError("SUITE", "Four distinct scenario inputs are required.");
        OutputFiles.RequireUnused(destination);
        Directory.CreateDirectory(destination);
        List<object> results = [];
        foreach (var draft in scenarios)
        {
            var scenario = ScenarioCompiler.Compile(draft);
            var frame = MarkerBoard.Initial(scenario);
            var rows = new List<TraceRow> { TraceRow.Project(frame.State) };
            while (frame.State.Result == null)
            {
                frame = MarkerBoard.Step(scenario, frame.State);
                rows.Add(TraceRow.Project(frame.State));
            }
            string path = BoundedFiles.Inside(destination, draft.ScenarioId + ".ndjson");
            OutputFiles.WriteNew(path, OutputFiles.Lines(rows));
            results.Add(new { scenario.Id, states = rows.Count, frame.State.Result });
        }
        return new { results };
    }

    private static MatchContent Resolve(Dictionary<string, string> options)
    {
        string shipped = Path.Combine(AppContext.BaseDirectory, "content");
        var source = options.TryGetValue("--root", out string? dir) ? new PackResolver(dir)
            : new PackResolver(Path.Combine(Product.UserDirectory, "mods"), Path.Combine(shipped, "mods"));
        var profile = options.GetValueOrDefault("--profile") ?? Path.Combine(shipped, "profiles/boundary.json");
        return ReadInput(() => source.Resolve(PackResolver.LoadProfile(profile)));
    }

    private static ContentLock Mods(Dictionary<string, string> options) => SaveLock(Resolve(options).Lock, options);

    private static ContentLock SaveLock(ContentLock data, Dictionary<string, string> options)
    {
        if (options.TryGetValue("--lock", out var file))
        {
            OutputFiles.RequireUnused(file);
            OutputFiles.WriteNew(file, JsonData.Write(data));
        }
        return data;
    }

    private static void CheckRecordingPaths(string output, string? trace)
    {
        static bool ContainsPath(string folder, string target)
        {
            string relative = Path.GetRelativePath(folder, target);
            return !Path.IsPathRooted(relative) && relative != ".."
                && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);
        }

        // Check both directions before opening a trace, creating a record or requesting placement.
        OutputFiles.RequireUnused(output);
        if (trace == null) return;
        OutputFiles.RequireUnused(trace);
        if (Path.GetFileName(trace) is "" or "." or ".." || ContainsPath(output, trace) || ContainsPath(trace, output))
            throw new ValidationError("PATH", "Choose a separate trace file outside the new recording.");
    }

    private static object Run(Dictionary<string, string> options)
    {
        var session = new MatchSession(Resolve(options));
        string output = options.GetValueOrDefault("--out") ?? Path.Combine(Product.UserDirectory, "matches", session.Id.ToString("N"));
        string? trace = options.GetValueOrDefault("--trace");
        CheckRecordingPaths(output, trace);
        var store = new ReplayStore(output, session);
        session.Finish();
        store.Commit();
        if (trace != null) OutputFiles.Trace(trace, session);
        return new { build = Product.Build, matchId = session.Id, session.Scenario.Id, session.Result, recording = output };
    }

    private static object Replay(string folder)
    {
        var session = ReplayStore.Verify(folder);
        return new { verified = true, matchId = session.Id, states = session.Frames.Count, session.Result };
    }
}
