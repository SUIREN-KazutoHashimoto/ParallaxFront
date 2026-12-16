using Godot;

namespace Parallax.Client;

internal static partial class Forest
{
    // One spray per cutout. The last band is solid for woody stems.
    private const int Side = 512;
    private const int Crown = 448;
    private const float Cutoff = .42f;
    private static readonly WeakReference<ImageTexture>?[] Patterns = new WeakReference<ImageTexture>?[2];

    private static ShaderMaterial Foliage(bool needles)
    {
        var material = new ShaderMaterial { Shader = GD.Load<Shader>("res://Canopy.gdshader") };
        ref var cached = ref Patterns[needles ? 1 : 0];
        if (cached == null || !cached.TryGetTarget(out var texture) || !GodotObject.IsInstanceValid(texture))
        {
            texture = BranchPattern(needles);
            cached = new(texture);
        }
        material.SetShaderParameter("pattern", texture);
        return material;
    }

    private static ImageTexture BranchPattern(bool needles)
    {
        var random = new Random(needles ? 21 : 57);
        var pixels = new byte[Side * Side * 4];
        float Range(float low, float high) => Mathf.Lerp(low, high, random.NextSingle());

        // Pigment, foliage mask and warmth are linear data. A small variation across the
        // midrib gives individual leaves a folded surface in oblique sunlight.
        void Pixel(int x, int y, float light, float warmth, bool leaf)
        {
            if (x < 2 || x >= Side - 2 || y < 2 || y >= Crown) return;
            int offset = 4 * (y * Side + x);
            pixels[offset] = (byte)Mathf.Clamp(light, 0, 255);
            pixels[offset + 1] = leaf ? (byte)255 : (byte)0;
            pixels[offset + 2] = (byte)Mathf.Clamp(warmth, 0, 255);
            pixels[offset + 3] = 255;
        }

        void Stroke(Vector2 a, Vector2 b, float width, float light, bool needle = false)
        {
            int steps = Math.Max(1, Mathf.CeilToInt(a.DistanceTo(b) * 1.4f));
            for (int k = 0; k <= steps; k++)
            {
                float f = k / (float)steps;
                var p = a.Lerp(b, f);
                float radius = Math.Max(.6f, width * (1 - f * .62f));
                int d = Mathf.CeilToInt(radius);
                int x0 = Mathf.RoundToInt(p.X), y0 = Mathf.RoundToInt(p.Y);
                for (int y = -d; y <= d; y++)
                for (int x = -d; x <= d; x++)
                    if (x * x + y * y <= radius * radius)
                        Pixel(x0 + x, y0 + y, light + (x - y) * 5 + f * 19, 122, needle);
            }
        }

        void Leaf(Vector2 root, Vector2 direction, float light)
        {
            float length = Range(6.4f, 17.5f);
            float width = length * Range(.14f, .37f);
            float warmth = Range(42, 194);
            var center = root + direction * (.5f * length);
            int d = Mathf.CeilToInt(length * .63f);
            int x0 = Mathf.RoundToInt(center.X), y0 = Mathf.RoundToInt(center.Y);
            for (int y = -d; y <= d; y++)
            for (int x = -d; x <= d; x++)
            {
                float along = (direction.X * x + direction.Y * y) * 2 / length;
                float across = (direction.X * y - direction.Y * x) / width;
                float span = 1 - along * along;
                if (span < 0 || Mathf.Abs(across) > span * (1 - .17f * along)) continue;
                float fold = Mathf.Abs(across) < .09f ? 22 : across < 0 ? -30 : 8;
                Pixel(x0 + x, y0 + y, light + fold + 19 * along, warmth, true);
            }
        }

        var basePoint = new Vector2(Side / 2, Crown - 1);
        var tip = new Vector2(Side / 2 + 12, 19);
        Stroke(basePoint, tip, 4.2f, 110);
        int count = needles ? 31 : 18;
        for (int i = 0; i < count; i++)
        {
            float t = (i + Range(.12f, .87f)) / count;
            float sign = i % 2 == 0 ? -1 : 1;
            float radius = needles ? 212 * (1 - t * t) : 203 * Mathf.Sqrt(1 - Mathf.Pow(2 * t - 1, 2));
            var origin = basePoint.Lerp(tip, t * .94f);
            var end = origin + new Vector2(sign * radius * Range(.55f, 1), -Range(40, 118) * (1 - t * .55f));
            Stroke(origin, end, needles ? 2.3f : 2.9f, 116);
            var tangent = (end - origin).Normalized();
            int branches = needles ? 12 : 9;
            for (int k = 0; k < branches; k++)
            {
                var p = origin.Lerp(end, (k + .6f) / branches);
                var direction = tangent.Rotated((k % 2 == 0 ? -1 : 1) * Range(.48f, 1.2f));
                var q = p + direction * Range(19, needles ? 52 : 63);
                float tone = Range(103, 200) + t * 33;
                Stroke(p, q, 1.4f, 113);
                int blades = needles ? 13 : 9;
                for (int j = 0; j < blades; j++)
                {
                    var center = p.Lerp(q, (j + random.NextSingle()) / blades);
                    float angle = (j % 2 == 0 ? -1 : 1) * Range(.28f, 1.48f);
                    var v = direction.Rotated(angle);
                    float light = tone + Range(-25, 24);
                    if (needles) Stroke(center, center + v * Range(10, 24), Range(1.1f, 2.1f), light, true);
                    else Leaf(center, v, light);
                }
            }
        }
        Array.Fill(pixels, (byte)255, Side * (Crown + 8) * 4, Side * (Side - Crown - 8) * 4);
        using var texture = Image.CreateFromData(Side, Side, false, Image.Format.Rgba8, pixels);
        texture.FixAlphaEdges();
        texture.GenerateMipmaps(false, true, Cutoff);
        return ImageTexture.CreateFromImage(texture);
    }
}
