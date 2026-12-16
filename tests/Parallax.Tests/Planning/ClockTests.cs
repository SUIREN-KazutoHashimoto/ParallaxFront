using Parallax.App;
using Parallax.App.Planning;

namespace Parallax.Tests.Planning;

// Single-threaded test clock. WaitAsync uses this timer so no test depends on a scheduler sleep.
internal sealed class ManualTime : TimeProvider
{
    private readonly List<Alarm> alarms = [];
    private long ticks;
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    public override long GetTimestamp() => ticks;
    public void Advance(TimeSpan step)
    {
        ticks += step.Ticks;
        foreach (var alarm in alarms.ToArray()) alarm.Check(ticks);
    }
    public override ITimer CreateTimer(TimerCallback call, object? state, TimeSpan due, TimeSpan period)
    {
        var alarm = new Alarm(this, call, state);
        alarms.Add(alarm);
        alarm.Change(due, period);
        return alarm;
    }

    private sealed class Alarm(ManualTime clock, TimerCallback callback, object? state) : ITimer
    {
        private long limit;
        public bool Change(TimeSpan due, TimeSpan period)
        {
            limit = due == Timeout.InfiniteTimeSpan ? long.MaxValue : clock.ticks + due.Ticks;
            return true;
        }
        public void Dispose() => limit = long.MaxValue;
        public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
        public void Check(long now)
        {
            if (now < limit) return;
            Dispose();
            callback(state);
        }
    }
}

public sealed class ClockTests
{
    private static readonly RequestKey Key = new(Guid.NewGuid(), 1, "A", "placement", null);
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(60);

    [Theory]
    [InlineData(59999, true)]
    [InlineData(60000, false)]
    [InlineData(60001, false)]
    public async Task DeadlineWinsAtEquality(int ms, bool accepted)
    {
        var clock = new ManualTime();
        var attempt = ModelDeadline.RequestAsync(Key, _ =>
        {
            clock.Advance(TimeSpan.FromMilliseconds(ms));
            return Task.FromResult(new ModelReply<string>(Key, "ok"));
        }, Limit, clock, CancellationToken.None);
        if (accepted) Assert.Equal("ok", await attempt);
        else Assert.Equal("TIMEOUT", (await Assert.ThrowsAsync<ValidationError>(() => attempt)).Code);
    }

    [Fact]
    public async Task TimeoutCancelsPendingCallAndRejectsLateSuccess()
    {
        var clock = new ManualTime();
        var pending = new TaskCompletionSource<ModelReply<string>>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken issued = default;
        var attempt = ModelDeadline.RequestAsync(Key, ct => { issued = ct; return pending.Task; }, Limit, clock, CancellationToken.None);
        clock.Advance(Limit - TimeSpan.FromMilliseconds(1));
        Assert.False(attempt.IsCompleted);
        clock.Advance(TimeSpan.FromMilliseconds(1));
        Assert.Equal("TIMEOUT", (await Assert.ThrowsAsync<ValidationError>(() => attempt)).Code);
        Assert.True(issued.IsCancellationRequested);
        pending.SetResult(new(Key, "late"));
        Assert.True(attempt.IsFaulted);
    }
}
