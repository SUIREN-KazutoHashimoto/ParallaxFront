namespace Parallax.Core.Fields;

/// <summary>
/// World-side public map component. It knows terrain and movement domains, but has
/// no access to the list of actual open tasks, the roster, scores or pending messages.
/// </summary>
internal sealed class SurveyRoutes(FieldMap map, Regions regions)
{
    private readonly Dictionary<(string Layer, int X, int Z), int[]> distances = [];
    private static readonly (int X, int Z)[] Directions = [(1, 0), (0, 1), (-1, 0), (0, -1)];

    private RouteChoice[] buffer = [];

    // The scratch buffer belongs to this tick. Only its populated prefix is ever
    // handed to the synchronous decision, so no previous recipient's choices leak.
    public ReadOnlySpan<RouteChoice> ChoicesFor(SurveyUnit self, long tick)
    {
        if (buffer.Length < self.Known.Length) buffer = new RouteChoice[self.Known.Length];
        int count = 0;
        for (int i = 0; i < self.Known.Length; i++)
        {
            var notice = self.Known[i];
            if (notice.Recipient != self.Id || notice.Due > tick || notice.Kind != "open") continue;
            var task = notice.Task;
            if (task.Layer != "any" && task.Layer != self.Layer) continue;
            var grid = DistancesTo(self.Layer, task);
            int distance = grid[self.Position.Z * map.Width + self.Position.X] - 1;
            var next = distance > 0 ? NextCell(self.Layer, self.Position, grid, distance) : self.Position;
            buffer[count++] = new(i, task.Kind == "bonus", distance, next);
        }
        return buffer.AsSpan(0, count);
    }

    private Cell NextCell(string layer, Cell position, int[] grid, int distance)
    {
        foreach (var (dx, dz) in Directions)
        {
            int x = position.X + dx, z = position.Z + dz;
            // Positive grid entries include the goal, so the next entry equals the remaining distance.
            if (!FieldDomain.InBounds(map, x, z) || grid[z * map.Width + x] != distance) continue;
            var next = FieldDomain.At(map, regions, layer, x, z, position.Y);
            if (FieldDomain.Contains(map, regions, layer, next)) return next;
        }
        throw new InvalidOperationException("No valid step along a reachable route.");
    }

    public int Distance(string layer, Cell position, FieldTask task) =>
        DistancesTo(layer, task)[position.Z * map.Width + position.X] - 1;

    private int[] DistancesTo(string layer, FieldTask task)
    {
        var key = (layer, task.X, task.Z);
        if (!distances.TryGetValue(key, out var grid))
        {
            grid = Build(layer, task.X, task.Z);
            distances.Add(key, grid);
        }
        return grid;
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
