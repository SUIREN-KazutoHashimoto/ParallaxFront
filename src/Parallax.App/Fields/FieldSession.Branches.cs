using System.Collections.Immutable;
using System.Globalization;
using Parallax.App.Planning;
using Parallax.Core.Fields;

namespace Parallax.App.Fields;

/// <summary>An explicit policy decision in an offline branch. The map and the original rules stay fixed.</summary>
public sealed record PolicyRevision(long AtTick, string TeamId, string Choice);
public sealed record FieldBranch(Guid ParentId, long AtTick, string TeamId, string Choice, long ParentLastTick,
    long RestoredTick, long RecordedUntil, ImmutableArray<PolicyRevision> Changes);

public sealed partial class FieldSession
{
    public FieldBranch? Origin { get; }
    private readonly Dictionary<(long Tick, string Team), string> changes = [];
    private readonly HashSet<long> originalTimes;

    private void RegisterChanges(FieldBranch data)
    {
        if (data.ParentId == Id || data.ParentId == Guid.Empty || data.AtTick < 0 || data.AtTick >= data.ParentLastTick ||
            data.ParentLastTick > Limit || data.RestoredTick < 0 || data.RestoredTick > data.AtTick ||
            data.RecordedUntil < 1 || data.RecordedUntil > data.ParentLastTick || data.Changes.IsDefaultOrEmpty ||
            data.Changes.Length > Limit * Scenario.Teams.Length)
            throw new ValidationError("BRANCH", "Invalid origin or recorded time span.");
        foreach (var entry in data.Changes)
        {
            if (entry == null || entry.AtTick < 0 || entry.AtTick >= data.ParentLastTick ||
                !Scenario.Teams.Any(t => t.Id == entry.TeamId) || entry.Choice is not ("score" or "bonus") ||
                !changes.TryAdd((entry.AtTick, entry.TeamId), entry.Choice))
                throw new ValidationError("BRANCH", "Invalid policy revision.");
        }
        if (changes.GetValueOrDefault((data.AtTick, data.TeamId)) != data.Choice)
            throw new ValidationError("BRANCH", "The branch decision does not match its recorded revision.");
    }

    private string SourceAt(FieldTeam team, long tick)
    {
        if (Origin == null) return team.Phase;
        if (changes.ContainsKey((tick, team.Id))) return "branch";
        return originalTimes.Contains(tick) && tick < Origin.RecordedUntil ? team.Phase : "keep";
    }

    private string PhaseId(int index) => "p" + (index + 1).ToString(CultureInfo.InvariantCulture);

    private void CheckRevisions(PhaseBatch batch)
    {
        foreach (var item in batch.Choices)
            if (item.Source == "branch" && changes.GetValueOrDefault((batch.AtTick, item.TeamId)) != item.Choice)
                throw new ValidationError("BRANCH", "Branch decision and committed input disagree.");
    }

    /// <summary>
    /// Restore the nearest point, retain the verified prefix, and compute the changed suffix without
    /// external I/O. Recording the returned session independently verifies its entire history from zero.
    /// </summary>
    public FieldSession Fork(long atTick, string teamId, string choice)
    {
        if (!IsReplay && Result == null) throw new ValidationError("BRANCH", "Finish the parent match first.");
        if (atTick < 0 || atTick >= LastTick) throw new ValidationError("BRANCH_TIME", "Select a tick before the end.");
        if (!Scenario.Teams.Any(t => t.Id == teamId) || choice is not ("score" or "bonus"))
            throw new ValidationError("BRANCH_CHOICE", "Choose a team and a permitted scoring policy.");
        var point = checkpoints.Last(p => p.State.Tick <= atTick);
        var prior = Origin?.Changes ?? [];
        var edits = prior.Where(e => e.AtTick < LastTick && (e.AtTick != atTick || e.TeamId != teamId))
            .Append(new(atTick, teamId, choice)).OrderBy(e => e.AtTick).ThenBy(e => e.TeamId, StringComparer.Ordinal);
        var ancestry = new FieldBranch(Id, atTick, teamId, choice, LastTick, point.State.Tick,
            Math.Min(LastTick, Origin?.RecordedUntil ?? LastTick), [.. edits]);
        var child = new FieldSession(Content, modelId: ModelId, origin: ancestry);
        var plan = child.Rebase(inputs);
        child.State = point.State;
        child.headings = headingSnapshots[point.State.Tick];
        child.RestoredTick = child.LastTick = point.State.Tick;
        child.inputCursor = plan.Count(b => b.AtTick < child.Tick);
        child.inputs.AddRange(plan.TakeWhile(b => b.AtTick <= child.Tick));
        child.events.Clear();
        child.events.AddRange(events.Take(point.EventCount));
        // The new plan can insert a decision before a saved "next phase". Rebuild these cursors.
        child.checkpoints.Clear();
        child.headingSnapshots.Clear();
        foreach (var before in checkpoints.TakeWhile(p => p.State.Tick < point.State.Tick))
        {
            int index = before.NextPhaseIndex;
            child.checkpoints.Add(before with { NextPhaseTick = index < child.schedule.Length ? child.schedule[index] : null });
            child.headingSnapshots[before.State.Tick] = headingSnapshots[before.State.Tick];
        }
        child.Checkpoint();
        child.recorded = plan;
        try { child.Finish(); }
        finally { child.recorded = null; }
        // Retain metadata only for decisions inherited by this branch.
        foreach (var call in modelCalls)
            if (call.Purpose == "placement" || call.Tick < child.Tick && !child.changes.ContainsKey((call.Tick, call.TeamId)))
                child.RecordModelCall(call);
        return child;
    }

    private List<PhaseBatch> Rebase(List<PhaseBatch> previous)
    {
        var history = previous.ToDictionary(b => b.AtTick);
        var policy = State.Teams.ToDictionary(t => t.Id, t => t.Policy, StringComparer.Ordinal);
        List<PhaseBatch> plan = [];
        foreach (long at in schedule)
        {
            var choices = ImmutableArray.CreateBuilder<PhaseChoice>();
            foreach (var team in Scenario.Teams.OrderBy(t => t.Id, StringComparer.Ordinal))
            {
                string source = SourceAt(team, at);
                string choice = "keep", reason = "keep";
                if (source == "branch")
                {
                    choice = changes[(at, team.Id)];
                    reason = "ok";
                }
                else if (source != "keep")
                {
                    var answer = history[at].Choices.Single(c => c.TeamId == team.Id);
                    choice = answer.Choice;
                    reason = answer.Reason;
                }
                if (choice != "keep") policy[team.Id] = choice;
                choices.Add(new(team.Id, source, choice, policy[team.Id], reason));
            }
            plan.Add(new(PhaseId(plan.Count), at, at + 1, choices.ToImmutable()));
        }
        return plan;
    }
}
