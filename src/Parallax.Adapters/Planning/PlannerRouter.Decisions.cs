using Parallax.App;
using Parallax.App.Planning;

namespace Parallax.Adapters.Planning;

public sealed partial class PlannerRouter
{
    private sealed record SlotsReply(int[] Slots);
    private sealed record ChoicesReply(int[] Choices);

    private static object ArraySchema(string name, int count) => new
    {
        type = "object", additionalProperties = false, required = new[] { name },
        properties = new Dictionary<string, object>
        {
            [name] = new { type = "array", minItems = count, maxItems = count, items = new { type = "integer" } }
        }
    };

    private static void Check(RequestKey key, string teamId, string purpose)
    {
        if (key.TeamId != teamId || key.Purpose != purpose)
            throw new ValidationError("STALE", "Decision route differs from the frozen request.");
    }

    public Task<ModelReply<PlacementReply>> PlaceAsync(RequestKey key, PlacementInput input, CancellationToken token)
    {
        Check(key, input.TeamId, "placement");
        if (input.Units.IsDefaultOrEmpty || input.Units.Length > 256 ||
            input.Units.Any(u => u.AllowedSlots.IsDefaultOrEmpty))
            throw new ValidationError("SIZE", "Expected up to 256 pieces with legal slots.");

        ModelReply<PlacementReply> Accepted(PlacementReply candidate)
        {
            PlacementRules.Validate(input, candidate);
            return new(key, candidate);
        }

        async Task<ModelReply<PlacementReply>> Cloud(Send send)
        {
            // Slot aliases live for just this request. Identical option sets share an index.
            var slots = input.Units.SelectMany(u => u.AllowedSlots).Distinct(StringComparer.Ordinal).ToArray();
            var ids = slots.Select((id, index) => (id, index)).ToDictionary(x => x.id, x => x.index, StringComparer.Ordinal);
            List<int[]> groups = [];
            var units = new int[input.Units.Length];
            for (int i = 0; i < units.Length; i++)
            {
                var options = input.Units[i].AllowedSlots.Select(s => ids[s]).ToArray();
                int group = groups.FindIndex(g => g.AsSpan().SequenceEqual(options));
                if (group < 0) { group = groups.Count; groups.Add(options); }
                units[i] = group;
            }
            const string prompt = "Assign each game piece a unique slot. For each index i in units, return one " +
                "unused integer from groups[units[i]]. Keep the same order. All indices are zero based.";
            var reply = JsonData.Read<SlotsReply>(await send(prompt, new { units, groups },
                ArraySchema("slots", units.Length)).ConfigureAwait(false));
            if (reply.Slots.Length != units.Length || reply.Slots.Any(s => (uint)s >= slots.Length))
                throw new ValidationError("BAD_SHAPE", "Invalid slot list.");
            return Accepted(new([.. reply.Slots.Select((slot, i) => new Assignment(input.Units[i].UnitId, slots[slot]))]));
        }

        return Decide(input.TeamId, "placement", async (chat, ct) =>
            Accepted((await chat.PlaceAsync(key, input, ct).ConfigureAwait(false)).Answer), Cloud, token);
    }

    public Task<ModelReply<string>> ChooseAsync(RequestKey key, TeamPhaseView input, CancellationToken token)
    {
        Check(key, input.TeamId, "phase");
        if (input.AllowedChoices.IsDefaultOrEmpty ||
            input.AllowedChoices.Any(c => c is not ("keep" or "score" or "bonus")) ||
            input.Policy is not ("keep" or "score" or "bonus"))
            throw new ValidationError("BAD_SHAPE", "Unknown points policy.");

        ModelReply<string> Accepted(string answer) =>
            input.AllowedChoices.Contains(answer, StringComparer.Ordinal) ? new(key, answer) :
                throw new ValidationError("BAD_SHAPE", "Choice is unavailable.");

        async Task<ModelReply<string>> Cloud(Send send)
        {
            const string prompt = "Choose one allowed option in a point-collection game. keep retains the current " +
                "policy, score prefers regular points and bonus prefers bonus points.";
            var view = new
            {
                input.Tick, input.Score, input.Policy, input.AllowedChoices,
                publicTasks = input.PublicTasks.Where(t => t is "collect" or "bonus").Distinct().ToArray()
            };
            var schema = new
            {
                type = "object", additionalProperties = false, required = new[] { "choice" },
                properties = new { choice = new { type = "string", @enum = input.AllowedChoices } }
            };
            return Accepted(PlannerJson.Choice(await send(prompt, view, schema).ConfigureAwait(false)));
        }

        return Decide(input.TeamId, "phase", async (chat, ct) =>
            Accepted((await chat.ChooseAsync(key, input, ct).ConfigureAwait(false)).Answer), Cloud, token, input.Tick);
    }

    /// <summary>Operation decisions only receive a frozen, fixed-size projection of game counters.</summary>
    public Task<int[]> SelectAsync(string teamId, string purpose, int[] facts, int[] choiceCounts, CancellationToken token)
    {
        var counts = (int[])choiceCounts.Clone();
        var snapshot = (int[])facts.Clone();
        bool placement = purpose == "placement";
        if (purpose is not ("placement" or "phase") ||
            snapshot.Length != (placement ? 5 : 7) || snapshot[0] is < 0 or > 1 ||
            snapshot.Any(n => n < 0) || counts.Length != (placement ? 4 : 1) ||
            counts.Any(n => n is < 1 or > 3))
            throw new ValidationError("BAD_SHAPE", "Invalid game decision projection.");
        string prompt = (placement
            ? "Choose initial ordering for four groups of game pieces. The counters are own side and four " +
              "group sizes. 0 keeps order, 1 reverses order, 2 rotates halfway."
            : "Choose one game policy. Counters are own side, time in tenths of seconds, game stage " +
              "(0 advance, 1 contest, 2 return), own active, disabled and returned counts, prior policy. " +
              "0 keeps the policy, 1 selects normal play, 2 prioritizes assistance.") +
            " Return one integer per choiceCounts element in order. Each must be >= 0 and less than that element.";
        var input = new { facts = snapshot, choiceCounts = counts };
        var schema = ArraySchema("choices", counts.Length);

        int[] Accepted(byte[] data)
        {
            var result = JsonData.Read<ChoicesReply>(data).Choices;
            if (result.Length != counts.Length || result.Where((n, i) => (uint)n >= counts[i]).Any())
                throw new ValidationError("BAD_SHAPE", "Choice is outside the permitted set.");
            return result;
        }

        return Decide(teamId, purpose,
            async (chat, ct) => Accepted(await chat.ChatAsync(input, schema, prompt, ct).ConfigureAwait(false)),
            async send => Accepted(await send(prompt, input, schema).ConfigureAwait(false)), token, placement ? 0 : snapshot[1]);
    }
}
