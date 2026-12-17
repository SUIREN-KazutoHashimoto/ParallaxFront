using System.Collections.Immutable;

namespace Parallax.Core.Fields;

/// <summary>Only seats, team IDs and the public round number are used. No map, health or card information.</summary>
public static class ArenaSchedule
{
    // Index into a committed all-view only. A ready terminal has not submitted its first play.
    // Reconstructing the published bracket also works after a seek to a restored checkpoint.
    public static ImmutableArray<int> Published(int count, IEnumerable<(int Seat, string Team)> committed, long tick)
    {
        if (tick < ArenaReferee.Period) return [];
        int[]? index = null;
        foreach (var (left, right) in Pairs(committed, checked((int)(tick / ArenaReferee.Period))))
        {
            if (right is not int j) continue;
            if (index == null)
            {
                index = new int[count];
                Array.Fill(index, -1);
            }
            (index[left], index[j]) = (j, left);
        }
        return index == null ? [] : [.. index];
    }

    internal static IEnumerable<(int Left, int? Right)> Pairs(IEnumerable<(int Seat, string Team)> seats, int round)
    {
        var teams = seats.GroupBy(s => s.Team, StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => g.Select(s => s.Seat).Order().ToArray()).ToArray();
        int n = teams.Length;
        if (n == 0) yield break;
        int[] left = teams.Select(t => t.Length).ToArray();
        var next = new int[n];
        for (int t = 0; t < n; t++)
        {
            // Rotate both byes and pairings. Equal-sized two-team games visit each opposing seat once per cycle.
            next[t] = ((n == 2 && left[0] == left[1] ? t : 1) * (round - 1)) % left[t];
        }
        int Take(int t)
        {
            left[t]--;
            return teams[t][next[t]++ % teams[t].Length];
        }
        while (true)
        {
            // Pair the two largest remaining groups. Rotate the priority of ties.
            int a = -1, b = -1;
            for (int i = 0; i < n; i++)
            {
                int t = (i + round - 1) % n;
                if (left[t] == 0) continue;
                if (a < 0 || left[t] > left[a]) (a, b) = (t, a);
                else if (b < 0 || left[t] > left[b]) b = t;
            }
            if (a < 0) yield break;
            yield return (Take(a), b < 0 ? null : Take(b));
        }
    }
}
