namespace Parallax.Core.Operations;

public static partial class Catalog
{
    // Price includes the crew but not any removable gear or passengers.
    public static Body[] Bodies { get; } =
    [
        new(Kind.Infantry, "歩兵", Domain.Ground, 20, 1, 0, 48, 4.5f),
        new(Kind.LightTank, "軽戦車", Domain.Ground, 196, 2, 0, 160, 13),
        new(Kind.Tank, "中戦車", Domain.Ground, 245, 3, 0, 200, 11),
        new(Kind.HeavyTank, "重戦車", Domain.Ground, 294, 3, 0, 245, 9),
        new(Kind.Four, "四輪装甲車", Domain.Ground, 142, 2, 3, 135, 18),
        new(Kind.Six, "六輪装甲車", Domain.Ground, 165, 2, 5, 165, 16),
        new(Kind.Eight, "八輪装甲車", Domain.Ground, 188, 2, 7, 190, 14),
        new(Kind.Truck, "汎用車", Domain.Ground, 109, 1, 4, 150, 17),
        new(Kind.Transport, "輸送車", Domain.Ground, 160, 2, 8, 255, 15),
        new(Kind.Recovery, "回収車", Domain.Ground, 185, 2, 2, 230, 12),
        new(Kind.Jet, "単発戦闘機", Domain.Air, 402, 1, 0, 190, 75),
        new(Kind.Twin, "双発戦闘機", Domain.Air, 470, 1, 0, 215, 70),
        new(Kind.Delta, "デルタ翼戦闘機", Domain.Air, 432, 1, 0, 200, 80),
        new(Kind.Sweep, "後退翼戦闘機", Domain.Air, 452, 1, 0, 208, 72),
        new(Kind.Cargo, "輸送機", Domain.Air, 438, 3, 20, 420, 50),
        new(Kind.Helicopter, "ヘリコプター", Domain.Air, 316, 2, 6, 180, 36),
        new(Kind.Tilt, "垂直離着陸機", Domain.Air, 362, 2, 8, 210, 46),
        new(Kind.Warship, "軍艦", Domain.Sea, 1160, 12, 6, 460, 10),
        new(Kind.Boat, "小型艇", Domain.Sea, 233, 2, 3, 180, 14),
        new(Kind.Support, "支援船", Domain.Sea, 710, 6, 25, 570, 8),
        new(Kind.Sub, "水中探査艇", Domain.Sub, 387, 3, 0, 165, 7)
    ];

    private static Body BodyOf(Kind kind) => (uint)kind < Bodies.Length
        ? Bodies[(int)kind] : throw new ArgumentException("未登録のユニットです。");

    /// <summary>Build a new tree per owner. Mount IDs persist through sorting and refitting.</summary>
    public static Mount[] Default(Kind kind)
    {
        var body = BodyOf(kind);
        int serial = 0;
        Mount M(string family, params Mount[] children) => new("p" + ++serial, family + "-2", 1, children);
        Mount Stack(string family, int packs) => M(family) with { Count = packs };
        Mount Pod(string missile) => M("rack", M(missile, M("radar")));
        List<Mount> gear = [M("radio", M("relay")), M("map", M("memory"))];
        if (kind == Kind.Infantry)
        {
            gear.AddRange([M("rifle"), M("vest"), M("pack", Stack("ammo", 2), M("medical"), M("grenade"))]);
            return [.. gear];
        }

        gear.Add(M("power", M("cell")));
        if (body.Domain == Domain.Ground) gear.Add(M("armor"));
        switch (kind)
        {
            case Kind.LightTank or Kind.Tank or Kind.HeavyTank:
                gear.AddRange([M("main"), M("vehicle"), Stack("shell", 3)]);
                break;
            case Kind.Four or Kind.Six or Kind.Eight:
                gear.AddRange([M("cannon"), Stack("shell", 2), M("rescue", M("stretcher"))]);
                break;
            case Kind.Truck or Kind.Transport or Kind.Recovery:
                gear.Add(M("bay", M("seat"), Stack("supply", kind == Kind.Transport ? 6 : 2)));
                gear.Add(M("rescue", M("stretcher")));
                if (kind == Kind.Recovery) gear.Add(M("recovery", M("link")));
                break;
            case Kind.Jet or Kind.Twin or Kind.Delta or Kind.Sweep:
                gear.AddRange([M("radar"), M("airgun"), Stack("shell", 2), Pod("aam"), Pod("aam")]);
                break;
            case Kind.Cargo or Kind.Helicopter or Kind.Tilt:
                gear.AddRange([M("bay", M("seat"), Stack("supply", kind == Kind.Cargo ? 9 : 2)),
                    M("rescue", M("stretcher")), M("radar")]);
                break;
            case Kind.Warship:
                gear.AddRange([M("naval"), Stack("shell", 5), M("sonar"), M("radar"), Pod("asm"), Pod("sam"), M("armor")]);
                break;
            case Kind.Boat:
                gear.AddRange([M("naval"), Stack("shell", 2), M("rescue", M("stretcher"))]);
                break;
            case Kind.Support:
                gear.AddRange([M("bay", M("seat"), Stack("supply", 12)), M("recovery", M("link")),
                    M("rescue", M("stretcher")), M("sonar")]);
                break;
            case Kind.Sub:
                gear.AddRange([M("sonar"), M("torpedo"), Stack("shell", 2)]);
                break;
        }
        return [.. gear];
    }

    /// <summary>Validate the entire untrusted tree and sum the initial purchase exactly once.</summary>
    public static Profile Evaluate(Kind kind, Mount[] gear)
    {
        var body = BodyOf(kind);
        int cost = body.Price, weight = 0, strength = 0, armor = 0, signal = 0;
        int ammo = 0, medicine = 0, reserve = 0, seats = body.Seats, capacity = body.Capacity;
        bool action = false;
        HashSet<string> seen = new(StringComparer.Ordinal);

        void Visit(Mount[] items, string[] allowed, int depth)
        {
            if (items == null || items.Length > (depth == 0 ? 32 : 8) || (depth >= 4 && items.Length > 0))
                throw new ArgumentException("装備の個数または階層が不正です。");
            foreach (var m in items)
            {
                if (m?.Id is not { Length: > 0 and <= 48 } ||
                    m.Id.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not '-' and not '_') || !seen.Add(m.Id))
                    throw new ArgumentException("装備IDが不正または重複しています。");
                var p = Get(m.Part);
                var family = Spec(p.Family);
                if (!allowed.Contains(p.Family) || m.Count < 1 || m.Count > (family.Stack ? 99 : 1))
                    throw new ArgumentException("取付先または数量が不正です。");
                // At most 32 + 256 + 2048 + 16384 nodes; counter totals bounded below Int32.MaxValue.
                int quantity = p.Capacity * m.Count;
                cost += p.Price * m.Count;
                weight += p.Weight * m.Count;
                switch (family.Effect)
                {
                    case Effect.Action:
                        action = true;
                        strength += p.Power;
                        ammo += quantity;
                        break;
                    case Effect.Strength: strength += p.Power; break;
                    case Effect.Protection: armor += p.Power + p.Capacity / 2; break;
                    case Effect.Message: signal += p.Power + p.Capacity; break;
                    case Effect.Storage: capacity += quantity + p.Power; break;
                    case Effect.Ammo: ammo += quantity; break;
                    case Effect.Supply: reserve += quantity; break;
                    case Effect.Aid: medicine += quantity; break;
                    case Effect.Seat: seats += quantity; break;
                }
                Visit(m.Children, Children(kind, p.Family), depth + 1);
            }
        }
        Visit(gear, Choices(kind), 0);
        if (weight > capacity) throw new ArgumentException($"搭載量を {weight - capacity} 超過しています。");
        // Diminishing returns leave room for a child refit to change a fully equipped aircraft.
        int delay = 25 - Math.Min(signal, 18) - Math.Max(0, signal - 18) / 6;
        return new(cost, weight, action ? Math.Min(20, strength) : 0, Math.Min(20, armor),
            Math.Max(1, delay), ammo, medicine, reserve, seats, capacity);
    }
}
