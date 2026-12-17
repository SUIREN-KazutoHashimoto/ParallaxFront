namespace Parallax.App.Fields;

/// <summary>Audit metadata only. No routes, raw replies or credentials are restored during playback.</summary>
public sealed record FieldModelCall(string TeamId, string Purpose, string Provider, string ModelId, long Tick,
    string Reason, int InputTokens, int OutputTokens, bool Sent);

public sealed partial class FieldSession
{
    private readonly List<FieldModelCall> modelCalls = [];
    private readonly HashSet<(long Tick, string Team)> modelCallKeys = [];
    public IReadOnlyList<FieldModelCall> ModelCalls => modelCalls.AsReadOnly();

    // The desktop records each reply immediately. Unattended matches import the same metadata on completion.
    public void RecordModelCall(FieldModelCall call)
    {
        if (IsReplay || call == null || call.Provider is not ("openai" or "ollama") ||
            call.ModelId is not { Length: 64 } || !call.ModelId.All(char.IsAsciiHexDigitLower) ||
            call.Reason is not ("ok" or "timeout" or "disconnected" or "limit" or "key" or "auth" or "rate" or
                "refusal" or "http" or "invalid" or "stale" or "cancelled") ||
            call.InputTokens < 0 || call.OutputTokens < 0 ||
            !call.Sent && (call.InputTokens != 0 || call.OutputTokens != 0 || call.Reason == "ok"))
            throw new ValidationError("MODEL_CALL", "Invalid model usage metadata.");

        var team = Scenario.Teams.FirstOrDefault(t => t.Id == call.TeamId);
        bool expected = team != null && call.Purpose switch
        {
            "placement" => call.Tick == 0,
            "phase" => call.Tick > 0 && call.Tick <= Tick && (Result == null || call.Tick < Tick) &&
                originalTimes.Contains(call.Tick) && SourceAt(team, call.Tick) == "localLlm",
            _ => false
        };
        if (!expected || !modelCallKeys.Add((call.Tick, call.TeamId)))
            throw new ValidationError("MODEL_CALL", "Unexpected team, phase or duplicate model usage.");
        modelCalls.Add(call);
    }
}
