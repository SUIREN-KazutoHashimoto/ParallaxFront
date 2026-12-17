using System.Globalization;

namespace Parallax.Core.Operations;

/// <summary>Initial formations and atomic scenario edits. Team sizes are presets, not match rules.</summary>
public static partial class Formation
{
    public const int MaxUnits = 8192;
    public const int MaxBudget = 1_000_000;
    public const int PerSide = 936;
    public const int MapSize = 4096;
    public const int Coast = 2560;

    private static readonly (Kind Kind, int Count)[] StandardMix =
    [
        (Kind.Infantry, 800),
        (Kind.LightTank, 5), (Kind.Tank, 6), (Kind.HeavyTank, 5),
        (Kind.Four, 8), (Kind.Six, 8), (Kind.Eight, 8),
        (Kind.Truck, 8), (Kind.Transport, 24), (Kind.Recovery, 8),
        (Kind.Jet, 6), (Kind.Twin, 6), (Kind.Delta, 6), (Kind.Sweep, 6),
        (Kind.Cargo, 4), (Kind.Helicopter, 8), (Kind.Tilt, 4),
        (Kind.Warship, 8), (Kind.Boat, 4), (Kind.Support, 4)
    ];

    public static Scenario Standard(int seed = 42) => Generate(2 * PerSide, 250_000, seed);
    public static Scenario Stress(int count = 4096) => Generate(count, MaxBudget, 42);

    public static Scenario StandardV2(int seed = 42) => Equip(Standard(seed));
    public static Scenario StressV2(int count = 4096) => Equip(Stress(count));

    private static Scenario Equip(Scenario source)
    {
        // The same mix for each side. Store the resulting loadout in the scenario.
        int[] serial = [0, 0];
        for (int i = 0; i < source.Roster.Length; i++)
        {
            var entry = source.Roster[i];
            if (entry.Kind != Kind.Infantry) continue;
            string? item = (serial[entry.Team]++ % 20) switch
            {
                0 or 10 => "mine", 1 => "smoke", 2 => "flare", 3 => "rocket", 4 => "launcher", _ => null
            };
            if (item == null) continue;
            var gear = entry.Gear;
            int index = Array.FindIndex(gear, x => Catalog.Get(x.Part).Family == "pack");
            var kit = gear[index];
            var extra = new Mount("kit", item + "-2", 1, []);
            if (item is "launcher" or "rocket")
                source.Roster[i] = entry with { Gear = [.. gear, extra] };
            else gear[index] = kit with { Children = [.. kit.Children, extra] };
        }
        return Check(source with { Ruleset = "operation-v2" });
    }

    private static Scenario Generate(int count, int budget, int seed)
    {
        if (count is < 2 or > MaxUnits) throw new ArgumentException("配置数が範囲外です。");
        var roster = new List<Entry>(count);
        for (int team = 0; team <= 1; team++)
        {
            var positions = new int[Enum.GetValues<Band>().Length];
            int serial = 0;
            int total = team == 0 ? (count + 1) / 2 : count / 2;
            while (serial < total)
                foreach (var (kind, quantity) in StandardMix)
                {
                    var band = Group(kind);
                    for (int n = 0; n < quantity && serial < total; n++)
                    {
                        var (x, z) = Slot(team, band, positions[(int)band]++, seed);
                        roster.Add(new(Identity(team, ++serial), team, kind, x, z, Catalog.Default(kind)));
                    }
                }
        }
        return Check(new([.. roster], Budget: budget, Seed: seed));
    }

    private static string Identity(int team, int serial) =>
        (team == 0 ? "A" : "B") + serial.ToString("D4", CultureInfo.InvariantCulture);

    private enum Band { Foot, Vehicle, Air, Sea }
    private static Band Group(Kind kind) => Catalog.Bodies[(int)kind].Domain switch
    {
        Domain.Air => Band.Air,
        Domain.Sea or Domain.Sub => Band.Sea,
        _ => kind == Kind.Infantry ? Band.Foot : Band.Vehicle
    };

    // The four independent grids leave room to edit one group without reflowing the others.
    // Positions are mirrored across the central line, with deterministic per-row offsets.
    private static (float X, float Z) Slot(int team, Band band, int n, int seed)
    {
        (int columns, int pitch, int startX, int rowStep, int startZ) = band switch
        {
            Band.Foot => (50, 14, 1205, -14, 1705),
            Band.Vehicle => (16, 28, 1245, 24, 1838),
            Band.Air => (8, 90, 380, 74, 1733),
            _ => (6, 104, 880, 112, 2672)
        };
        int row = n / columns;
        int x = startX + rowStep * row;
        int offset = (int)(((long)seed + row * 7) % 11) - 5;
        return (team == 0 ? x : MapSize - x, startZ + n % columns * pitch + offset);
    }

    private static Scenario Check(Scenario scenario)
    {
        Validate(scenario);
        return scenario;
    }

    private static bool ValidId(string? id) => id is { Length: > 0 and <= 48 } && char.IsAsciiLetter(id[0]) &&
        id.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-');

    private static bool Inside(Domain domain, float x, float z) =>
        x is >= 0 and < MapSize && z is >= 0 and < MapSize && domain switch
        {
            Domain.Ground => z <= Coast,
            Domain.Air => true,
            _ => z > Coast
        };

    public static void Validate(Scenario scenario)
    {
        if (scenario is not { Ruleset: "operation-v1" or "operation-v2" or "operation-v3", Size: MapSize, Seed: >= 0 })
            throw new ArgumentException("ルール、地図サイズまたはシードが不正です。");
        if (scenario.Roster is not { Length: >= 2 and <= MaxUnits })
            throw new ArgumentException($"両陣営を合わせて2～{MaxUnits}体必要です。");
        if (scenario.Seconds is < 1 or > 3600 || scenario.HoldSeconds is < 1 or > 3600)
            throw new ArgumentException("制限時間と確保時間はそれぞれ1～3600秒です。");
        if (scenario.Budget is < 1 or > MaxBudget)
            throw new ArgumentException($"陣営予算は1～{MaxBudget}点です。");

        HashSet<string> ids = new(StringComparer.Ordinal);
        HashSet<(Domain, float, float)> positions = [];
        long[] spent = [0, 0];
        int teams = 0;
        foreach (var entry in scenario.Roster)
        {
            if (entry == null || !ValidId(entry.Id) || !ids.Add(entry.Id))
                throw new ArgumentException("ユニットIDが不正または重複しています。");
            if (entry.Team is not (0 or 1) || !Enum.IsDefined(entry.Kind))
                throw new ArgumentException($"{entry.Id} の所属または種類が不正です。");
            var layer = Catalog.Bodies[(int)entry.Kind].Domain;
            if (!Inside(layer, entry.X, entry.Z))
                throw new ArgumentException($"{entry.Id} を配置できない場所です。");
            if (scenario.Ruleset == "operation-v3" && !AtBase(entry, layer))
                throw new ArgumentException($"{entry.Id} は自陣の基地内に配置してください。");
            if (!positions.Add((layer, entry.X, entry.Z)))
                throw new ArgumentException($"{entry.Id} の配置が同じ層のユニットと重なっています。");
            spent[entry.Team] += Catalog.Evaluate(entry.Kind, entry.Gear).Cost;
            teams |= 1 << entry.Team;
        }
        if (teams != 3) throw new ArgumentException("各陣営に少なくとも1体必要です。");
        for (int i = 0; i < spent.Length; i++)
            if (spent[i] > scenario.Budget)
                throw new ArgumentException($"{(i == 0 ? "A" : "B")} 陣営の予算を {spent[i] - scenario.Budget} 点超過しています。");
    }

    // Editors can show the calculated cost before the budget is finalized.
    public static int Cost(Scenario scenario, int team)
    {
        if (team is not (0 or 1) || scenario?.Roster == null) throw new ArgumentException("不正な編成です。");
        long sum = 0;
        foreach (var entry in scenario.Roster)
        {
            if (entry == null) throw new ArgumentException("不正なユニットです。");
            if (entry.Team == team) sum += Catalog.Evaluate(entry.Kind, entry.Gear).Cost;
        }
        if (sum > int.MaxValue) throw new ArgumentException("費用が上限を超えています。");
        return (int)sum;
    }
}
