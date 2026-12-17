namespace Parallax.Core.Operations;

/// <summary>Fixed coastal terrain shared by the simulation referee and the renderer.
/// Heights are absolute metres. Gameplay uses sea level over water, while the mesh also needs the seabed.</summary>
public static class Terrain
{
    public const int Pitch = 16, Edge = Formation.MapSize / Pitch;
    private const int Cells = Formation.MapSize / 64;
    private static readonly float[] heights = ReadHeights();
    private static readonly Cottage[] cottages = BuildVillages();
    private static readonly Block[][] blocks = BuildBlocks();

    private static float[] ReadHeights()
    {
        // Generated with tools/bake-operation-terrain.gd. The headless simulator never invokes Godot.
        using var stream = typeof(Terrain).Assembly.GetManifestResourceStream("Parallax.Operations.Coast")
            ?? throw new InvalidDataException("Coastal height map is missing.");
        var result = new float[(Edge + 1) * (Edge + 1)];
        if (stream.Length != result.Length * sizeof(float)) throw new InvalidDataException("Invalid height map size.");
        using var reader = new BinaryReader(stream);
        for (int n = 0; n < result.Length; n++) result[n] = reader.ReadSingle();
        return result;
    }

    public static float Sample(int i, int j) => heights[i + (Edge + 1) * j];

    public static float Height(float x, float z)
    {
        if (z >= Formation.Coast) return 0;
        float fx = Math.Clamp(x / Pitch, 0, Edge), fz = Math.Clamp(z / Pitch, 0, Edge);
        int i = Math.Min((int)fx, Edge - 1), j = Math.Min((int)fz, Edge - 1);
        float u = fx - i, v = fz - j;
        // Triangular interpolation on the same diagonal as the visible ground mesh.
        float corner = u > v ? Sample(i + 1, j) : Sample(i, j + 1);
        return Sample(i, j) * (1 - Math.Max(u, v)) + corner * Math.Abs(u - v) + Sample(i + 1, j + 1) * Math.Min(u, v);
    }

    public readonly record struct Cottage(int X, int Z, float Width, float Height, int Facade);
    public static ReadOnlySpan<Cottage> Cottages => cottages;
    public static ReadOnlySpan<int> Harbors => [1100, 2996];
    public static ReadOnlySpan<int> Depots => [1660, 2440];

    private static Cottage[] BuildVillages()
    {
        // The village sequence is independent of all debris and cosmetic draws.
        var random = new Random(351);
        List<Cottage> result = [];
        foreach (int center in new[] { 684, 1300, 1728, 2380, 2970, 3500 })
        {
            int lane = center % 3 == 0 ? 2510 : 1542;
            for (int i = -4; i <= 4; ++i)
            for (int side = -1; side <= 1; side += 2)
            {
                int x = center + i * 18 + random.Next(-3, 4);
                int z = lane + side * 16 + random.Next(-4, 5);
                float h = random.Next(4) == 0 ? 6 : 3.4f;
                result.Add(new(x, z, 8 + random.NextSingle() * 4, h, i));
            }
        }
        return [.. result];
    }

    // Collision proxies use compact, axis-aligned envelopes. The gantry deck has no solid wall below it.
    private readonly record struct Block(float X, float Z, float HalfX, float HalfZ, float Low, float High, bool Overhead);
    private static int Cell(float axis) => Math.Clamp((int)axis >> 6, 0, Cells - 1);

    private static Block[][] BuildBlocks()
    {
        List<Block>?[] slots = new List<Block>[Cells * Cells];
        void Put(float x, float z, float halfX, float halfZ, float bottom, float top, bool overhead = false)
        {
            var block = new Block(x, z, halfX, halfZ, bottom, top, overhead);
            // Include the clearance of the largest hull to avoid losing contact at a cell boundary.
            const int margin = 18;
            for (int i = Cell(x - halfX - margin); i <= Cell(x + halfX + margin); ++i)
            for (int j = Cell(z - halfZ - margin); j <= Cell(z + halfZ + margin); ++j)
                (slots[j * Cells + i] ??= []).Add(block);
        }
        foreach (var c in cottages)
        {
            float floor = Height(c.X, c.Z);
            Put(c.X, c.Z, c.Width * .5f, 3.55f, floor - 1.6f, floor + c.Height + 1.6f);
        }
        foreach (int x in Harbors)
        {
            int side = x < Formation.MapSize / 2 ? -1 : 1;
            foreach (int z in Depots)
            {
                float baseY = Height(x, z);
                Put(x, z, 2.42f, 2.42f, baseY - 1, baseY + 30);
                for (int i = 0; i < 5; i++)
                {
                    int sx = x + (14 + i * 10) * side;
                    float floor = Height(sx, z);
                    Put(sx, z, 4.2f, 7.7f, floor - 1.05f, floor + 4.16f);
                }
            }
            Put(x, Formation.Coast + 16, 29, 22, -1, 2.13f);
            for (int i = -3; i <= 3; ++i)
            for (int j = 0; j < 3; ++j)
                Put(x + i * 9, Formation.Coast + j * 12, 3.07f, 1.41f, 2, 4.66f);
        }

        const int mid = Formation.MapSize / 2;
        float y = Height(mid, mid);
        foreach (int side in new[] { -1, 1 })
        foreach (int end in new[] { -1, 1 })
        {
            Put(mid + side * 4, mid + end * 21, 1.4f, 1.25f, y - .4f, y + 2);
            Put(mid + side * 4, mid + end * 21, 1.4f, 1.25f, y + 2, y + 13, true);
        }
        Put(mid, mid, 2.9f, 22.4f, y + 12.3f, y + 15.5f, true);
        Put(mid, mid, 3.3f, 3.8f, y + 15.5f, y + 18.9f, true);
        Put(mid, mid, 1.38f, 1.38f, y + 18.9f, y + 40, true);
        return Array.ConvertAll(slots, slot => slot?.ToArray() ?? []);
    }

    private static ReadOnlySpan<Block> Nearby(float x, float z) => blocks[Cell(z) * Cells + Cell(x)];

    public static bool Structure(float x, float y, float z, bool demolished = false)
    {
        foreach (var b in Nearby(x, z))
            if ((!demolished || !b.Overhead) && y >= b.Low && y <= b.High &&
                MathF.Abs(x - b.X) <= b.HalfX && MathF.Abs(z - b.Z) <= b.HalfZ) return true;
        return false;
    }

    public static bool Blocked(float x, float y, float z) => y <= Height(x, z) || Structure(x, y, z);

    // The referee resolves physical contact only. A driver never receives the building list.
    internal static void ResolveFootprint(ref Motion pose, float halfX, float halfZ, bool vessel,
        float forwardX, float forwardZ)
    {
        foreach (var b in Nearby(pose.X, pose.Z))
        {
            if (b.Overhead || (vessel && b.Low > 1f)) continue;
            float dx = pose.X - b.X, dz = pose.Z - b.Z;
            float overlapX = b.HalfX + halfX - MathF.Abs(dx);
            float overlapZ = b.HalfZ + halfZ - MathF.Abs(dz);
            if (overlapX <= 0 || overlapZ <= 0) continue;
            if (overlapX < overlapZ)
            {
                pose.X = b.X + MathF.CopySign(b.HalfX + halfX, dx);
                pose.Z += MathF.CopySign(Math.Min(overlapX, pose.Speed * .06f), Math.Abs(forwardZ) > .3f ? forwardZ : dz);
            }
            else
            {
                // Allow traffic to slide along a wall without cancelling its current motion.
                // At a quay, only one of the two sides is reachable from this layer.
                if (b.Z >= Formation.Coast) dz = vessel ? 1 : -1;
                pose.Z = b.Z + MathF.CopySign(b.HalfZ + halfZ, dz);
                pose.X += MathF.CopySign(Math.Min(overlapZ, pose.Speed * .06f), Math.Abs(forwardX) > .3f ? forwardX : dx);
            }
        }
        pose.X = Math.Clamp(pose.X, 0, Formation.MapSize - .01f);
        pose.Z = vessel ? Math.Clamp(pose.Z, Formation.Coast + .01f, Formation.MapSize - .01f) :
            Math.Clamp(pose.Z, 0, Formation.Coast);
    }
}
