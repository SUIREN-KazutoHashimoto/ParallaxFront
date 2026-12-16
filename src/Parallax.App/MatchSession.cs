using Parallax.Core;

namespace Parallax.App;

public enum Progress { Ready, Running, Paused, Finished, PhasePending }

/// <summary>Both front ends use the same step path. A P0 replay can retain every committed frame.</summary>
public sealed class MatchSession
{
    private readonly List<CommittedFrame> frames;
    private readonly List<BoardEvent> events;
    private int cursor;
    private long accumulator;
    private const long Interval = TimeSpan.TicksPerSecond / MarkerBoard.TickHz;

    public Guid Id { get; }
    public MatchContent Content { get; }
    public ScenarioSnapshot Scenario { get; }
    public Progress Status { get; private set; } = Progress.Ready;
    public bool IsReplay { get; }
    public int Speed { get; private set; } = 1;
    public long Tick => cursor;
    public long LastTick => frames.Count - 1;
    public Outcome? Result => frames[cursor].State.Result;
    public IReadOnlyList<CommittedFrame> Frames => frames.AsReadOnly();
    public IReadOnlyList<BoardEvent> Events => events.AsReadOnly();

    public MatchSession(MatchContent content, Guid? id = null)
    {
        Id = id ?? Guid.NewGuid();
        Content = content;
        Scenario = ScenarioCompiler.Compile(content.Draft);
        var first = MarkerBoard.Initial(Scenario);
        frames = [first];
        events = [..first.Events];
    }

    private MatchSession(MatchSession finished)
    {
        if (finished.Result == null) throw new InvalidOperationException("Incomplete match.");
        Id = finished.Id;
        Content = finished.Content;
        Scenario = finished.Scenario;
        frames = finished.frames;
        events = finished.events;
        IsReplay = true;
        Status = Progress.Paused;
    }

    public MatchSession Replay() => new(this);
    public Observation Observe(Audience audience) => Observation.Project(frames[cursor].State, events, audience);

    public void Play()
    {
        if (Status == Progress.Finished) return;
        Status = Progress.Running;
    }

    public void Pause()
    {
        if (Status == Progress.Running) Status = Progress.Paused;
    }

    public void SetSpeed(int value) => Speed = value is 1 or 4 ? value : throw new ArgumentOutOfRangeException(nameof(value));

    public void Advance(TimeSpan elapsed)
    {
        if (Status != Progress.Running) return;
        if (elapsed < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(elapsed));
        // A very long stall can require at most the remaining duration of the match.
        accumulator += Math.Min(elapsed.Ticks, Scenario.Limit * Interval) * Speed;
        while (Status == Progress.Running && accumulator >= Interval)
        {
            accumulator -= Interval;
            Step();
        }
    }

    public void SingleStep()
    {
        if (Status != Progress.Paused) throw new InvalidOperationException("Pause before single-stepping.");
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
        cursor = (int)tick;
        accumulator = 0;
        Status = Result == null ? Progress.Paused : Progress.Finished;
    }

    private void Step()
    {
        if (!IsReplay)
        {
            var next = MarkerBoard.Step(Scenario, frames[cursor].State);
            frames.Add(next);
            events.AddRange(next.Events);
        }
        cursor++;
        if (Result != null) Status = Progress.Finished;
    }
}
