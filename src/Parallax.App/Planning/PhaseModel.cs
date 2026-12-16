using System.Collections.Immutable;

namespace Parallax.App.Planning;

public sealed record TeamPhaseView(string TeamId, long Tick, int Score, string Policy,
    ImmutableArray<string> AllowedChoices, ImmutableArray<string> PublicTasks);
public sealed record PhaseAnswer(string Choice, string Reason);

public interface IPhaseModel
{
    Task<ModelReply<string>> ChooseAsync(RequestKey key, TeamPhaseView input, CancellationToken token);
}

public static class PhaseModel
{
    /// <summary>One response for one frozen team view. Waiting never advances the simulation clock.</summary>
    public static async Task<PhaseAnswer> RequestAsync(IPhaseModel model, TeamPhaseView view, string phaseId,
        TimeSpan timeout, CancellationToken token = default, TimeProvider? clock = null)
    {
        token.ThrowIfCancellationRequested();
        if (timeout <= TimeSpan.Zero) return new("keep", "timeout");
        if (view.AllowedChoices.IsDefaultOrEmpty || view.AllowedChoices.Any(c => c is not ("keep" or "score" or "bonus")))
            return new("keep", "invalid");

        var key = new RequestKey(Guid.NewGuid(), view.Tick, view.TeamId, "phase", phaseId);
        clock ??= TimeProvider.System;
        long start = clock.GetTimestamp();
        try
        {
            var choice = await ModelDeadline.RequestAsync(key, ct => model.ChooseAsync(key, view, ct),
                timeout, clock, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (clock.GetElapsedTime(start) >= timeout) return new("keep", "timeout");
            return view.AllowedChoices.Contains(choice, StringComparer.Ordinal)
                ? new(choice, "ok") : new("keep", "invalid");
        }
        catch (ValidationError error)
        {
            token.ThrowIfCancellationRequested();
            var remaining = timeout - clock.GetElapsedTime(start);
            if (error.Code == "TIMEOUT" || remaining <= TimeSpan.Zero) return new("keep", "timeout");
            if (error.Code == "STALE") return new("keep", "stale");
            if (error.Code is not ("DISCONNECTED" or "HTTP")) return new("keep", "invalid");

            // A lost connection keeps the phase open until its original deadline. Use the
            // provider's timer directly: Task.Delay truncates sub-millisecond balances to zero.
            while (remaining > TimeSpan.Zero)
            {
                var signal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                using var timer = clock.CreateTimer(static state => ((TaskCompletionSource)state!).TrySetResult(),
                    signal, remaining, Timeout.InfiniteTimeSpan);
                await signal.Task.WaitAsync(token).ConfigureAwait(false);
                remaining = timeout - clock.GetElapsedTime(start);
            }
            token.ThrowIfCancellationRequested();
            return new("keep", "disconnected");
        }
    }
}
