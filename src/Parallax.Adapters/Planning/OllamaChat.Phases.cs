using Parallax.App.Planning;

namespace Parallax.Adapters.Planning;

public sealed partial class OllamaChat : IPhaseModel
{
    private static readonly object PhaseFormat = new
    {
        type = "object", additionalProperties = false, required = new[] { "choice" },
        properties = new { choice = new { @enum = new[] { "keep", "score", "bonus" } } }
    };

    public async Task<ModelReply<string>> ChooseAsync(RequestKey key, TeamPhaseView input, CancellationToken token)
    {
        const string instruction = "Choose one allowed option for this point-collection game. " +
            "keep retains the current policy, score prefers regular points, and bonus prefers bonus points. " +
            "Return only the requested JSON choice.";
        var data = await ChatAsync(input, PhaseFormat, instruction, token).ConfigureAwait(false);
        return new(key, PlannerJson.Choice(data));
    }
}
