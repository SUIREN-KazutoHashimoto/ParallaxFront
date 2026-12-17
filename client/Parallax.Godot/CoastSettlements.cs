using System.Runtime.CompilerServices;
using Godot;
using Parallax.Core.Fields;

namespace Parallax.Client;

/// <summary>Scenery on the spaces between four neighbouring stops. Only relief and its seed drive placement.</summary>
internal static partial class CoastSettlements
{
    private const float Step = Archipelago.Spacing;
    private static readonly Vector3 X = Vector3.Right, Y = Vector3.Up, Z = Vector3.Back;
    private static readonly Vector2I East = Vector2I.Right, South = Vector2I.Down;
    private static readonly ConditionalWeakTable<Archipelago, Clearings> Reservations = new();

    private sealed class Clearings
    {
        public readonly HashSet<Vector2I> Lots = [];
        public readonly HashSet<(Vector2I, Vector2I)> Lanes = [];
        public readonly List<Aabb> Roofs = [];
    }

    // Raise the spectator's orbit only where a cottage would cover the selected model.
    // The eased border is spatial so a paused view, a seek and live follow agree.
    public static Vector3 FrameAboveRoofs(Archipelago map, Vector3 anchor, Vector3 eye)
    {
        if (!Reservations.TryGetValue(map, out var area) || area.Roofs.Count == 0) return eye;
        var offset = eye - anchor;
        var planar = offset with { Y = 0 };
        float reach = planar.Length();
        if (reach < .1f) return eye;
        float original = Mathf.Atan2(offset.Y, reach), tilt = original;
        float border = Mathf.Clamp(reach * .46f, 1.6f, 5.6f);
        int steps = Mathf.CeilToInt(reach / .45f);
        foreach (var house in area.Roofs)
        {
            var lo = house.Position;
            var hi = house.End;
            if (Mathf.Min(anchor.Y, eye.Y) > hi.Y + 1 || Mathf.Max(anchor.Y, eye.Y) < lo.Y ||
                Mathf.Min(anchor.X, eye.X) > hi.X + border || Mathf.Max(anchor.X, eye.X) < lo.X - border ||
                Mathf.Min(anchor.Z, eye.Z) > hi.Z + border || Mathf.Max(anchor.Z, eye.Z) < lo.Z - border) continue;
            float nearest = ((anchor.Clamp(lo, hi) - anchor) with { Y = 0 }).Length();
            for (int i = 1; i <= steps; i++)
            {
                float t = i / (float)steps;
                var p = anchor + planar * t;
                float dx = p.X - Mathf.Clamp(p.X, lo.X, hi.X);
                float dz = p.Z - Mathf.Clamp(p.Z, lo.Z, hi.Z);
                float gap = Mathf.Sqrt(dx * dx + dz * dz);
                if (gap >= border) continue;
                float required = Mathf.Atan2(hi.Y + .52f - anchor.Y, Mathf.Max(nearest, reach * t));
                tilt = Mathf.Max(tilt, Mathf.Lerp(required, original, Mathf.SmoothStep(.35f, border, gap)));
            }
        }
        if (tilt <= original) return eye;
        // Retain the requested heading and zoom. Shorten the horizontal offset to avoid
        // looking farther past the subject or swinging the lens into the next house.
        float span = Mathf.Min(reach, offset.Length() * Mathf.Cos(tilt));
        return anchor + planar * (span / reach) + Y * (span * Mathf.Tan(tilt));
    }

    public static bool Cleared(Archipelago world, float x, float z)
    {
        if (!Reservations.TryGetValue(world, out var area)) return false;
        int i = Mathf.FloorToInt(x / Step), j = Mathf.FloorToInt(z / Step);
        float dx = x - (i + .5f) * Step, dz = z - (j + .5f) * Step;
        return Math.Abs(dx) < 6 && Math.Abs(dz) < 6 && area.Lots.Contains(new(i, j))
            || Math.Abs(dz) > 6 && area.Lanes.Contains((new(i, dz > 0 ? j + 1 : j), East))
            || Math.Abs(dx) > 6 && area.Lanes.Contains((new(dx > 0 ? i + 1 : i, j), South));
    }

    private static Vector3 Center(Vector2I key) => new((key.X + .5f) * Step, 0, (key.Y + .5f) * Step);
    private static Vector3 Axis(Vector2I axis) => new(axis.X, 0, axis.Y);
    private readonly record struct Lot(Vector2I Key, float Floor, float Rank);
    private readonly record struct Landing(Vector2I Key, Vector2I Outward, float Rank);

    public static void Build(Node3D parent, Archipelago terrain, FieldTerrain s, TerrainFinish ground)
    {
        var map = s.Map;
        if (!map.Land.Contains(true)) return;
        var rng = new Random(s.Seed ^ 0x526f6164);
        var area = new Clearings();
        Reservations.AddOrUpdate(terrain, area);
        var builder = new Builder(terrain, rng, area.Roofs);
        Dictionary<Vector2I, Lot> plots = [];
        List<Landing> beaches = [];
        // R is the crop variety. GB store the half-width and half-depth of a foundation in 1/32 m.
        var yards = new byte[map.Width * map.Depth * 3];
        int YardIndex(Vector2I key) => 3 * (key.Y * map.Width + key.X);
        int Alt(Vector2I p) => map.Heights[p.Y * map.Width + p.X] - map.SeaLevel;
        bool Dry(Vector2I p) => p.X >= 0 && p.X < map.Width && p.Y >= 0 && p.Y < map.Depth
            && map.Land[p.Y * map.Width + p.X];

        // The roof lies in the central 7 x 7 m, clear of the four paths along the lot edges.
        for (int j = 0; j < map.Depth - 1; j++)
        for (int i = 0; i < map.Width - 1; i++)
        {
            var key = new Vector2I(i, j);
            var a = key + East;
            var b = key + South;
            var c = a + South;
            if (Dry(key) && Dry(a) && Dry(b) && Dry(c))
            {
                var center = Center(key);
                float low = float.MaxValue, high = float.MinValue;
                for (int x = -3; x <= 3; x += 3)
                for (int z = -3; z <= 3; z += 3)
                {
                    float y = terrain.Height(center.X + x, center.Z + z);
                    low = Math.Min(low, y);
                    high = Math.Max(high, y);
                }
                if (high - low < 1.65f && low > terrain.Sea + .72f)
                    plots.Add(key, new(key, high + .17f, rng.NextSingle() + .36f * (high - low)));
                continue;
            }

            // Two low dry corners facing two wet ones, never projecting through a navigable row.
            if (Dry(key) == Dry(c) || Dry(a) == Dry(b)) continue;
            var normal = Dry(key) == Dry(a) ? South : East;
            if (!Dry(key)) normal = -normal;
            var first = Dry(key) ? key : c;
            var second = Dry(a) ? a : b;
            int height = Math.Max(Alt(first), Alt(second));
            if (height is 1 or 2 && Alt(first) == Alt(second))
            {
                var deck = Center(key) + Axis(normal) * 1.5f;
                var across = Y.Cross(Axis(normal)) * 2.4f;
                bool Clear(Vector3 p) => terrain.Height(p.X, p.Z) <= terrain.Sea + .52f;
                if (Clear(deck) && Clear(deck - across) && Clear(deck + across))
                    beaches.Add(new(key, normal, rng.NextSingle() + .45f * height));
            }
        }

        // Grow each hamlet along a short stretch of passable terrain. Vary the frontage, leave gaps,
        // and choose one side of a lane at a time to avoid a regular checkerboard of mirrored plots.
        List<Vector2I> hamlets = [];
        foreach (var hub in plots.Values.OrderBy(lot => lot.Rank))
        {
            if (hamlets.Count >= Math.Clamp(map.Land.Length / 128, 1, 14)) break;
            if (hamlets.Any(p => p.DistanceSquaredTo(hub.Key) < 30)) continue;
            hamlets.Add(hub.Key);
            var best = (Start: hub.Key, Dir: East, Count: 0);
            foreach (var dir in new[] { East, South })
            foreach (var side in new[] { Vector2I.Zero, dir == East ? South : East })
            {
                var origin = hub.Key + side;
                bool Level(Vector2I a) => Dry(a) && Dry(a + dir) && Math.Abs(Alt(a) - Alt(a + dir)) <= 2;
                if (!Level(origin)) continue;
                int left = 0, right = 1;
                while (left < 3 && Level(origin - dir * (left + 1))) left++;
                while (right < 4 && Level(origin + dir * right)) right++;
                if (left + right > best.Count) best = (origin - dir * left, dir, left + right);
            }
            var step = best.Dir == East ? South : East;
            var forward = Axis(step);
            void House(Lot lot)
            {
                if (!area.Lots.Add(lot.Key)) return;
                bool far = step == South ? lot.Key.Y == best.Start.Y : lot.Key.X == best.Start.X;
                var extent = builder.Cottage(Center(lot.Key) + Y * lot.Floor, far ? -forward : forward, rng.Next(4));
                int k = YardIndex(lot.Key);
                yards[k + 1] = (byte)Mathf.RoundToInt(extent.X * 32);
                yards[k + 2] = (byte)Mathf.RoundToInt(extent.Y * 32);
            }
            House(hub);
            for (int n = 0; n < best.Count; n++)
            {
                var start = best.Start + best.Dir * n;
                area.Lanes.Add((start, best.Dir));
                if (!plots.TryGetValue(start, out var lot) || rng.Next(2) == 0)
                {
                    if (plots.TryGetValue(start - step, out var opposite)) lot = opposite;
                    else if (!plots.ContainsKey(start)) continue;
                }
                if (lot.Key == hub.Key || area.Lots.Contains(lot.Key)) continue;
                if (rng.Next(3) == 0) House(lot);
                else if (area.Lots.Add(lot.Key)) yards[YardIndex(lot.Key)] = builder.Garden(Center(lot.Key));
            }
        }

        List<Vector2I> landings = [];
        foreach (var landing in beaches.OrderBy(p => p.Rank))
        {
            if (landings.Count >= Math.Clamp(map.Land.Length / 180, 1, 10)) break;
            if (landings.Any(p => p.DistanceSquaredTo(landing.Key) < 36)) continue;
            landings.Add(landing.Key);
            area.Lots.Add(landing.Key);
            builder.Pier(Center(landing.Key), Axis(landing.Outward));
        }
        // Store connected directions, never a second floating surface that can intersect a hill.
        var connections = new byte[map.Width * map.Depth * 4];
        foreach (var (start, direction) in area.Lanes)
        {
            var end = start + direction;
            int axis = direction == East ? 0 : 1;
            connections[4 * (start.Y * map.Width + start.X) + axis] = 255;
            connections[4 * (end.Y * map.Width + end.X) + 2 + axis] = 255;
        }
        using var lanes = Image.CreateFromData(map.Width, map.Depth, false, Image.Format.Rgba8, connections);
        using var lots = Image.CreateFromData(map.Width, map.Depth, false, Image.Format.Rgb8, yards);
        ground.SetSettlement(ImageTexture.CreateFromImage(lanes), ImageTexture.CreateFromImage(lots), Step);
        builder.Mount(parent);
    }
}
