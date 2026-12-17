namespace Parallax.Core.Fields;

/// <summary>The sole domain check for editor placement, generated slots, planning and actual movement.</summary>
public static class FieldDomain
{
    public static bool InBounds(FieldMap map, int x, int z) => (uint)x < map.Width && (uint)z < map.Depth;
    public static bool Contains(FieldMap map, Regions regions, string layer, Cell p)
    {
        if (!InBounds(map, p.X, p.Z)) return false;
        int i = p.Z * map.Width + p.X;
        int h = map.Heights[i], water = map.SeaLevel;
        return layer switch
        {
            "ground" => map.Land[i] && regions.Ground[i] && p.Y == h,
            "surface" => !map.Land[i] && regions.Surface && p.Y == water,
            "underwater" => !map.Land[i] && regions.Underwater && p.Y > h && p.Y < water,
            "air" => regions.Air[i] && p.Y > Math.Max(water, h) && p.Y <= regions.AirCeiling,
            _ => false
        };
    }

    public static Cell At(FieldMap map, Regions regions, string layer, int x, int z, int? preferredY = null)
    {
        if (!InBounds(map, x, z)) return new(x, preferredY ?? 0, z);
        int h = map.Heights[z * map.Width + x], water = map.SeaLevel;
        return new(x, layer switch
        {
            "ground" => h,
            "surface" => water,
            "underwater" => Math.Max(h + 1, Math.Min(water - 1, preferredY ?? water - 2)),
            "air" => Math.Max(Math.Max(h, water) + 1, Math.Min(regions.AirCeiling, preferredY ?? water + 12)),
            _ => 0
        }, z);
    }
}
