using Entry = Parallax.Core.Operations.Entry;
using Parallax.Core.Operations;
using ValidationError = Parallax.App.ValidationError;

namespace Parallax.Adapters.Planning;

/// <summary>
/// An opt-in, single-match decision session. Only this layer projects the permitted inputs.
/// Replays apply recorded directives and never construct a planner.
/// </summary>
public sealed class OperationPlanner : IDisposable
{
    private readonly PlannerRouter router;
    private readonly PlannerRoute[] routes;
    private readonly int[] phases;
    private readonly int callLimit;
    private Operation? active;
    private int next;
    private int busy;
    private volatile bool disposed;

    public IReadOnlyList<PlannerUsage> Usage => router.Usage;
    public int Calls => router.Calls;

    public OperationPlanner(IEnumerable<PlannerRoute> routes, IEnumerable<int> timesSeconds,
        int maxCalls = 12, int maxOutputTokens = 8192, Func<string?>? apiKey = null,
        HttpMessageHandler? transport = null)
    {
        this.routes = routes.OrderBy(r => r.TeamId, StringComparer.Ordinal).ToArray();
        if (this.routes.Any(r => r.TeamId is not ("A" or "B")))
            throw new ValidationError("TEAM", "An operation has teams A and B.");
        int[] seconds = timesSeconds.ToArray();
        if (seconds.Length > 3600 || seconds.Any(t => t is < 1 or > 3600)
            || !seconds.SequenceEqual(seconds.Distinct().Order()))
            throw new ValidationError("SCHEDULE", "Specify distinct increasing whole seconds.");
        phases = this.routes.Any(r => r.Purpose == "phase") ? seconds.Select(t => t * 10).ToArray() : [];
        callLimit = maxCalls;
        router = new(this.routes, maxCalls, maxOutputTokens, apiKey, transport);
    }

    private static int Team(PlannerRoute route) => route.TeamId == "A" ? 0 : 1;

    private static int Group(Kind kind) => Catalog.Bodies[(int)kind].Domain switch
    {
        Domain.Ground => kind == Kind.Infantry ? 0 : 1,
        Domain.Air => 2,
        _ => 3
    };

    // A layout only permutes this team's occupied slots of one compatible layer.
    // Candidates cannot reveal another team's cells, even through their number.
    private sealed class Layout
    {
        private readonly int[][][] groups;
        public int[] Facts { get; }
        public int[] Counts { get; }

        public Layout(Scenario scenario, int team)
        {
            var own = Enumerable.Range(0, scenario.Roster.Length)
                .Where(i => scenario.Roster[i].Team == team).ToArray();
            groups = Enumerable.Range(0, 4).Select(group =>
                own.Where(i => Group(scenario.Roster[i].Kind) == group)
                    // Wide cargo aircraft keep their reserved wing clearance on the v3 apron.
                    .GroupBy(i => (Catalog.Bodies[(int)scenario.Roster[i].Kind].Domain,
                        scenario.Ruleset == "operation-v3" && scenario.Roster[i].Kind == Kind.Cargo))
                    .Select(layer => layer.ToArray()).ToArray()).ToArray();
            Facts = [team, .. groups.Select(group => group.Sum(layer => layer.Length))];
            Counts = groups.Select(group => group.Any(layer => layer.Length >= 3) ? 3
                : group.Any(layer => layer.Length == 2) ? 2 : 1).ToArray();
        }

        public void Apply(Scenario source, Entry[] draft, int[] choices)
        {
            for (int g = 0; g < groups.Length; ++g)
            {
                if (choices[g] == 0) continue;
                foreach (var layer in groups[g])
                for (int i = 0; i < layer.Length; ++i)
                {
                    int j = choices[g] == 1 ? layer.Length - 1 - i : (i + layer.Length / 2) % layer.Length;
                    Entry slot = source.Roster[layer[j]];
                    draft[layer[i]] = source.Roster[layer[i]] with { X = slot.X, Z = slot.Z };
                }
            }
        }
    }

    internal static bool ValidLayout(Scenario scenario, int team, string choice)
    {
        if (choice is not { Length: 7 } || team is not (0 or 1)) return false;
        string[] parts = choice.Split(',');
        int[] counts = new Layout(scenario, team).Counts;
        for (int i = 0; i < counts.Length; ++i)
            if (parts.Length != 4 || parts[i].Length != 1 ||
                parts[i][0] < '0' || parts[i][0] >= '0' + counts[i]) return false;
        return true;
    }

    private PlannerEntry Decision(int tick, PlannerRoute route, string choice)
    {
        // Requests are serialized. No credentials, free text, or raw responses enter the journal.
        var u = router.LastUsage;
        if (u == null || u.TeamId != route.TeamId || u.Purpose != route.Purpose)
            throw new ValidationError("STALE", "The decision receipt does not match its team.");
        return new(tick, Team(route), route.Purpose, u.Provider, u.ModelId, u.Reason, choice,
            u.InputTokens, u.OutputTokens);
    }

    public async Task<Operation> StartAsync(Scenario source, CancellationToken token = default)
    {
        Enter();
        try
        {
            if (active != null) throw new ValidationError("STALE", "This planner is already bound to a match.");
            if (source.Ruleset is not ("operation-v2" or "operation-v3"))
                throw new ValidationError("RULESET", "Planning requires operation-v2 or operation-v3.");
            Formation.Validate(source);
            if (phases.Length > 0 && phases[^1] > source.Seconds * 10)
                throw new ValidationError("SCHEDULE", "A phase exceeds the game duration.");
            if (routes.Count(r => r.Purpose == "placement") > callLimit - Calls)
                throw new ValidationError("CALL_LIMIT", "The remaining request budget cannot cover every placement.");
            token.ThrowIfCancellationRequested();
            Entry[] draft = [.. source.Roster];
            var history = new List<PlannerEntry>();
            foreach (var route in routes.Where(r => r.Purpose == "placement"))
            {
                var layout = new Layout(source, Team(route));
                int[] choices = await router.SelectAsync(route.TeamId, route.Purpose,
                    layout.Facts, layout.Counts, token);
                token.ThrowIfCancellationRequested();
                layout.Apply(source, draft, choices);
                history.Add(Decision(0, route, string.Join(',', choices)));
            }
            token.ThrowIfCancellationRequested();
            ObjectDisposedException.ThrowIf(disposed, this);
            // Construction validates the complete result. Nothing in the source draft was changed.
            var game = new Operation(source with { Roster = draft });
            foreach (var entry in history) game.RecordPlan(entry);
            active = game;
            return game;
        }
        finally { Volatile.Write(ref busy, 0); }
    }

    /// <summary>Stop real-time playback exactly at the next outstanding decision, including fast-forward.</summary>
    public int Clip(Operation game, int requestedEndTick)
    {
        if (disposed || active != game || game.Winner >= 0 || next == phases.Length)
            return requestedEndTick;
        // A manual forward seek may have skipped a decision. Never ask retroactively.
        while (next < phases.Length && phases[next] < game.Tick) ++next;
        return next == phases.Length ? requestedEndTick : Math.Min(requestedEndTick, phases[next]);
    }

    public bool Due(Operation game) => !disposed && active == game && game.Winner < 0 &&
        next < phases.Length && game.Tick == phases[next];

    private static int[] Freeze(Operation game, int team)
    {
        OpView view = game.View(team);
        bool support = game.Directives.LastOrDefault(d => d.Team == team && d.Tick <= view.Tick)?.Support == true;
        var (active, disabled, home) = game.ReceivedCounts(team);
        return [team, view.Tick, (int)view.Phase, active, disabled, home, support ? 2 : 1];
    }

    /// <summary>Freeze both projections before the first call. Commit the entire batch on the caller's context.</summary>
    public async Task DecideAsync(Operation game, CancellationToken token = default)
    {
        Enter();
        try
        {
            if (!Due(game)) throw new ValidationError("STALE", "No scheduled decision at this tick.");
            int tick = game.Tick, revision = game.Directives.Count;
            var questions = routes.Where(r => r.Purpose == "phase")
                .Select(route => (route, facts: Freeze(game, Team(route)))).ToArray();
            var batch = new List<PlannerEntry>();
            foreach (var (route, facts) in questions)
            {
                token.ThrowIfCancellationRequested();
                string choice = "keep";
                try
                {
                    int[] reply = await router.SelectAsync(route.TeamId, route.Purpose, facts, [3], token);
                    choice = reply[0] switch { 1 => "normal", 2 => "support", _ => "keep" };
                }
                catch (ValidationError) { /* A failed phase keeps the previous policy. The router records why. */ }
                batch.Add(Decision(tick, route, choice));
            }

            token.ThrowIfCancellationRequested();
            if (!Due(game) || game.Tick != tick || game.Directives.Count != revision)
                throw new ValidationError("STALE", "The match changed before the decision could be applied.");
            foreach (var entry in batch)
            {
                if (entry.Choice != "keep") game.SetPolicy(entry.Team, entry.Choice == "support");
                game.RecordPlan(entry);
            }
            ++next;
        }
        finally { Volatile.Write(ref busy, 0); }
    }

    private void Enter()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (Interlocked.CompareExchange(ref busy, 1, 0) != 0)
            throw new ValidationError("STALE", "A decision is still pending.");
    }

    public void Dispose()
    {
        disposed = true;
        router.Dispose();
    }
}
