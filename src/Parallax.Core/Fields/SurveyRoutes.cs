namespace Parallax.Core.Fields;

/// <summary>
/// Per-tick shortest paths depend solely on the terrain, layer and a destination learned by the caller.
/// Reusing the reverse distance field within one tick does not persist any input across frames.
/// </summary>
internal sealed class SurveyRoutes(FieldMap map, Regions regions)
{
    private readonly Dictionary<(string Layer, int X, int Z), int[]> distances = [];
    private static readonly (int X, int Z)[] Directions = [(1, 0), (0, 1), (-1, 0), (0, -1)];

    public SurveyUnit Decide(SurveyUnit self, string policy, long tick, int first, int interval)
    {
        SurveyUnit Stay(string mode, string reason, SurveyNotice? notice = null) =>
            self with { Mode = mode, Reason = reason, TargetId = notice?.Task.Id, NoticeId = notice?.Id };
        if (tick < first) return Stay("ready", "not-ready");
        // Delivery can still change Known between action ticks. The last decision has not changed.
        if ((tick - first) % interval != 0) return self;

        SurveyNotice? target = null, blocked = null;
        int best = int.MaxValue;
        string preferred = policy == "bonus" ? "bonus" : "collect";
        // Known is sorted by task ID, which also breaks ties at equal policy priority and distance.
        foreach (var notice in self.Known)
        {
            if (notice.Kind != "open") continue;
            var task = notice.Task;
            if (task.Layer != "any" && task.Layer != self.Layer) continue;
            int distance = Distance(self.Layer, self.Position, task);
            if (distance < 0) { blocked ??= notice; continue; }
            if (target != null && (task.Kind == target.Task.Kind ? distance >= best : task.Kind != preferred))
                continue;
            best = distance;
            target = notice;
        }
        if (target == null) return blocked == null ? Stay("hold", "no-task") : Stay("hold", "unreachable", blocked);
        if (best == 0) return Stay("hold", "at-known", target);
        foreach (var (dx, dz) in Directions)
        {
            var p = FieldDomain.At(map, regions, self.Layer, self.Position.X + dx, self.Position.Z + dz, self.Position.Y);
            if (!FieldDomain.Contains(map, regions, self.Layer, p) || Distance(self.Layer, p, target.Task) != best - 1)
                continue;
            return self with { Position = p, Mode = "move", Reason = "toward-known",
                TargetId = target.Task.Id, NoticeId = target.Id };
        }
        throw new InvalidOperationException("No valid step along a reachable route.");
    }

    public int Distance(string layer, Cell position, FieldTask task)
    {
        var key = (layer, task.X, task.Z);
        if (!distances.TryGetValue(key, out var grid))
        {
            grid = Build(layer, task.X, task.Z);
            distances.Add(key, grid);
        }
        return grid[position.Z * map.Width + position.X] - 1;
    }

    private int[] Build(string layer, int x, int z)
    {
        // Zero means unreachable. Each positive value is the four-neighbour distance plus one.
        var grid = new int[map.Width * map.Depth];
        var goal = FieldDomain.At(map, regions, layer, x, z);
        if (!FieldDomain.Contains(map, regions, layer, goal)) return grid;
        int index = z * map.Width + x;
        grid[index] = 1;
        Queue<int> open = new();
        open.Enqueue(index);
        while (open.TryDequeue(out int current))
        {
            int cx = current % map.Width, cz = current / map.Width;
            foreach (var (dx, dz) in Directions)
            {
                int nx = cx + dx, nz = cz + dz;
                if (!FieldDomain.InBounds(map, nx, nz)) continue;
                int next = nz * map.Width + nx;
                if (grid[next] != 0) continue;
                var cell = FieldDomain.At(map, regions, layer, nx, nz);
                if (!FieldDomain.Contains(map, regions, layer, cell)) continue;
                grid[next] = grid[current] + 1;
                open.Enqueue(next);
            }
        }
        return grid;
    }
}
