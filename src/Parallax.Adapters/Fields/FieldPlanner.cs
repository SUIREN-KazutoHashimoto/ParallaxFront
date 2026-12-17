using Parallax.Adapters.Planning;
using Parallax.App;
using Parallax.App.Fields;
using Parallax.App.Planning;
using Parallax.Core.Fields;

namespace Parallax.Adapters.Fields;

/// <summary>One request budget for placement and all scheduled decisions in a single match.</summary>
public sealed class FieldPlanner : IDisposable
{
    public PlannerRouter Router { get; }
    public TimeSpan Timeout { get; }
    public string? ModelId { get; }
    public int OpenAiCalls { get; private set; }
    public int PlannedCalls { get; private set; }
    public int MaxCalls { get; }
    public bool HasPlacement { get; }

    // "localLlm" is the v1 scenario's model-controlled input lane. A file can only
    // select that lane. Cloud access requires a separate, explicit runtime route.
    public static FieldScenario Configure(FieldScenario draft, PlannerRoute[] routes,
        IEnumerable<int> times, IEnumerable<string> manualPhaseTeams)
    {
        var manual = manualPhaseTeams.ToHashSet(StringComparer.Ordinal);
        var teams = draft.Teams.Select(t => t.Id).ToHashSet(StringComparer.Ordinal);
        if (!manual.IsSubsetOf(teams) || routes.Any(r => !teams.Contains(r.TeamId) ||
            r.Purpose == "phase" && manual.Contains(r.TeamId)))
            throw new ValidationError("ROUTE", "Choose one controller per team and task.");
        bool Automatic(string id, string purpose) => routes.Any(r => r.TeamId == id && r.Purpose == purpose);
        return FieldValidator.Validate(draft with
        {
            PhaseTimesSeconds = [.. times],
            Teams = [.. draft.Teams.Select(t => t with
            {
                Placement = Automatic(t.Id, "placement") ? "localLlm" : "manual",
                Phase = Automatic(t.Id, "phase") ? "localLlm" : manual.Contains(t.Id) ? "manual" : "keep"
            })]
        });
    }

    public static PlannerRoute[] LocalRoutes(FieldScenario draft, LocalSettings settings)
    {
        var routes = new List<PlannerRoute>();
        foreach (var team in draft.Teams)
        {
            PlannerRoute Local(string purpose) => new(team.Id, purpose, "ollama", settings.Model, settings.Port, settings.Seconds);
            if (team.Placement == "localLlm") routes.Add(Local("placement"));
            if (team.Phase == "localLlm") routes.Add(Local("phase"));
        }
        return routes.ToArray();
    }

    public FieldPlanner(FieldScenario draft, PlannerRoute[] routes, int maxCalls, int maxOutputTokens,
        bool placementOnly = false, Func<string?>? apiKey = null, HttpMessageHandler? transport = null)
    {
        var requested = PlacementRules.Requests(draft);
        HasPlacement = !requested.IsEmpty;
        if (requested.Length > maxCalls)
            throw new ValidationError("CALL_LIMIT", "Automated placement exceeds the request limit.");
        int phases = placementOnly ? 0 : draft.PhaseTimesSeconds.Count(t => t < draft.TimeLimitSeconds);
        var active = new List<PlannerRoute>();
        foreach (var team in draft.Teams)
        {
            void Add(string purpose, int count)
            {
                var route = routes.FirstOrDefault(r => r.TeamId == team.Id && r.Purpose == purpose)
                    ?? throw new ValidationError("ROUTE", "A scheduled team has no controller.");
                active.Add(route);
                PlannedCalls += count;
                if (route.Provider == "openai") OpenAiCalls += count;
            }
            if (requested.Any(p => p.TeamId == team.Id)) Add("placement", 1);
            if (phases > 0 && team.Phase == "localLlm") Add("phase", phases);
        }
        MaxCalls = maxCalls;
        var ids = active.Select(r => r.ModelId).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        ModelId = ids.Length switch { 0 => null, 1 => ids[0], _ => JsonData.Digest(JsonData.Write(ids)) };
        // The router enforces each configured deadline. Let cancellation and accounting
        // finish before the outer coordinator's watchdog can discard a response.
        Timeout = TimeSpan.FromSeconds(active.Select(r => r.Seconds).DefaultIfEmpty(0).Max() + 1);
        Router = new PlannerRouter(routes, maxCalls, maxOutputTokens, apiKey, transport);
    }

    public void RecordCalls(FieldSession session)
    {
        foreach (var u in Router.Usage)
            session.RecordModelCall(new(u.TeamId, u.Purpose, u.Provider, u.ModelId, u.Tick,
                u.Reason, u.InputTokens, u.OutputTokens, u.Sent));
    }

    public void Dispose() => Router.Dispose();
}
