using System.Collections.Immutable;

namespace Parallax.Core;

public enum Perspective { All, Team, Unit }
public readonly record struct Audience(Perspective Kind, string? Id = null);

// This DTO contains no WorldState, pending notifications or future schedule.
public sealed record Observation(long Tick, int MarkerX, ImmutableArray<UnitView> Units, Scores Scores,
    Outcome? Result, ImmutableArray<BoardEvent> History)
{
    public static Observation Project(WorldState state, IEnumerable<BoardEvent> events, Audience audience)
    {
        bool all = audience.Kind == Perspective.All;
        var visible = all ? state.Units : state.Units.Where(u => audience.Kind switch
        {
            Perspective.Team => u.Self.Team == audience.Id,
            Perspective.Unit => u.Self.Id == audience.Id,
            _ => false
        }).ToImmutableArray();
        if (visible.IsEmpty) throw new ArgumentException("Unknown audience.", nameof(audience));
        // P0 has one individual per team. Only delivered positions are public to that team.
        int x = all ? state.MarkerX : visible[0].Known.X;
        var history = events.Where(e => e.Tick <= state.Tick && (all ||
            e.Reason is "start" or "score" or "time" || visible.Any(u => u.Self.Id == e.UnitId)))
            .Select((e, i) => all ? e : e with { Sequence = i }).ToImmutableArray();
        return new(state.Tick, x, visible, state.Scores, state.Result, history);
    }
}
