using System.Collections.Immutable;

namespace Parallax.Core;

public enum Layer { Ground, Air }
public enum Motion { Ready, Move, Hold, Boundary }

public readonly record struct Board(int MaxX, int MaxZ, int GroundMaxX, int AirY)
{
    public bool Contains(Layer layer, int x, int y, int z) =>
        x >= 0 && z >= 0 && z <= MaxZ && layer switch
        {
            Layer.Ground => y == 0 && x <= GroundMaxX,
            Layer.Air => y == AirY && x <= MaxX,
            _ => false
        };
}

public sealed record Piece(string Id, string Team, Layer Layer, int X, int Y, int Z);
public sealed record Delivery(long Due, string Recipient, long Created, int X);
public sealed record ScenarioSnapshot(string Id, Board Board, int Lane, int InitialX, long ChangeAt,
    int NewX, ImmutableArray<Delivery> Schedule, ImmutableArray<Piece> Units, long Limit, int Seed);
public readonly record struct Belief(int X, long Created, long Received);
public sealed record UnitView(Piece Self, Belief Known, Motion Mode);
public readonly record struct Scores(int A, int B);
public sealed record Outcome(long Tick, string Reason, string? Winner, Scores Scores);

public sealed record WorldState(long Tick, int MarkerX, ImmutableArray<UnitView> Units,
    ImmutableArray<Delivery> Pending, Scores Scores, Outcome? Result);
public sealed record BoardEvent(long Tick, int Sequence, string? UnitId, string Reason,
    string? Before = null, string? After = null, long? NotificationTick = null);
public sealed record CommittedFrame(WorldState State, ImmutableArray<BoardEvent> Events);

/// <summary>Only the individual's own state and delivered information can affect this decision.</summary>
public static class MarkerRule
{
    public static int Decide(UnitView unit) => Math.Sign(unit.Known.X - unit.Self.X);
}

public static class MarkerBoard
{
    public const int TickHz = 10;
    public const string RuleId = "marker-v1";

    public static CommittedFrame Initial(ScenarioSnapshot scenario)
    {
        var known = new Belief(scenario.InitialX, 0, 0);
        var units = scenario.Units.Select(p => new UnitView(p, known, Motion.Ready)).ToImmutableArray();
        return new(new(0, scenario.InitialX, units, [], default, null),
            [new(0, 0, null, "start")]);
    }

    public static CommittedFrame Step(ScenarioSnapshot scenario, WorldState before)
    {
        if (before.Result != null)
            throw new InvalidOperationException("Match already finished.");

        long tick = before.Tick + 1;
        var events = ImmutableArray.CreateBuilder<BoardEvent>();
        int marker = before.MarkerX;
        var pending = before.Pending;
        if (tick == scenario.ChangeAt)
        {
            marker = scenario.NewX;
            pending = scenario.Schedule;
            events.Add(new(tick, events.Count, null, "marker", before.MarkerX.ToString(), marker.ToString(), tick));
        }

        // The compiled schedule is ordered by delivery time, then recipient, then creation tick.
        var units = before.Units.ToBuilder();
        int delivered = 0;
        foreach (var notice in pending)
        {
            if (notice.Due != tick) break;
            int index = units.IndexOf(units.Single(u => u.Self.Id == notice.Recipient));
            var unit = units[index];
            units[index] = unit with { Known = new(notice.X, notice.Created, tick) };
            events.Add(new(tick, events.Count, notice.Recipient, "received",
                unit.Known.X.ToString(), notice.X.ToString(), notice.Created));
            delivered++;
        }
        pending = pending.RemoveRange(0, delivered);

        // No decision can see another unit's position from the next frame.
        var intents = units.Select(MarkerRule.Decide).ToArray();
        for (int i = 0; i < units.Count; i++)
        {
            var unit = units[i];
            var self = unit.Self;
            int next = self.X + intents[i];
            var mode = intents[i] == 0 ? Motion.Hold :
                scenario.Board.Contains(self.Layer, next, self.Y, self.Z) ? Motion.Move : Motion.Boundary;
            if (mode != unit.Mode)
            {
                string reason = mode switch
                {
                    Motion.Move => "toward-known",
                    Motion.Hold => "at-known",
                    _ => "boundary"
                };
                events.Add(new(tick, events.Count, self.Id, reason,
                    ModeName(unit.Mode), ModeName(mode), unit.Known.Created));
            }
            units[i] = unit with { Mode = mode, Self = mode == Motion.Move ? self with { X = next } : self };
        }

        var scores = before.Scores;
        foreach (var unit in units)
        {
            var self = unit.Self;
            if (self.X != marker || self.Z != scenario.Lane) continue;
            scores = self.Team == "A" ? scores with { A = scores.A + 1 } : scores with { B = scores.B + 1 };
            events.Add(new(tick, events.Count, self.Id, "point", After: self.Team));
        }
        string? end = Math.Max(scores.A, scores.B) >= 1 ? "score" : tick >= scenario.Limit ? "time" : null;
        Outcome? result = null;
        if (end != null)
        {
            string? winner = scores.A == scores.B ? null : scores.A > scores.B ? "A" : "B";
            result = new(tick, end, winner, scores);
            events.Add(new(tick, events.Count, null, end, After: winner));
        }
        return new(new(tick, marker, units.ToImmutable(), pending, scores, result), events.ToImmutable());
    }

    public static string ModeName(Motion motion) => motion switch
    {
        Motion.Ready => "ready", Motion.Move => "move", Motion.Hold => "hold", Motion.Boundary => "boundary",
        _ => throw new ArgumentOutOfRangeException(nameof(motion))
    };
}
