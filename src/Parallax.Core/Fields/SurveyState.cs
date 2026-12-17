using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Parallax.Core.Fields;

/// <summary>Kind is "open" or "closed". Only delivered notices appear in a unit's Known list.</summary>
public sealed record SurveyNotice(string Id, string Recipient, FieldTask Task, string Kind, long Created, long Due);
public sealed record SurveyUnit(string Id, string Team, string Type, string Layer, Cell Position,
    ImmutableArray<SurveyNotice> Known, string Mode, string Reason, string? TargetId, string? NoticeId)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ArenaState? Arena { get; init; }
}
public sealed record SurveyTeam(string Id, int Score, string Policy);
public sealed record SurveyResult(long Tick, string Reason, string? Winner);
public sealed record SurveyState(long Tick, ImmutableArray<SurveyUnit> Units, ImmutableArray<SurveyNotice> Pending,
    ImmutableArray<SurveyTeam> Teams, ImmutableArray<string> Collected, long NextSequence, SurveyResult? Result);
public sealed record SurveyEvent(long Tick, long Sequence, string Reason, string? UnitId = null,
    string? TeamId = null, string? TaskId = null, string? NoticeId = null, string? Before = null,
    string? After = null, int Points = 0);
public sealed record SurveyFrame(SurveyState State, ImmutableArray<SurveyEvent> Events);
public sealed record SurveyPolicy(string TeamId, string Policy, string Reason);
