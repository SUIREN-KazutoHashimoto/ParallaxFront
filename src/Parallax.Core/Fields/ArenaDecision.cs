namespace Parallax.Core.Fields;

/// <summary>The terminal's private receipt. It has no peer ID, world coordinates or opponent state.</summary>
public sealed record ArenaState(int Hp, int Energy, int Plays = 0, int LastCard = 0,
    string Outcome = "ready", int Change = 0, int Knockouts = 0, int Points = 0, int Falls = 0,
    string Choice = "idle")
{
    public static ArenaState Start(ArenaProfile profile) => new(profile.MaxHp, profile.MaxEnergy);
}

/// <summary>The entire choice interface. No match, team policy, other terminal or service reaches this code.</summary>
public static class ArenaDecision
{
    public const int Idle = 0, Light = 1, Wave = 2, Leaf = 3, Recover = 4;
    public static int Cost(int card) => card switch { Light => 4, Wave => 3, Leaf => 2, _ => 0 };

    public static int Choose(ArenaProfile profile, ArenaState own) => Explain(profile, own).Card;

    public static (int Card, string Reason) Explain(ArenaProfile profile, ArenaState own)
    {
        if (own.Hp == 0) return (Idle, "reset");
        if (own.Energy < 2) return (Recover, "empty");
        if (profile.Technique == 5 && own.Energy <= 2) return (Recover, "save");
        if (profile.Technique == 6 && own.Hp * 100 <= profile.MaxHp * 35 && own.LastCard != Recover)
            return (Recover, "heal");
        string reason = profile.Technique == 0 ? "first" : "cycle";
        int n = profile.Cycle.Length;
        int i = own.Plays % n;
        int Card(int offset) => profile.Cycle[offset % n] switch { '光' => Light, '波' => Wave, _ => Leaf };
        int selected = profile.Technique switch
        {
            0 => Card(0), // Built-in fallback repeats the first card until a chip is installed.
            2 => Card(n - 1 - i),
            3 => Card(2 * i),
            4 => Card(own.Plays / 2),
            9 => Card(n - 1 - Math.Abs(own.Plays % (2 * n - 2) - n + 1)),
            _ => Card(i)
        };
        if (profile.Technique is 7 or 8)
        {
            for (int k = 0; k < n; k++)
            {
                int candidate = Card(i + k);
                if (profile.Technique == 7 ? Cost(candidate) <= own.Energy : candidate != own.LastCard)
                {
                    if (k > 0) reason = profile.Technique == 7 ? "cheap" : "change";
                    selected = candidate;
                    break;
                }
            }
        }
        if (profile.Technique == 10 && own.Energy == profile.MaxEnergy)
            for (int k = 0; k < n; k++)
                if (Cost(Card(k)) > Cost(selected)) { selected = Card(k); reason = "full"; }
        return Cost(selected) <= own.Energy ? (selected, reason) : (Recover, "empty");
    }
}
