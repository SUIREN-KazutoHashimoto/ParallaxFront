using System.Collections.Immutable;
using Parallax.App.Fields;
using Parallax.Core.Fields;

namespace Parallax.App.Planning;

public sealed record RequestKey(Guid RequestId, long DraftRevision, string TeamId, string Purpose, string? PhaseId);
public sealed record ModelReply<T>(RequestKey Key, T Answer);
public sealed record UnitOptions(string UnitId, ImmutableArray<string> AllowedSlots);
public sealed record PlacementInput(string TeamId, ImmutableArray<UnitOptions> Units);
public sealed record Assignment(string UnitId, string SlotId);
public sealed record PlacementReply(ImmutableArray<Assignment> Assignments);

public interface IPlacementModel
{
    Task<ModelReply<PlacementReply>> PlaceAsync(RequestKey key, PlacementInput input, CancellationToken token);
}

public static class PlacementRules
{
    public static ImmutableArray<PlacementInput> Requests(FieldScenario draft)
    {
        FieldValidator.Validate(draft);
        var automatic = draft.Teams.Where(t => t.Placement == "localLlm").Select(t => t.Id)
            .ToHashSet(StringComparer.Ordinal);
        var fixedCells = draft.Roster.Where(u => u.Fixed || !automatic.Contains(u.Team)).Select(u => u.Position).ToHashSet();
        var types = draft.UnitCatalog.ToDictionary(t => t.Id, StringComparer.Ordinal);
        var requests = ImmutableArray.CreateBuilder<PlacementInput>();
        foreach (var team in automatic.Order(StringComparer.Ordinal))
        {
            var units = draft.Roster.Where(u => u.Team == team && !u.Fixed).OrderBy(u => u.Id, StringComparer.Ordinal).ToArray();
            if (units.Length == 0) continue;
            if (units.Length > 256) throw new ValidationError("SIZE", "A placement request supports up to 256 units.");
            var slots = draft.Slots.Where(p => p.Team == team && !fixedCells.Contains(p.Position))
                .GroupBy(s => s.Layer).ToDictionary(g => g.Key, g => g.Select(s => s.Id).Order(StringComparer.Ordinal).ToImmutableArray());
            foreach (var g in units.GroupBy(u => types[u.Type].Layer))
                if (!slots.TryGetValue(g.Key, out var choices) || g.Count() > choices.Length)
                    throw new ValidationError("CAPACITY", "Not enough free slots for the requested units.");
            requests.Add(new(team, [.. units.Select(u => new UnitOptions(u.Id, slots[types[u.Type].Layer]))]));
        }
        return requests.ToImmutable();
    }

    public static PlacementReply Shape(PlacementReply reply)
    {
        if (reply.Assignments.Length is < 1 or > 256 ||
            reply.Assignments.Any(a => a == null || !FieldValidator.IsId(a.UnitId) || !FieldValidator.IsId(a.SlotId)))
            throw new ValidationError("BAD_SHAPE", "Invalid assignment format.");
        return reply;
    }

    public static ImmutableArray<Assignment> Validate(PlacementInput request, PlacementReply reply)
    {
        var rows = Shape(reply).Assignments;
        var allowed = request.Units.ToDictionary(u => u.UnitId, u => u.AllowedSlots, StringComparer.Ordinal);
        if (rows.Any(a => !allowed.ContainsKey(a.UnitId)))
            throw new ValidationError("UNIT_UNKNOWN", "The reply contains an unrequested unit.");
        if (rows.DistinctBy(a => a.UnitId, StringComparer.Ordinal).Count() != rows.Length)
            throw new ValidationError("UNIT_DUPLICATE", "Repeated unit.");
        if (rows.Length != allowed.Count) throw new ValidationError("UNIT_MISSING", "Incomplete placement.");
        if (rows.Any(a => !allowed[a.UnitId].Contains(a.SlotId, StringComparer.Ordinal)))
            throw new ValidationError("SLOT_DENIED", "Slot not offered to this unit.");
        if (rows.DistinctBy(a => a.SlotId, StringComparer.Ordinal).Count() != rows.Length)
            throw new ValidationError("SLOT_DUPLICATE", "Slot already used.");
        return rows;
    }
}

public static class ModelDeadline
{
    public static async Task<T> RequestAsync<T>(RequestKey key, Func<CancellationToken, Task<ModelReply<T>>> send,
        TimeSpan timeout, TimeProvider clock, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token);
        var start = clock.GetTimestamp();
        try
        {
            var task = send(linked.Token);
            TimeSpan remaining = timeout - clock.GetElapsedTime(start);
            if (remaining <= TimeSpan.Zero) throw new TimeoutException();
            var response = await task.WaitAsync(remaining, clock, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (clock.GetElapsedTime(start) >= timeout) throw new TimeoutException();
            if (response.Key != key) throw new ValidationError("STALE", "This request is no longer current.");
            return response.Answer;
        }
        catch (TimeoutException)
        {
            linked.Cancel();
            throw new ValidationError("TIMEOUT", "Local request timed out.");
        }
        catch (Exception e) when (e is IOException or HttpRequestException || e is OperationCanceledException && !token.IsCancellationRequested)
        { throw new ValidationError("DISCONNECTED", "Local model unavailable."); }
    }
}

/// <summary>One immutable candidate per revision. A retry, edit or cancellation invalidates the active request.</summary>
public sealed class PlacementCoordinator(TimeProvider? clock = null)
{
    private readonly object sync = new();
    private CancellationTokenSource? active;
    private long revision;

    public void Invalidate()
    {
        CancellationTokenSource? prior;
        lock (sync) { revision++; prior = active; active = null; }
        Cancel(prior);
    }

    private static void Cancel(CancellationTokenSource? source)
    {
        try { source?.Cancel(); }
        catch (ObjectDisposedException) { /* Completed concurrently. */ }
    }

    public async Task<FieldContent> ProposeAsync(FieldContent source, IPlacementModel model, TimeSpan timeout,
        CancellationToken token = default)
    {
        using var current = CancellationTokenSource.CreateLinkedTokenSource(token);
        long rev;
        CancellationTokenSource? prior;
        lock (sync) { rev = ++revision; prior = active; active = current; }
        Cancel(prior);
        try
        {
            var slots = source.Draft.Slots.ToDictionary(s => s.Id, s => s.Position, StringComparer.Ordinal);
            var assignments = new Dictionary<string, Cell>(StringComparer.Ordinal);
            foreach (var request in PlacementRules.Requests(source.Draft))
            {
                var key = new RequestKey(Guid.NewGuid(), rev, request.TeamId, "placement", null);
                var reply = await ModelDeadline.RequestAsync(key, ct => model.PlaceAsync(key, request, ct),
                    timeout, clock ?? TimeProvider.System, current.Token).ConfigureAwait(false);
                foreach (var row in PlacementRules.Validate(request, reply)) assignments.Add(row.UnitId, slots[row.SlotId]);
            }
            var candidate = source.Edit(source.Draft with
            {
                Roster = [.. source.Draft.Roster.Select(u => assignments.TryGetValue(u.Id, out var p) ? u with { Position = p } : u)]
            });
            lock (sync)
            {
                if (rev != revision || current.IsCancellationRequested) throw new OperationCanceledException();
                return candidate;
            }
        }
        finally
        {
            lock (sync) if (active == current) active = null;
        }
    }
}
