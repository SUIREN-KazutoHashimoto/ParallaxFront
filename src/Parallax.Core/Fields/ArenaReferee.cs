using static Parallax.Core.Fields.ArenaDecision;

namespace Parallax.Core.Fields;

/// <summary>A submitted play. The referee can read two commitments. Neither participant can.</summary>
public readonly record struct ArenaPlay
{
    public ArenaProfile Profile { get; }
    public ArenaState Own { get; }
    public int Card { get; }
    public string Choice { get; }
    private ArenaPlay(ArenaProfile profile, ArenaState own)
    {
        Profile = profile;
        Own = own;
        (Card, Choice) = Explain(profile, own);
    }
    public static ArenaPlay Submit(ArenaProfile profile, ArenaState own) => new(profile, own);
}

/// <summary>Referee for a virtual card contest. Cards, health and points are entirely separate from map movement.</summary>
public static class ArenaReferee
{
    public const int Period = FieldScenario.TickHz * 3;
    public const int Award = 3;

    private static bool Beats(int a, int b) => (a, b) is (Light, Leaf) or (Leaf, Wave) or (Wave, Light);

    private static int Strength(ArenaPlay p, int otherCard)
    {
        if (p.Card == Recover) return 0;
        int bonus = p.Profile.Charm switch
        {
            1 or 2 or 3 when p.Profile.Charm == p.Card => 4,
            4 when p.Own.LastCard == p.Card => 5,
            5 when p.Own.LastCard is Light or Wave or Leaf && p.Own.LastCard != p.Card => 2,
            6 when p.Own.Energy == p.Profile.MaxEnergy => 5,
            7 when p.Own.Hp * 2 <= p.Profile.MaxHp => 4,
            8 when p.Own.LastCard == Recover => 5,
            9 when p.Own.Plays % 3 == 2 => 5,
            10 when p.Card == otherCard => 4,
            _ => 0
        };
        int affinity = Beats(p.Card, otherCard) ? 8 : Beats(otherCard, p.Card) ? -7 : 0;
        return p.Profile.Power + (p.Card == Light ? 3 : p.Card == Wave ? 1 : 0) + bonus + affinity;
    }

    private static int Remaining(ArenaPlay p, ArenaPlay other)
    {
        int loss = other.Card == Recover ? 0 : Math.Max(2, Strength(other, p.Card) - p.Profile.Guard);
        int regain = p.Card == Recover ? p.Profile.Healing : 0;
        return Math.Clamp(p.Own.Hp + regain - loss, 0, p.Profile.MaxHp);
    }

    private static ArenaState Receipt(ArenaPlay p, ArenaPlay other, int hp, int otherHp)
    {
        bool rest = p.Card == Recover;
        int energy = rest ? p.Profile.MaxEnergy : Math.Min(p.Profile.MaxEnergy,
            p.Own.Energy - Cost(p.Card) + p.Profile.Regen);
        string outcome = (hp, otherHp) switch
        {
            (0, 0) => "double", (0, _) => "down", (_, 0) => "ko", _ when rest => "recover",
            _ when Beats(p.Card, other.Card) => "win", _ when Beats(other.Card, p.Card) => "lose",
            _ when other.Card == Recover => "play", _ => "draw"
        };
        return p.Own with
        {
            Hp = hp, Energy = energy, Plays = p.Own.Plays + (rest ? 0 : 1),
            LastCard = p.Card, Choice = p.Choice, Outcome = outcome, Change = hp - p.Own.Hp,
            Knockouts = p.Own.Knockouts + (otherHp == 0 ? 1 : 0),
            Points = p.Own.Points + (otherHp == 0 ? Award : 0), Falls = p.Own.Falls + (hp == 0 ? 1 : 0)
        };
    }

    public static ArenaState Wait(ArenaPlay p) => p.Card == Idle
        ? p.Own with { Hp = p.Profile.MaxHp, Energy = p.Profile.MaxEnergy,
            LastCard = Idle, Choice = "reset", Outcome = "return", Change = p.Profile.MaxHp }
        : p.Own with { LastCard = Idle, Choice = "idle", Outcome = "bye", Change = 0 };

    public static (ArenaState Left, ArenaState Right) Resolve(ArenaPlay left, ArenaPlay right)
    {
        if (left.Card == Idle || right.Card == Idle) return (Wait(left), Wait(right));
        // Calculate both balances from the same pre-round state, including simultaneous knockouts.
        int l = Remaining(left, right), r = Remaining(right, left);
        return (Receipt(left, right, l, r), Receipt(right, left, r, l));
    }
}
