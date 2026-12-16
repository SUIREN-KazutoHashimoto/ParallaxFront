using System.Collections.Immutable;
using Parallax.Core.Fields;

namespace Parallax.App.Fields;

/// <summary>Versioned integer terrain and a separate stream for the match setup.</summary>
public static class FieldGenerator
{
    public static ImmutableArray<UnitType> Catalog { get; } =
    [
        new("rover", "pf.survey:rover", "ground", "truck", "team", "collect-v1", 10),
        new("skimmer", "pf.survey:skimmer", "surface", "boat", "team", "collect-v1", 8),
        new("diver", "pf.survey:diver", "underwater", "sub", "team", "collect-v1", 10),
        new("tilt", "pf.survey:tilt", "air", "vtol", "team", "collect-v1", 4)
    ];
    public static ScoreRule StandardScoring { get; } = new(1, 2, 9, "share");
    private static readonly ImmutableArray<FieldTeam> Teams =
    [
        new("A", "陣営 A", "#007C91", "manual", "keep"),
        new("B", "陣営 B", "#E28624", "manual", "keep")
    ];

    // The initial scale is set when a new board is generated. Adding units never increases a budget.
    private static ImmutableArray<FieldTeam> BudgetedTeams(int count) =>
        [.. Teams.Select(t => t with { Budget = Math.Max(FieldGear.StandardBudget, count * 80) })];

    public static MapPreset Default(string preset, int seed = 42)
    {
        if (seed < 0) throw new ValidationError("SEED", "Expected a non-negative terrain seed.");
        int land = preset switch
        {
            "ground" => 76, "sea" => 24, "integrated" => 50,
            _ => throw new ValidationError("PRESET", "Choose ground, sea or integrated.")
        };
        return new(preset, 48, 32, land, 10, seed, FieldScenario.Generator);
    }

    private static void CheckSize(int width, int depth)
    {
        if (width is < 12 or > 128 || depth is < 12 or > 128)
            throw new ValidationError("SIZE", "Width and depth must each be 12 to 128 cells.");
    }

    public static FieldScenario Empty(int width, int depth)
    {
        CheckSize(width, depth);
        int count = width * depth;
        var full = Enumerable.Repeat(true, count).ToImmutableArray();
        var map = new FieldMap(width, depth, 0, [.. Enumerable.Repeat(1, count)], full);
        var preset = new MapPreset("integrated", width, depth, 100, 2, 0, FieldScenario.Generator);
        return new(2, "untitled", FieldScenario.Rule, FieldScenario.Generator, preset, 42, 60,
            map, new(full, full, 32, true, true), BudgetedTeams(0), Catalog, [], [], [], StandardScoring, new(12, "clear"), []);
    }

    public static FieldScenario Generate(MapPreset spec, int countPerTeam = 4, int matchSeed = 42)
    {
        CheckSize(spec.Width, spec.Depth);
        if (spec.GeneratorVersion != FieldScenario.Generator)
            throw new ValidationError("VERSION", "Unsupported terrain generator.");
        if (spec.Preset is not ("ground" or "sea" or "integrated") || spec.LandPercent is < 0 or > 100 ||
            spec.Relief is < 2 or > 24 || spec.Seed < 0 || matchSeed < 0 || countPerTeam is < 1 or > 256)
            throw new ValidationError("PRESET", "Invalid preset, terrain parameters, seeds or team size.");

        FieldMap map = Terrain(spec);
        bool water = spec.Preset != "ground";
        bool ground = spec.Preset != "sea";
        var air = Enumerable.Repeat(true, map.Land.Length).ToImmutableArray();
        var regions = new Regions(map.Land, air, 32, water, water);
        var landCells = ground ? Largest(map, regions, "ground") : [];
        var seaCells = water ? Largest(map, regions, "surface") : [];
        if ((ground && landCells.Count < 6) || (water && seaCells.Count < 6))
            throw new ValidationError("CAPACITY", "This preset needs a larger connected land or water region.");

        // The centred breadth-first prefix stays connected. Unused land remains visible outside it.
        int keep = ground ? Math.Max(6, landCells.Count * 4 / 5) : 0;
        landCells.RemoveRange(keep, landCells.Count - keep);
        var mask = new bool[map.Land.Length];
        foreach (int i in landCells) mask[i] = true;
        regions = regions with { Ground = [.. mask] };

        var areas = new Dictionary<string, List<int>>
        {
            ["ground"] = landCells, ["surface"] = seaCells, ["underwater"] = seaCells,
            ["air"] = Largest(map, regions, "air")
        };
        string[] layers = spec.Preset switch
        {
            "ground" => ["ground", "air"],
            "sea" => ["surface", "air", "underwater"],
            _ => ["ground", "air", "surface", "underwater"]
        };
        // Reserve two tasks and one spare slot per team in each occupied layer.
        int[] counts = new int[layers.Length];
        for (int left = countPerTeam; left > 0;)
        {
            int before = left;
            for (int i = 0; i < layers.Length && left > 0; i++)
            {
                if (2 * (counts[i] + 1) + 4 > areas[layers[i]].Count) continue;
                counts[i]++;
                left--;
            }
            if (left == before) throw new ValidationError("CAPACITY", "Insufficient distinct placement slots.");
        }

        var setup = new Sequence((uint)matchSeed ^ 0x845de091u);
        var units = ImmutableArray.CreateBuilder<FieldUnit>();
        var slots = ImmutableArray.CreateBuilder<FieldSlot>();
        var tasks = ImmutableArray.CreateBuilder<FieldTask>();
        int next = 1;
        for (int i = 0; i < layers.Length; i++)
        {
            int count = counts[i];
            if (count == 0) continue;
            string layer = layers[i];
            string type = Catalog.Single(c => c.Layer == layer).Id;
            var cells = areas[layer];
            // Public surveys open in waves. Even the smallest connected area keeps two
            // distinct objective cells beyond all of the team's placement candidates.
            int special = Math.Min(cells.Count - 2 * (count + 1), 7);
            var locations = new List<int> { cells[0] };
            var pool = cells.Skip(1).Take(125).ToList();
            for (int k = 1; k < special; k++)
            {
                int index = setup.Next(pool.Count);
                locations.Add(pool[index]);
                pool.RemoveAt(index);
            }
            void TaskAt(int cell, string kind, int tick) => tasks.Add(
                new($"{layer}-{kind}-{tick}", kind, layer, cell % map.Width, cell / map.Width, tick));
            TaskAt(cells[0], "collect", 0);
            TaskAt(locations[1], "bonus", 30 + setup.Next(18));
            TaskAt(locations[2 % special], "collect", 115);
            TaskAt(locations[3 % special], "bonus", 147 + setup.Next(22));
            // At this site two surveys coincide. Only the team's preferred kind is awarded.
            TaskAt(locations[4 % special], "collect", 230);
            TaskAt(locations[4 % special], "bonus", 230);
            TaskAt(locations[5 % special], "collect", 335);
            TaskAt(locations[6 % special], "bonus", 388 + setup.Next(18));

            // Keep both teams near the objectives, taking opposite edges of the same walkable patch.
            int[] candidates = cells.Where(cell => !locations.Contains(cell))
                .Take(Math.Max(180, 2 * (count + 1))).OrderBy(cell => cell % map.Width).ThenBy(cell => cell).ToArray();
            foreach (var team in Teams)
            for (int k = 0; k <= count; k++)
            {
                int index = (team.Id == "A") == (i % 2 == 0) ? candidates[k] : candidates[^(k + 1)];
                var position = FieldDomain.At(map, regions, layer, index % map.Width, index / map.Width);
                slots.Add(new($"slot-{team.Id}-{layer}-{k + 1}", team.Id, layer, position));
                if (k < count)
                    units.Add(new($"{team.Id}{next + k}", team.Id, type, position, false, (i * 2 + k + (team.Id == "A" ? 0 : 3)) % 7));
            }
            next += count;
        }

        var lighting = new Lighting(8 + setup.Next(10), (matchSeed % 3) switch { 1 => "haze", 2 => "rain", _ => "clear" });
        return new(2, $"{spec.Preset}-{spec.Seed}", FieldScenario.Rule, FieldScenario.Generator,
            spec, matchSeed, 60, map, regions, BudgetedTeams(countPerTeam), Catalog, units.ToImmutable(), slots.ToImmutable(),
            tasks.ToImmutable(), StandardScoring, lighting, []);
    }

    // Fixed 32-bit mixing keeps islands-v1 independent of the runtime's Random implementation.
    private struct Sequence(uint state)
    {
        public int Next(int bound)
        {
            unchecked
            {
                uint x = state += 0x9e3779b9u;
                x = (x ^ (x >> 16)) * 0x21f0aaadu;
                x = (x ^ (x >> 15)) * 0x735a2d97u;
                return (int)((x ^ (x >> 15)) % (uint)bound);
            }
        }
    }

    private static FieldMap Terrain(MapPreset spec)
    {
        int w = spec.Width, d = spec.Depth, n = w * d;
        var rng = new Sequence((uint)spec.Seed);
        var a = new int[n];
        var b = new int[n];
        for (int i = 0; i < n; i++) a[i] = rng.Next(65536);
        for (int pass = 0; pass < 8; pass++)
        {
            for (int i = 0; i < n; i++)
            {
                int x = i % w;
                b[i] = (a[i] * 4 + a[x == 0 ? i : i - 1] + a[x == w - 1 ? i : i + 1] +
                    a[i < w ? i : i - w] + a[i >= n - w ? i : i + w]) / 8;
            }
            (a, b) = (b, a);
        }
        int landCount = (n * spec.LandPercent + 50) / 100;
        var land = new bool[n];
        int rank = 0;
        foreach (int i in Enumerable.Range(0, n).OrderByDescending(i => a[i]).ThenBy(i => i))
        {
            land[i] = rank < landCount;
            b[i] = land[i]
                ? 1 + (landCount - 1 - rank) * (spec.Relief - 1) / Math.Max(1, landCount - 1)
                : -2 - (rank - landCount) * (spec.Relief - 2) / Math.Max(1, n - landCount - 1);
            rank++;
        }
        return new(w, d, 0, [.. b], [.. land]);
    }

    private static List<int> Largest(FieldMap map, Regions regions, string layer)
    {
        int w = map.Width;
        var available = new bool[map.Land.Length];
        for (int i = 0; i < available.Length; i++)
            available[i] = FieldDomain.Contains(map, regions, layer,
                FieldDomain.At(map, regions, layer, i % w, i / w));

        List<int> Walk(int start)
        {
            var queue = new List<int>();
            void Add(int cell)
            {
                if (!available[cell]) return;
                available[cell] = false;
                queue.Add(cell);
            }
            Add(start);
            for (int j = 0; j < queue.Count; j++)
            {
                int i = queue[j];
                if (i >= w) Add(i - w);
                if (i % w > 0) Add(i - 1);
                if (i % w + 1 < w) Add(i + 1);
                if (i + w < available.Length) Add(i + w);
            }
            return queue;
        }
        List<int> best = [];
        for (int i = 0; i < available.Length; i++)
        {
            if (!available[i]) continue;
            var cells = Walk(i);
            if (cells.Count > best.Count) best = cells;
        }
        if (best.Count == 0) return best;
        foreach (int cell in best) available[cell] = true;
        int center = best.MinBy(i => Math.Abs(i % w - w / 2) + Math.Abs(i / w - map.Depth / 2));
        return Walk(center);
    }
}
