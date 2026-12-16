using System.Collections.Immutable;
using Parallax.App;
using Parallax.App.Fields;
using Parallax.Core.Fields;

namespace Parallax.Adapters.Fields;

public sealed record TeamDelta(string TeamId, int First, int Second, int Delta);
public sealed record FieldComparison(Guid FirstId, Guid SecondId, long? FirstDifferentTick, long? FirstScoreTick,
    SurveyResult FirstResult, SurveyResult SecondResult, ImmutableArray<TeamDelta> Teams);

public sealed partial class FieldRecording
{
    public static FieldSession Branch(FieldSession parent, long atTick, string teamId, string choice, string output)
    {
        OutputFiles.RequireUnused(output);
        return Recreate(output, parent.Fork(atTick, teamId, choice));
    }

    public static FieldSession Branch(FieldSession parent, long atTick, string teamId, string choice, FieldLibrary library)
    {
        var child = parent.Fork(atTick, teamId, choice);
        return Recreate(library.Match(child.Id), child);
    }

    public static FieldComparison Compare(FieldSession first, FieldSession second)
    {
        if (first.Result == null || second.Result == null)
            throw new ValidationError("INCOMPLETE", "Comparison requires two completed recordings.");
        if (!JsonData.Write(first.Scenario).AsSpan().SequenceEqual(JsonData.Write(second.Scenario)) ||
            !FieldSession.SameState(first.InitialState, second.InitialState))
            throw new ValidationError("INITIAL_STATE", "Compare recordings of the same scenario and starting positions.");
        long? change = null, score = null;
        if (!ReferenceEquals(first, second))
        {
            var a = first.Replay();
            var b = second.Replay();
            while (a.Result == null || b.Result == null)
            {
                if (a.Result == null) a.SingleStep();
                if (b.Result == null) b.SingleStep();
                long tick = Math.Max(a.Tick, b.Tick);
                if (change == null && !FieldSession.SameState(a.State, b.State)) change = tick;
                if (!a.State.Teams.Select(t => t.Score).SequenceEqual(b.State.Teams.Select(t => t.Score)))
                {
                    score = tick;
                    break;
                }
            }
        }
        var teams = first.State.Teams.Zip(second.State.Teams, (a, b) =>
            new TeamDelta(a.Id, a.Score, b.Score, b.Score - a.Score));
        return new(first.Id, second.Id, change, score, first.Result, second.Result, [.. teams]);
    }
}
