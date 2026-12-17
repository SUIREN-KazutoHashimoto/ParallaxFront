namespace Parallax.Core.Operations;

public static partial class Formation
{
    // Both aprons are level above the highest point of the underlying coastal terrain.
    public const float RunwayHeight = 85;

    public static BaseSite Site(int team, Domain domain)
    {
        if (team is not (0 or 1)) throw new ArgumentOutOfRangeException(nameof(team));
        float x = team == 0 ? 128 : MapSize - 128;
        return domain switch
        {
            Domain.Ground => new(team, domain, x, 2048, 112, 352),
            Domain.Air => new(team, domain, x, 824, 112, 328),
            Domain.Sea or Domain.Sub => new(team, Domain.Sea, x, 3272, 112, 712),
            _ => throw new ArgumentOutOfRangeException(nameof(domain))
        };
    }

    public static BaseSite[] Bases() =>
    [
        Site(0, Domain.Ground), Site(0, Domain.Air), Site(0, Domain.Sea),
        Site(1, Domain.Ground), Site(1, Domain.Air), Site(1, Domain.Sea)
    ];

    private static bool AtBase(Entry entry, Domain domain)
    {
        var site = Site(entry.Team, domain);
        return Math.Abs(entry.X - site.X) <= site.HalfX && Math.Abs(entry.Z - site.Z) <= site.HalfZ;
    }

    public static Scenario StandardV3(int seed = 42) => Deploy(StandardV2(seed));
    public static Scenario StressV3(int count = 4096) => Deploy(StressV2(count));

    private static Scenario Deploy(Scenario source)
    {
        int[,] serials = new int[2, Enum.GetValues<Band>().Length];
        for (int i = 0; i < source.Roster.Length; ++i)
        {
            var entry = source.Roster[i];
            var band = Group(entry.Kind);
            int serial = serials[entry.Team, (int)band]++;
            var (x, z) = BaseSlot(entry.Team, band, serial, source.Seed);
            // Use 32 light observers near the leading edge. Keep all v2 specialist kits.
            bool foot = band == Band.Foot && serial % 800 < 49 && serial % 20 is >= 5 and not 10;
            bool wing = entry.Kind == Kind.Sweep && serial % 40 is >= 18 and < 22;
            var gear = foot || wing ? ScoutGear(foot) : entry.Gear;
            source.Roster[i] = entry with { X = x, Z = z, Gear = gear };
        }
        return Check(source with { Ruleset = "operation-v3", Seconds = 1500 });
    }

    private static Mount[] ScoutGear(bool foot)
    {
        Mount radio = new("radio", "radio-2", 1, [new("link", "relay-2", 1, [])]);
        return foot
            ? [radio, new("glass", "optics-2", 1, []), new("sidearm", "pistol-1", 1, [])]
            : [radio, new("scan", "radar-2", 1, []), new("power", "power-2", 1, [new("cell", "cell-2", 1, [])])];
    }

    // The role follows the fitted sensor and weapons, even if the radio is missing or damaged.
    // A missile's nested radar cannot qualify the carrier for reconnaissance.
    public static bool IsScout(Entry entry)
    {
        bool foot = entry.Kind == Kind.Infantry;
        if (!foot && entry.Kind is not (Kind.Jet or Kind.Twin or Kind.Delta or Kind.Sweep)) return false;
        bool sensor = false;
        foreach (var mount in entry.Gear)
        {
            string family = Catalog.Get(mount.Part).Family;
            if (family == (foot ? "optics" : "radar")) sensor = true;
            if (family is "rifle" or "smg" or "precision" or "light" or "heavy" or "rocket" or "launcher"
                or "grenade" or "mine" or "airgun" or "rack") return false;
            if (family == "pack" && mount.Children.Any(m => Catalog.Get(m.Part).Family is "grenade" or "mine"))
                return false;
        }
        return sensor;
    }

    // The preset fills the first grid of each band. Further battalions and manual additions
    // use the reserved gaps, keeping all original berths, IDs and departure lanes stable.
    private static (float X, float Z) BaseSlot(int team, Band band, int n, int seed)
    {
        (int width, int depth) = band switch
        {
            Band.Foot => (40, 20), Band.Vehicle => (10, 8), Band.Air => (40, 1), _ => (8, 2)
        };
        int column = n % width, row = n / width % depth, grid = n / (width * depth);
        (int x, int z) = band switch
        {
            Band.Foot => (230 - row * 10 - grid % 5 * 2,
                1712 + column * 9 + grid / 5 * 3 + (seed % 7 + row) % 7 - 3),
            Band.Vehicle => (230 - row * 28 - grid % 3 * 9, 2128 + column * 26 + grid / 3 * 6),
            Band.Air => (216 - grid * 36, AirLane(column)),
            _ => (68 + row * 108 - grid / 2 % 2 * 44, 2624 + column * 80 + grid % 2 * 640 + grid / 4 * 40)
        };
        return (team == 0 ? x : MapSize - x, z);
    }

    // A separate departure line per aircraft in the standard roster. The four freighters
    // need wider clearance for their wings between the fighter and rotorcraft stands.
    private static int AirLane(int i) => i switch
    {
        < 24 => 503 + i * 14,
        < 28 => 848 + (i - 24) * 32,
        _ => 968 + (i - 28) * 16
    };

    private static IEnumerable<(float X, float Z)> BaseSlots(int team, Kind kind, int seed)
    {
        var band = Group(kind);
        int capacity = band switch { Band.Foot => MaxUnits, Band.Vehicle => 960, Band.Air => 240, _ => 128 };
        for (int i = 0; i < capacity; i++)
        {
            if (band == Band.Air && (kind == Kind.Cargo) != (i % 40 is >= 24 and < 28)) continue;
            yield return BaseSlot(team, band, i, seed);
        }
    }
}
