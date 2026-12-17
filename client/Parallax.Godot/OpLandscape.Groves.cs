using Godot;

namespace Parallax.Client;

internal static partial class Forest
{
    // Keep the manoeuvring ground open. Hedges are ankle to waist high, while
    // mature trees follow the coast path and the steep hills beyond the plain.
    internal static ImageTexture OperationGrove(Node3D root, Node3D oldGrowth, List<ShaderMaterial> wind)
    {
        var deciduous = Foliage(false);
        var conifer = Foliage(true);
        wind.Add(deciduous);
        wind.Add(conifer);
        var pine = new PlantMesh().Build(Kind.Pine, false, conifer);
        var beech = new PlantMesh().Build(Kind.Beech, false, deciduous);
        var scrub = new PlantMesh().Build(Kind.Shrub, true, deciduous);
        var shade = new CanopyShade(4112, 2576);
        var rng = new Random(8752);
        float R(float a, float b) => Mathf.Lerp(a, b, rng.NextSingle());
        var cells = new Dictionary<(int X, int Z, Kind Species, bool Cleared), List<Plant>>();

        void Grow(float x, float z, Kind type, float scale)
        {
            float y = OpLandscape.Height(x, z);
            if (y < 2.2f || Math.Abs(z - 2048) < 7 || x < 0 || x > 4096) return;
            var cell = ((int)(x / 256), (int)(z / 256), type, OpLandscape.Clearance(x, z));
            if (!cells.TryGetValue(cell, out var list)) cells.Add(cell, list = []);
            float tall = R(.82f, 1.23f);
            var frame = new Basis(Vector3.Up, R(0, Mathf.Tau)).ScaledLocal(new Vector3(scale, tall * scale, scale));
            var tint = new Color(R(.78f,1f), R(.78f,.99f), R(.74f,1f));
            list.Add(new(new(frame, new Vector3(x, y - .12f * scale, z)), tint));
        }

        for (int cluster = 0; cluster < 167; cluster++)
        {
            float x = R(100, 3996), z = R(200, 1530);
            var species = rng.Next(3) == 0 ? Kind.Beech : Kind.Pine;
            for (int j = 0; j < 10; j++) Grow(x + R(-38,38), z + R(-25,25), species, R(.66f, 1.29f));
        }
        for (int group = 0; group < 75; group++)
        {
            float x = R(250, 3846), z = rng.Next(2) == 0 ? R(1600, 1660) : R(2420, 2490);
            var species = rng.Next(4) == 0 ? Kind.Pine : Kind.Beech;
            for (int j = 0; j < 7; j++) Grow(x + R(-24,24), z + R(-12,12), species, R(.54f, 1.07f));
        }
        for (int cluster = 0; cluster < 216; cluster++)
        {
            float x = R(870, 3226), z = R(1720, 2370);
            if (Math.Abs(x - 2048) < 50 && Math.Abs(z - 2048) < 50) continue;
            for (int j = 0; j < 7; j++)
                Grow(x + R(-6,6), z + R(-1,1), Kind.Shrub, R(.22f, .51f));
        }
        foreach (var (cell, list) in cells)
        {
            bool bush = cell.Species == Kind.Shrub;
            var mesh = bush ? scrub : cell.Species == Kind.Pine ? pine : beech;
            shade.Stamp(list, bush ? 1.52f : 5.15f, bush ? .31f : .48f);
            var box = new Aabb(list[0].Transform.Origin, Vector3.Zero);
            foreach (var plant in list) box = box.Expand(plant.Transform.Origin);
            box = box.Grow(6);
            box.Size += Vector3.Up * (bush ? 1 : 25);
            Batch(cell.Cleared ? oldGrowth : root, mesh, list, box, 0, bush ? 332 : 0);
        }
        return shade.Texture();
    }
}
