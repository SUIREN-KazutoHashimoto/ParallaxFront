using Parallax.Adapters.Planning;
using Parallax.App;

namespace Parallax.Cli;

internal static partial class Program
{
    // Provider selection is an explicit run option. Loading a scenario, mod or recording
    // must never opt a player into billable requests.
    private static readonly string[] PlannerFlags =
    [
        "--place-a", "--place-b", "--phase-a", "--phase-b", "--model-a", "--model-b",
        "--openai-model-a", "--openai-model-b", "--port", "--timeout", "--max-calls", "--max-output-tokens"
    ];

    private static bool HasPlannerOptions(Dictionary<string, string> options) =>
        PlannerFlags.Any(k => k is not ("--port" or "--timeout") && options.ContainsKey(k));

    private static (PlannerRoute[] Routes, int MaxCalls, int MaxOutputTokens) PlannerArguments(
        Dictionary<string, string> options, string teamA = "A", string teamB = "B")
    {
        int timeout = Number(options, "--timeout", 60);
        int port = Number(options, "--port", 11434);
        var routes = new List<PlannerRoute>();
        foreach (var (team, suffix) in new[] { (teamA, "a"), (teamB, "b") })
        {
            string local = "--model-" + suffix, cloud = "--openai-model-" + suffix;
            foreach (var (option, purpose) in new[] { ("--place-", "placement"), ("--phase-", "phase") })
            {
                if (!options.TryGetValue(option + suffix, out var provider)) continue;
                string model = provider switch
                {
                    "ollama" => Required(options, local),
                    "openai" => options.GetValueOrDefault(cloud) ?? "gpt-4.1-mini",
                    _ => throw new ValidationError("USAGE", "Choose ollama or openai for each automated team and task.")
                };
                routes.Add(new(team, purpose, provider, model, port, timeout));
            }
            if ((options.ContainsKey(local) && !routes.Any(r => r.TeamId == team && r.Provider == "ollama")) ||
                (options.ContainsKey(cloud) && !routes.Any(r => r.TeamId == team && r.Provider == "openai")))
                throw new ValidationError("USAGE", "Specify a matching --place or --phase provider for each model.");
        }
        if (routes.Count == 0 || options.ContainsKey("--port") && !routes.Any(r => r.Provider == "ollama"))
            throw new ValidationError("USAGE", "Choose a provider first. --port applies to Ollama only.");
        return (routes.ToArray(), Number(options, "--max-calls", 12), Number(options, "--max-output-tokens", 8192));
    }
}
