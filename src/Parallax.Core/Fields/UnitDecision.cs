namespace Parallax.Core.Fields;

/// <summary>
/// A single reply from the map component for one already-delivered notice.
/// NoticeIndex is local to the recipient's Known array. A negative distance means
/// unreachable, zero means already there. In both cases Next is the current cell.
/// </summary>
public readonly record struct RouteChoice(int NoticeIndex, bool Bonus, int Distance, Cell Next);

/// <summary>
/// Select an action using only a batch of value-type replies and the team's preference.
/// No scenario, map, other units, callback or mutable state crosses this boundary.
/// </summary>
public static class UnitDecision
{
    public static RouteChoice? Decide(scoped ReadOnlySpan<RouteChoice> choices, bool preferBonus)
    {
        RouteChoice? best = null, blocked = null;
        // Delivered entries are in ordinal task ID order. Keep the first choice on ties.
        foreach (var choice in choices)
        {
            if (choice.Distance < 0)
            {
                blocked ??= choice;
                continue;
            }
            if (best is { } prior && (choice.Bonus == prior.Bonus
                    ? choice.Distance >= prior.Distance
                    : choice.Bonus != preferBonus))
                continue;
            best = choice;
        }
        // Preserve the first unreachable notice as the reason for staying put.
        return best ?? blocked;
    }
}
