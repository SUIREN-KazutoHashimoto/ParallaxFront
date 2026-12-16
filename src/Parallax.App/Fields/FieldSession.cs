using System.Collections.Immutable;
using Parallax.Core;
using Parallax.Core.Fields;

namespace Parallax.App.Fields;

/// <summary>The only per-tick data sent to the field renderer. No future tasks or pending notices.</summary>
public sealed record SurveyView(long Tick, ImmutableArray<SurveyUnit> Units, ImmutableArray<SurveyTeam> Teams,
    ImmutableArray<FieldTask> OpenTasks, ImmutableArray<SurveyEvent> History, SurveyResult? Result);

public sealed partial class FieldSession
{
    private const long Interval = TimeSpan.TicksPerSecond / FieldScenario.TickHz;
    private readonly List<SurveyEvent> events;
    private readonly List<FieldCheckpoint> checkpoints = [];
    private long accumulator;
    public Guid Id { get; }
    public string? ModelId { get; }
    public FieldContent Content { get; }
    public FieldScenario Scenario => Content.Draft;
    public SurveyState State { get; private set; }
    public SurveyState InitialState => checkpoints[0].State;
    public IReadOnlyList<SurveyState> Snapshots => checkpoints.Select(c => c.State).ToArray();
    public IReadOnlyList<SurveyEvent> Events => events.AsReadOnly();
    public event Action<SurveyFrame>? Committed;
    public long Tick => State.Tick;
    public long LastTick { get; private set; }
    public long Limit => Scenario.TimeLimitSeconds * FieldScenario.TickHz;
    private int SnapshotBudget => Math.Clamp(200000 / (Scenario.Roster.Length * (Scenario.Tasks.Length + 1)), 4, 80);
    public int SnapshotInterval => Math.Max(30, (int)(Limit / SnapshotBudget));
    public Progress Status { get; private set; } = Progress.Ready;
    public int Speed { get; private set; } = 1;
    public bool IsReplay { get; }
    public SurveyResult? Result => State.Result;

    public FieldSession(FieldContent content, Guid? id = null, string? modelId = null, FieldBranch? origin = null)
    {
        Id = id ?? Guid.NewGuid();
        if (modelId != null && (modelId.Length != 64 || !modelId.All(char.IsAsciiHexDigitLower)))
            throw new ValidationError("MODEL_ID", "Expected a SHA-256 model identifier.");
        ModelId = modelId;
        Content = content;
        var initial = SurveyBoard.Initial(FieldValidator.Validate(Scenario));
        State = initial.State;
        Origin = origin;
        if (origin != null) RegisterChanges(origin);
        originalTimes = Scenario.PhaseTimesSeconds.Select(t => (long)t * FieldScenario.TickHz).ToHashSet();
        schedule = [.. originalTimes.Concat(changes.Keys.Select(k => k.Tick)).Distinct().Order()];
        events = [.. initial.Events];
        Checkpoint();
    }

    private FieldSession(FieldSession finished)
    {
        if (finished.Result == null) throw new InvalidOperationException("Match is not complete.");
        IsReplay = true;
        Id = finished.Id;
        ModelId = finished.ModelId;
        Origin = finished.Origin;
        originalTimes = finished.originalTimes;
        changes = finished.changes;
        Content = finished.Content;
        events = finished.events;
        checkpoints = finished.checkpoints;
        inputs = finished.inputs;
        schedule = finished.schedule;
        State = InitialState;
        LastTick = finished.LastTick;
        Status = Progress.Paused;
    }

    public FieldSession Replay() => new(this);
    public void Play() { if (Result == null && Status != Progress.PhasePending) Status = Progress.Running; }
    public void Pause() { if (Status == Progress.Running) Status = Progress.Paused; }
    public void SetSpeed(int speed) => Speed = speed is 1 or 4 ? speed : throw new ArgumentOutOfRangeException(nameof(speed));

    public void Advance(TimeSpan elapsed)
    {
        if (Status != Progress.Running) return;
        ArgumentOutOfRangeException.ThrowIfNegative(elapsed.Ticks);
        accumulator += Math.Min(elapsed.Ticks, Limit * Interval) * Speed;
        while (Status == Progress.Running && accumulator >= Interval)
        {
            accumulator -= Interval;
            Step();
        }
    }

    public void SingleStep()
    {
        if (Status != Progress.Paused) throw new InvalidOperationException("Pause first.");
        accumulator = 0;
        Step();
    }

    public void Finish()
    {
        Play();
        while (Status == Progress.Running) Step();
    }

    public void Seek(long tick)
    {
        if (!IsReplay || tick < 0 || tick > LastTick) throw new ArgumentOutOfRangeException(nameof(tick));
        var point = checkpoints.Last(s => s.State.Tick <= tick);
        State = point.State;
        inputCursor = point.InputCursor;
        RestoredTick = State.Tick;
        while (State.Tick < tick) State = Calculate().State;
        accumulator = 0;
        Status = Result == null ? Progress.Paused : Progress.Finished;
    }

    private void Step()
    {
        var frame = Calculate();
        State = frame.State;
        if (!IsReplay)
        {
            events.AddRange(frame.Events);
            LastTick = State.Tick;
            Committed?.Invoke(frame);
            if (Result == null && inputs.Count < schedule.Length && schedule[inputs.Count] == Tick) OpenPhase();
            else if (Result != null || Tick % SnapshotInterval == 0) Checkpoint();
        }
        if (Result != null) Status = Progress.Finished;
    }

    public SurveyView Observe(Audience audience, int historyLimit = 100)
    {
        if (historyLimit < 0) throw new ArgumentOutOfRangeException(nameof(historyLimit));
        bool all = audience.Kind == Perspective.All;
        var units = State.Units.Where(u => all || audience.Kind switch
        {
            Perspective.Team => u.Team == audience.Id,
            Perspective.Unit => u.Id == audience.Id,
            _ => false
        }).ToImmutableArray();
        if (units.Length == 0) throw new ArgumentException("Unknown audience.", nameof(audience));
        var teams = all ? State.Teams : State.Teams.Where(t => t.Id == units[0].Team).ToImmutableArray();
        var open = all
            ? Scenario.Tasks.Where(t => t.OpensAt <= Tick && !State.Collected.Contains(t.Id))
            : units.SelectMany(u => u.Known).GroupBy(n => n.Task.Id, StringComparer.Ordinal)
                .Select(g => g.OrderByDescending(n => n.Created).ThenBy(n => n.Kind, StringComparer.Ordinal).First())
                .Where(n => n.Kind == "open").Select(n => n.Task);
        var ids = units.Select(u => u.Id).ToHashSet(StringComparer.Ordinal);
        var history = Enumerable.Range(0, events.Count).Reverse().Select(i => events[i])
            .Where(e => e.Tick <= Tick && (all || e.Reason is "start" or "time" or "score" ||
                e.Reason.StartsWith("policy-", StringComparison.Ordinal) && e.TeamId == units[0].Team ||
                e.UnitId != null && ids.Contains(e.UnitId) && e.Reason != "point"))
            .Take(historyLimit).Reverse().Select((e, i) => all ? e : e with { Sequence = i }).ToImmutableArray();
        return new(Tick, units, teams, [.. open.OrderBy(t => t.Id, StringComparer.Ordinal)], history, Result);
    }
}
