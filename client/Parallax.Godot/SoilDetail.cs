using Godot;

namespace Parallax.Client;

/// <summary>One seamless patch of grit, flattened pebbles and straw for a camera a few centimetres
/// above the road. All scales are in texels, 256 per metre. No geometry used for picking is changed.</summary>
internal static class SoilDetail
{
    private const int Size = 1024;
    private static readonly Lazy<byte[]> Samples = new(Build);
    private static WeakReference<ImageTexture>? cached;

    public static ImageTexture Get()
    {
        if (cached != null && cached.TryGetTarget(out var tile) && GodotObject.IsInstanceValid(tile)) return tile;
        using var map = Image.CreateFromData(Size, Size, false, Image.Format.Rgba8, Samples.Value);
        map.GenerateMipmaps();
        tile = ImageTexture.CreateFromImage(map);
        cached = new(tile);
        return tile;
    }

    private static int Index(int x, int z) => (x & (Size - 1)) + Size * (z & (Size - 1));
    private static byte Encode(float fraction) => (byte)Math.Clamp((int)(fraction * 255 + .5f), 0, 255);

    private static byte[] Build()
    {
        var rng = new Random(35182);
        var height = new float[Size * Size];
        var pigment = new byte[Size * Size];
        var kind = new byte[Size * Size];
        for (int i = 0; i < height.Length; i++)
        {
            float fine = rng.NextSingle();
            height[i] = .43f * fine;
            pigment[i] = Encode(.37f + fine * .24f);
        }
        // Stamp short, irregular shapes into a torus. Larger stones are flatter at the top.
        for (int k = 0; k < 37000; k++)
        {
            int x = rng.Next(Size), z = rng.Next(Size);
            bool straw = k % 4 == 0;
            float t = rng.NextSingle(), angle = MathF.Tau * rng.NextSingle();
            float ux = MathF.Cos(angle), uz = MathF.Sin(angle);
            float a = straw ? 3 + 9 * t : 1.05f + 6.9f * t * t * t;
            float b = straw ? .43f + .65f * rng.NextSingle() : a * (.46f + .51f * rng.NextSingle());
            float rise = straw ? .65f : b * (.32f + .65f * rng.NextSingle());
            float luminosity = (straw ? .54f : .25f) + rng.NextSingle() * (straw ? .38f : .53f);
            float skew = .34f * (rng.NextSingle() - .5f);
            int r = (int)MathF.Ceiling(a + 1);
            for (int j = -r; j <= r; j++)
            for (int i = -r; i <= r; i++)
            {
                float u = (i * ux + j * uz) / a;
                float v = (j * ux - i * uz) / b + u * u * skew;
                float d = u * u + v * v + skew * u;
                if (d > 1.2f) continue;
                int at = Index(x + i, z + j);
                float radius = 1 - d + (height[at] - .22f) * .62f;
                if (radius < .0f) continue;
                float top = .26f + rise * MathF.Min(.91f, MathF.Sqrt(radius));
                if (height[at] > top) continue;
                height[at] = top;
                pigment[at] = Encode(luminosity * (.8f + .24f * radius));
                kind[at] = straw ? (byte)255 : (byte)118;
            }
        }

        // XY encode the local normal, B carries albedo and contact shading, A selects the pigment.
        var data = new byte[4 * Size * Size];
        for (int j = 0; j < Size; j++)
        for (int i = 0; i < Size; i++)
        {
            int k = Index(i, j);
            float left = height[Index(i - 1, j)], right = height[Index(i + 1, j)];
            float front = height[Index(i, j - 1)], back = height[Index(i, j + 1)];
            float dx = (left - right) * .5f, dz = (front - back) * .5f;
            float weight = .5f / MathF.Sqrt(1 + dx * dx + dz * dz);
            float occlusion = Math.Clamp((left + right + front + back - 4 * height[k]) * .17f, 0, .58f);
            data[k * 4] = Encode(.5f + dx * weight);
            data[k * 4 + 1] = Encode(.5f + dz * weight);
            data[k * 4 + 2] = (byte)(pigment[k] * (1 - occlusion));
            data[k * 4 + 3] = kind[k];
        }
        return data;
    }
}
