using Godot;

namespace Parallax.Client;

internal static partial class Forest
{
    // A branch is a small cutout, not an entire tree. The last band is solid for the woody stems.
    private const int Side = 256;
    private const int Crown = 224;
    private const float Cutoff = .41f;

    private static StandardMaterial3D Foliage(bool needles)
    {
        var random = new Random(needles ? 21 : 57);
        var pixels = new byte[Side * Side * 4];
        float Range(float low, float high) => Mathf.Lerp(low, high, random.NextSingle());

        void Dab(Vector2 center, float radius, float shade)
        {
            int d = Mathf.CeilToInt(radius);
            int x0 = Mathf.RoundToInt(center.X), y0 = Mathf.RoundToInt(center.Y);
            for (int y = -d; y <= d; y++)
            for (int x = -d; x <= d; x++)
            {
                int px = x0 + x, py = y0 + y;
                if (px < 2 || px >= Side - 2 || py < 2 || py >= Crown || x * x + y * y > radius * radius) continue;
                int offset = 4 * (py * Side + px);
                byte v = (byte)Mathf.Clamp(shade + (x - y) * 4, 0, 255);
                pixels[offset] = pixels[offset + 1] = pixels[offset + 2] = v;
                pixels[offset + 3] = 255;
            }
        }

        void Stroke(Vector2 a, Vector2 b, float radius, float shade)
        {
            int steps = Mathf.CeilToInt(a.DistanceTo(b));
            for (int k = 0; k <= steps; k++) Dab(a.Lerp(b, k / (float)Math.Max(1, steps)), radius, shade);
        }

        var basePoint = new Vector2(Side / 2, Crown - 1);
        var tip = new Vector2(Side / 2 + 6, 8);
        Stroke(basePoint, tip, 2, 138);
        for (int i = 0; i < 35; i++)
        {
            float t = (i + Range(.2f, .8f)) / 35;
            float sign = i % 2 == 0 ? -1 : 1;
            float radius = needles ? 107 * (1 - t * t) : 93 * Mathf.Sqrt(1 - Mathf.Pow(2 * t - 1, 2));
            var origin = basePoint.Lerp(tip, t * .92f);
            var end = origin + new Vector2(sign * radius * Range(.61f, 1), -Range(20, 56) * (1 - t * .55f));
            Stroke(origin, end, 1.5f, 142);
            var tangent = (end - origin).Normalized();
            for (int k = 0; k < 14; k++)
            {
                var p = origin.Lerp(end, k / 14f);
                var direction = tangent.Rotated((k % 2 == 0 ? -1 : 1) * Range(.48f, 1.2f));
                var q = p + direction * Range(8, 24);
                var tone = Range(148, 220) + t * 26;
                Stroke(p, q, 1, tone);
                for (int j = 0; j < 7; j++)
                {
                    var center = p.Lerp(q, random.NextSingle());
                    var v = direction.Rotated(Range(-1.25f, 1.25f));
                    float light = tone + Range(-32, 36);
                    if (needles) Stroke(center, center + v * Range(4, 11), 1, light);
                    else Stroke(center, center + v * Range(2, 5), Range(1.8f, 3.6f), light);
                }
            }
        }
        Array.Fill(pixels, (byte)255, Side * (Crown + 8) * 4, Side * (Side - Crown - 8) * 4);
        using var texture = Image.CreateFromData(Side, Side, false, Image.Format.Rgba8, pixels);
        texture.FixAlphaEdges();
        texture.GenerateMipmaps(false, true, Cutoff);
        return new StandardMaterial3D
        {
            AlbedoTexture = ImageTexture.CreateFromImage(texture),
            CullMode = BaseMaterial3D.CullModeEnum.Disabled, VertexColorUseAsAlbedo = true,
            VertexColorIsSrgb = true, Roughness = 1, MetallicSpecular = 0,
            DiffuseMode = BaseMaterial3D.DiffuseModeEnum.LambertWrap,
            SpecularMode = BaseMaterial3D.SpecularModeEnum.Disabled,
            Transparency = BaseMaterial3D.TransparencyEnum.AlphaScissor,
            AlphaScissorThreshold = Cutoff,
            TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmaps
        };
    }
}
