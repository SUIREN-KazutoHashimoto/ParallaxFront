using Parallax.Adapters;
using Parallax.Adapters.Fields;
using Parallax.App;

namespace Parallax.Cli;

internal static partial class Program
{
    private static object BranchField(string folder, string[] args)
    {
        var opts = Parse(args, "--tick", "--team", "--choice", "--out", "--trace");
        int atTick = Number(opts, "--tick", -1);
        if (atTick < 0) throw new ValidationError("USAGE", "Specify --tick.");
        string teamId = Required(opts, "--team");
        string choice = Required(opts, "--choice");
        string output = Required(opts, "--out");
        var parent = FieldRecording.Verify(folder);
        CheckRecordingPaths(output, opts.GetValueOrDefault("--trace"));
        var child = FieldRecording.Branch(parent, atTick, teamId, choice, output);
        using var trace = TraceFile(opts);
        if (trace != null)
        {
            var replay = child.Replay();
            Capture(trace, replay.State);
            while (replay.Result == null)
            {
                replay.SingleStep();
                Capture(trace, replay.State);
            }
        }
        return new
        {
            build = Product.Build, matchId = child.Id, parentId = parent.Id, atTick, teamId, choice,
            child.Scenario.ScenarioId, recording = output, child.Result, child.State.Teams,
            comparison = FieldRecording.Compare(parent, child)
        };
    }

    private static object CompareFields(string first, string second) =>
        FieldRecording.Compare(FieldRecording.Verify(first), FieldRecording.Verify(second));
}
