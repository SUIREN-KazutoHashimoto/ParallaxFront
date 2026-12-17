using System.Collections.Immutable;

namespace Parallax.App.Planning;

public sealed record PhaseQuestion(string PhaseId, string Source, TeamPhaseView View);
public sealed record PhaseChoice(string TeamId, string Source, string Choice, string Applied, string Reason);
public sealed record PhaseBatch(string PhaseId, long AtTick, long ApplyTick, ImmutableArray<PhaseChoice> Choices);

/// <summary>Questions are frozen together. A ticket can only be redeemed once in its own phase.</summary>
internal sealed class PhaseCoordinator
{
    private readonly ImmutableArray<PhaseQuestion> questions;
    private readonly Dictionary<string, PhaseChoice> answers = new(StringComparer.Ordinal);
    public PhaseQuestion? Current => questions.FirstOrDefault(q => !answers.ContainsKey(q.View.TeamId));
    public string Id { get; }
    public long Tick { get; }

    internal PhaseCoordinator(string id, long tick, IEnumerable<(string Source, TeamPhaseView View)> teams)
    {
        Id = id;
        Tick = tick;
        questions = [.. teams.OrderBy(t => t.View.TeamId, StringComparer.Ordinal)
            .Select(t => new PhaseQuestion(id, t.Source, t.View))];
        foreach (var q in questions.Where(q => q.Source == "keep"))
            answers.Add(q.View.TeamId, Resolve(q, new("keep", "keep")));
    }

    private static PhaseChoice Resolve(PhaseQuestion q, PhaseAnswer answer)
    {
        bool valid = q.Source switch
        {
            "keep" => answer.Reason == "keep",
            "branch" => answer.Reason == "ok" && answer.Choice is "score" or "bonus",
            "manual" => answer.Reason is "ok" or "skip",
            "localLlm" => answer.Reason is "ok" or "invalid" or "timeout" or "disconnected" or "stale",
            _ => false
        };
        if (!valid || !q.View.AllowedChoices.Contains(answer.Choice, StringComparer.Ordinal) ||
            answer.Reason != "ok" && answer.Choice != "keep")
            throw new ValidationError("PHASE_ANSWER", "Invalid choice or fallback for this controller.");
        string applied = answer.Choice == "keep" ? q.View.Policy : answer.Choice;
        return new(q.View.TeamId, q.Source, answer.Choice, applied, answer.Reason);
    }

    public void Answer(PhaseQuestion ticket, PhaseAnswer answer)
    {
        if (!ReferenceEquals(ticket, Current))
            throw new ValidationError("STALE", "The phase has moved on.");
        answers.Add(ticket.View.TeamId, Resolve(ticket, answer));
    }

    public PhaseBatch Complete()
    {
        if (Current != null) throw new InvalidOperationException("Phase is not complete.");
        return new(Id, Tick, Tick + 1, [.. questions.Select(q => answers[q.View.TeamId])]);
    }

    // A recording is data, not permission to bypass the live source, choice or fallback rules.
    public PhaseBatch Read(PhaseBatch stored)
    {
        if (stored.PhaseId != Id || stored.AtTick != Tick || stored.ApplyTick != Tick + 1 ||
            stored.Choices.IsDefault || stored.Choices.Length != questions.Length ||
            stored.Choices.Any(c => c == null) ||
            stored.Choices.Select(c => c.TeamId).Distinct(StringComparer.Ordinal).Count() != questions.Length)
            throw new ValidationError("PHASE_INPUT", "Phase is missing, repeated or out of order.");
        var choices = stored.Choices.ToDictionary(c => c.TeamId, StringComparer.Ordinal);
        foreach (var q in questions)
        {
            if (!choices.TryGetValue(q.View.TeamId, out var recorded) ||
                Resolve(q, new(recorded.Choice, recorded.Reason)) != recorded)
                throw new ValidationError("PHASE_INPUT", "Recorded choice is incompatible with the team or previous policy.");
            answers[q.View.TeamId] = recorded;
        }
        return Complete();
    }
}
