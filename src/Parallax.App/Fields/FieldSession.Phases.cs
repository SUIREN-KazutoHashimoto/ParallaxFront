using System.Collections.Immutable;
using Parallax.App.Planning;
using Parallax.Core;
using Parallax.Core.Fields;

namespace Parallax.App.Fields;

// survey-v1 consumes both seeds while creating the grid. No random draw is made after tick zero.
// InputCursor counts *applied* inputs; NextPhaseIndex includes a batch confirmed for the next tick.
public sealed record FieldCheckpoint(SurveyState State, int InputCursor, int NextPhaseIndex,
    long? NextPhaseTick, int EventCount, int TerrainSeed, int MatchSeed, long RandomDraws);

public sealed partial class FieldSession
{
    private readonly List<PhaseBatch> inputs = [];
    private readonly ImmutableArray<long> schedule;
    private PhaseCoordinator? phase;
    private Progress resume;
    private int inputCursor;
    private IReadOnlyList<PhaseBatch>? recorded;
    public IReadOnlyList<PhaseBatch> Inputs => inputs.AsReadOnly();
    public PhaseQuestion? Question => phase?.Current;
    public IReadOnlyList<FieldCheckpoint> Checkpoints => checkpoints.AsReadOnly();
    public long RestoredTick { get; private set; }

    public static bool RequiresPhaseModel(FieldScenario scenario) =>
        scenario.PhaseTimesSeconds.Any(t => t < scenario.TimeLimitSeconds) && scenario.Teams.Any(t => t.Phase == "localLlm");

    public static void ValidateUnattended(FieldScenario scenario)
    {
        if (scenario.PhaseTimesSeconds.Any(t => t < scenario.TimeLimitSeconds) && scenario.Teams.Any(t => t.Phase == "manual"))
            throw new ValidationError("MANUAL_PHASE", "An unattended match cannot wait for a manual phase answer.");
    }

    private TeamPhaseView Freeze(string teamId)
    {
        var own = Observe(new Audience(Perspective.Team, teamId), 0);
        var team = own.Teams.Single();
        string[] kinds = ["collect", "bonus"];
        return new(team.Id, Tick, team.Score, team.Policy, ["keep", "score", "bonus"],
            [.. kinds.Where(kind => own.OpenTasks.Any(t => t.Kind == kind))]);
    }

    private void OpenPhase()
    {
        var request = new PhaseCoordinator(PhaseId(inputs.Count), Tick,
            Scenario.Teams.Select(t => (SourceAt(t, Tick), Freeze(t.Id))));
        if (recorded != null)
        {
            if (inputs.Count >= recorded.Count)
                throw new ValidationError("PHASE_INPUT", "Missing phase input.");
            Confirm(request.Read(recorded[inputs.Count]));
        }
        else if (request.Current == null) Confirm(request.Complete());
        else
        {
            phase = request;
            resume = Status;
            Status = Progress.PhasePending;
            accumulator = 0;
        }
    }

    public void AnswerManual(PhaseQuestion ticket, string? choice)
    {
        if (ticket.Source != "manual") throw new ValidationError("PHASE_SOURCE", "This team is not controlled manually.");
        Answer(ticket, new(choice ?? "keep", choice == null ? "skip" : "ok"));
    }

    public void AnswerModel(PhaseQuestion ticket, PhaseAnswer answer)
    {
        if (ticket.Source != "localLlm") throw new ValidationError("PHASE_SOURCE", "This team does not use a model.");
        Answer(ticket, answer);
    }

    private void Answer(PhaseQuestion ticket, PhaseAnswer answer)
    {
        if (phase == null || Status != Progress.PhasePending)
            throw new ValidationError("STALE", "No pending request.");
        phase.Answer(ticket, answer);
        if (phase.Current != null) return;
        Confirm(phase.Complete());
        phase = null;
        Status = resume;
    }

    private void Confirm(PhaseBatch batch)
    {
        CheckRevisions(batch);
        inputs.Add(batch);
        // Bound the number of stored states even for the longest every-second schedule.
        int stride = Math.Max(1, (schedule.Length + SnapshotBudget - 1) / SnapshotBudget);
        if (inputs.Count == 1 || inputs.Count % stride == 0 || Tick % SnapshotInterval == 0)
            Checkpoint();
    }

    private void Checkpoint()
    {
        long? next = Result == null && inputs.Count < schedule.Length ? schedule[inputs.Count] : null;
        checkpoints.Add(new(State, inputCursor, inputs.Count, next, events.Count, Scenario.Generation.Seed, Scenario.MatchSeed, 0));
        // Rebuilt during verification, never part of the checkpoint's on-disk format.
        headingSnapshots[Tick] = headings;
    }

    private SurveyFrame Calculate()
    {
        if (inputCursor >= inputs.Count || inputs[inputCursor].ApplyTick > Tick + 1)
            return SurveyBoard.Step(Scenario, State);
        var batch = inputs[inputCursor++];
        if (batch.ApplyTick != Tick + 1) throw new InvalidOperationException("Skipped a committed input.");
        return SurveyBoard.Step(Scenario, State, [.. batch.Choices.Where(c => c.Source != "keep")
            .Select(c => new SurveyPolicy(c.TeamId, c.Applied, c.Reason))]);
    }

    /// <summary>Finish an unattended match with a single outstanding request at a time.</summary>
    public async Task FinishAsync(IPhaseModel? model, TimeSpan timeout, CancellationToken token = default)
    {
        if (!IsReplay)
        {
            ValidateUnattended(Scenario);
            if (RequiresPhaseModel(Scenario) && (model == null || timeout <= TimeSpan.Zero))
                throw new ValidationError("LOCAL_SETTINGS", "A local model is required by the phase schedule.");
        }
        while (Result == null)
        {
            token.ThrowIfCancellationRequested();
            Finish();
            if (Question is not { } q) continue;
            var answer = await PhaseModel.RequestAsync(model!, q.View, q.PhaseId, timeout, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            AnswerModel(q, answer);
        }
    }

    /// <summary>Recalculate from zero with recorded decisions. Never invokes a model or a manual controller.</summary>
    public void FinishRecorded(IReadOnlyList<PhaseBatch> batches)
    {
        if (IsReplay || Status != Progress.Ready) throw new InvalidOperationException("Use a fresh session.");
        recorded = batches;
        try
        {
            if (schedule.Length > 0 && schedule[0] == 0)
            {
                checkpoints.Clear();
                headingSnapshots.Clear();
                OpenPhase();
            }
            Finish();
            if (Origin != null && Origin.AtTick >= Tick)
                throw new ValidationError("BRANCH_TIME", "The saved match finished before the revision.");
            if (inputs.Count != batches.Count)
                throw new ValidationError("PHASE_INPUT", "Unexpected input after the final scheduled phase.");
        }
        finally { recorded = null; }
    }

    /// <summary>Install disk checkpoints only after comparing all state, cursors and seeds to a clean run.</summary>
    public void RestoreCheckpoints(IReadOnlyList<FieldCheckpoint> loaded)
    {
        if (IsReplay || Result == null) throw new InvalidOperationException("A complete reference match is required.");
        if (loaded.Count != checkpoints.Count || !loaded.Zip(checkpoints, Identical).All(equal => equal))
            throw new ValidationError("SNAPSHOT", "Checkpoint does not match the recorded match.");
        for (int i = 0; i < loaded.Count; i++) checkpoints[i] = loaded[i];
    }

    private static bool Identical(FieldCheckpoint a, FieldCheckpoint b)
    {
        return a with { State = b.State } == b && SameState(a.State, b.State);
    }

    public static bool SameState(SurveyState x, SurveyState y)
    {
        return x with { Units = y.Units, Pending = y.Pending, Collected = y.Collected, Teams = y.Teams } == y &&
            x.Teams.SequenceEqual(y.Teams) && x.Pending.SequenceEqual(y.Pending) && x.Collected.SequenceEqual(y.Collected) &&
            x.Units.Length == y.Units.Length && x.Units.Zip(y.Units).All(pair =>
                pair.First with { Known = pair.Second.Known } == pair.Second &&
                pair.First.Known.SequenceEqual(pair.Second.Known));
    }
}
