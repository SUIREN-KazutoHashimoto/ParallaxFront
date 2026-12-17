namespace Parallax.Core.Operations;

public static partial class Formation
{
    // A selection is taken against one snapshot. Re-ordering it changes neither unit indices nor IDs.
    public static Scenario Move(Scenario scenario, IEnumerable<int> indices, float dx, float dz) =>
        Transform(scenario, indices, dx, dz, false);

    public static Scenario Copy(Scenario scenario, IEnumerable<int> indices, float dx, float dz) =>
        Transform(scenario, indices, dx, dz, true);

    private static Scenario Transform(Scenario scenario, IEnumerable<int> indices, float dx, float dz, bool copy)
    {
        Validate(scenario);
        ArgumentNullException.ThrowIfNull(indices);
        int[] selection = indices.Distinct().Order().ToArray();
        if (selection.Length == 0 || selection[0] < 0 || selection[^1] >= scenario.Roster.Length)
            throw new ArgumentException("選択したユニットがありません。");
        if (copy && scenario.Roster.Length + selection.Length > MaxUnits)
            throw new ArgumentException("配置数が上限を超えます。");

        var roster = scenario.Roster.ToList();
        var serials = new Serials(scenario);
        foreach (int index in selection)
        {
            var before = roster[index];
            var moved = before with { X = before.X + dx, Z = before.Z + dz };
            if (copy)
                roster.Add(moved with { Id = serials.Next(moved.Team), Gear = Duplicate(moved.Gear) });
            else roster[index] = moved;
        }
        return Check(scenario with { Roster = [.. roster] });
    }

    // Mount IDs are local to the owner. Even array storage is independent after duplication.
    private static Mount[] Duplicate(Mount[] gear) =>
        [.. gear.Select(m => m with { Children = Duplicate(m.Children) })];

    public static Scenario Add(Scenario scenario, int team, Kind kind, int count = 1)
    {
        Validate(scenario);
        if (team is not (0 or 1) || !Enum.IsDefined(kind) || count < 1 || count > MaxUnits - scenario.Roster.Length)
            throw new ArgumentException("追加する所属、種類または数が不正です。");
        var roster = scenario.Roster.ToList();
        var serials = new Serials(scenario);
        var layer = Catalog.Bodies[(int)kind].Domain;
        var occupied = roster.Where(e => Catalog.Bodies[(int)e.Kind].Domain == layer)
            .Select(e => (e.X, e.Z)).ToHashSet();
        var slots = scenario.Ruleset == "operation-v3"
            ? BaseSlots(team, kind, scenario.Seed) : AvailableSlots(team, kind, scenario.Seed);
        foreach (var (x, z) in slots)
        {
            if (!occupied.Add((x, z))) continue;
            roster.Add(new(serials.Next(team), team, kind, x, z, Catalog.Default(kind)));
            if (--count == 0) return Check(scenario with { Roster = [.. roster] });
        }
        throw new ArgumentException("空いている配置場所がありません。");
    }

    private static IEnumerable<(float X, float Z)> AvailableSlots(int team, Kind kind, int seed)
    {
        var band = Group(kind);
        for (int i = 0; i < MaxUnits; i++)
        {
            var point = Slot(team, band, i, seed);
            if (point.X is < 32 or > MapSize - 32 || (team == 0 ? point.X > 1940 : point.X < 2156)) break;
            yield return point;
        }
        // Custom rosters can exceed the preset's initial grid. Expand within this team's half.
        int z0 = band == Band.Sea ? Coast + 80 : 80;
        int z1 = band == Band.Sea ? MapSize - 80 : Coast - 80;
        int pitch = band switch { Band.Foot => 14, Band.Vehicle => 20, Band.Air => 32, _ => 64 };
        for (int z = z0; z < z1; z += pitch)
            for (int x = 80; x < 1940; x += pitch)
                yield return (team == 0 ? x : MapSize - x, z);
    }

    private sealed class Serials(Scenario scenario)
    {
        private readonly HashSet<string> ids = new(scenario.Roster.Select(u => u.Id), StringComparer.Ordinal);
        private readonly int[] last = [0, 0];

        public string Next(int team)
        {
            string id;
            do id = Identity(team, ++last[team]); while (!ids.Add(id));
            return id;
        }
    }
}
