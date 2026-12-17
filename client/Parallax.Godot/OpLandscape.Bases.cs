using Godot;
using Parallax.Core.Operations;

namespace Parallax.Client;

// The bases are public scenery. Their silhouettes are fixed, never a count of
// aircraft or stores hidden by an observer's perspective.
internal static partial class CoastSettlements
{
    public static void HomeBases(Node3D parent, Texture2D grain)
    {
        var material = new ShaderMaterial { Shader = GD.Load<Shader>("res://CoastCottage.gdshader") };
        material.SetShaderParameter("grain", grain);
        foreach (var site in Formation.Bases()) new Barracks(site).Build(parent, material);
    }

    private sealed class Barracks(BaseSite site)
    {
        private readonly Batch mesh = new();
        private readonly Vector3 inward = site.Team == 0 ? X : -X;
        private readonly Color color = site.Team == 0 ? new("25b2c3") : new("d35632");
        private static readonly Color Frame = new("474c4a"), Roof = new("758178"), Zinc = new("bec3bc"),
            Pane = new("284052"), Cement = new("adaba1"), Ochre = new("efae42"), Red = new("a34e32");

        public void Build(Node3D parent, Material material)
        {
            switch (site.Domain)
            {
                case Domain.Air: Airfield(); break;
                case Domain.Ground: Yard(); break;
                case Domain.Sea: Quay(); break;
            }
            mesh.Mount(parent, $"{site.Domain}Base{site.Team}", material);
        }

        private void Box(Vector3 center, float width, float height, float depth, Color paint, Finish type = Finish.Steel) =>
            mesh.Block(center, X * width, Y * height, Z * depth, paint, type);

        private void Bar(Vector3 a, Vector3 b, float width, Color paint)
        {
            var axis = b - a;
            var side = axis.Cross(Math.Abs(axis.Y) > axis.Length() * .98f ? X : Y).Normalized();
            mesh.Block((a + b) * .5f, axis, side * width, axis.Cross(side).Normalized() * width, paint);
        }

        private void Hangar(Vector3 p, float scale)
        {
            mesh.Floor = p.Y;
            void Block(float x, float y, float z, float w, float h, float d, Color paint, Finish type = Finish.Steel) =>
                Box(p + (inward * x + Y * y + Z * z) * scale, w * scale, h * scale, d * scale, paint, type);
            Block(0, -4, 0, 30, 8, 36, Cement, Finish.Masonry);
            Block(0, 5.5f, 0, 30, 11, 36, Zinc);
            Block(15, 4.25f, 0, .21f, 8.5f, 31, Frame, Finish.Siding);
            Block(15, 9, 0, .65f, .47f, 36, color);
            Block(0, 10.85f, 0, 30.3f, .44f, 36.5f, Frame);
            for (int i = -5; i <= 5; i++)
            {
                Block(15.1f, 9.96f, i * 3, .12f, 1.04f, 2.74f, Pane, Finish.Glass);
                Block(15.15f, 4.25f, i * 3, .16f, 8.5f, .16f, Roof);
            }
            foreach (int s in new[] { -1, 1 })
            {
                var crown = p + Y * (14 * scale);
                var drop = (Z * (s * 18.62f) - Y * 3) * scale;
                mesh.Block(crown + drop * .5f, X * (31 * scale), Y * (.36f * scale), drop, Roof, Finish.Steel);
                var end = crown + inward * (s * 15 * scale);
                var ridge = end - Y * (3 * scale);
                mesh.Face(ridge + Z * (18 * scale), ridge - Z * (18 * scale), end, end, inward * s, Zinc, Finish.Steel);
                Block(15.5f, 1, s * 15.7f, .24f, 2, .24f, Ochre);
                Block(0, 10.1f, s * 18, 28.9f, 1, .12f, Pane, Finish.Glass);
            }
        }

        private void Tower(Vector3 p, float h)
        {
            mesh.Floor = p.Y;
            Box(p + Y * (h * .5f - 3), 6.7f, h + 6, 6.7f, Cement, Finish.Masonry);
            for (int level = 3; level < h - 2; level += 3)
                Box(p + Y * level, 6.8f, 1.3f, 6.8f, Pane, Finish.Glass);
            var top = p + Y * h;
            Box(top, 11.8f, 1, 11.8f, color);
            Box(top + Y * 1.93f, 9.6f, 2.9f, 9.6f, Pane, Finish.Glass);
            Box(top + Y * 3.62f, 11.18f, .54f, 11.18f, Frame);
            Box(top + Y * 4.08f, 7, .46f, 7, Zinc);
            for (int s = -1; s <= 1; s += 2)
            {
                for (int i = -2; i <= 2; i++)
                {
                    Box(top + Y * 1.91f + Z * (4.8f * s) + X * (i * 2.35f), .18f, 3, .25f, Frame);
                    Box(top + Y * 1.91f + X * (4.8f * s) + Z * (i * 2.35f), .25f, 3, .18f, Frame);
                }
                Box(top + Y * 1.44f + Z * (s * 5.73f), 11.6f, .08f, .08f, Zinc);
                Box(top + Y * 1.44f + X * (s * 5.73f), .08f, .08f, 11.6f, Zinc);
            }
            for (int i = 0; i < 5; i++)
                Box(top + Y * (5.3f + 2 * i), .23f, 2, .23f, i % 2 == 0 ? Red : Zinc);
            Bar(top + Y * 10.5f + Z * 2, top + Y * 10.5f - Z * 2, .22f, Frame);
        }

        private void Airfield()
        {
            var origin = new Vector3(site.X, Formation.RunwayHeight, site.Z);
            // Keep every launch lane open, even when all reserve slots are occupied.
            for (int i = -7; i <= 7; i++)
            {
                var bay = origin - inward * (site.HalfX + 32) + Z * (i * 44);
                if (i == 0) Tower(bay + inward * 13, 31);
                else Hangar(bay, i % 4 == 0 ? .84f : 1);
            }
            foreach (int s in new[] { -1, 1 })
            {
                var edge = origin + Z * (s * (site.HalfZ + 6));
                for (int i = 0; i < 48; i++)
                {
                    var post = edge + inward * (i * 25 - 100);
                    Box(post + Y * .28f, .18f, .56f, .18f, Frame);
                    Box(post + Y * .63f, .32f, .17f, .32f, i < 10 ? color : Ochre);
                }
            }
        }

        private void Yard()
        {
            Vector3 Ground(float x, float z)
            {
                var a = new Vector3(site.X, 0, site.Z + z) + inward * x;
                return a with { Y = OpLandscape.Height(a.X, a.Z) };
            }
            for (int j = -11; j <= 11; j++)
            {
                var p = Ground(-site.HalfX - 19, j * 31);
                if (j == 0) Tower(p, 18);
                else Hangar(p, .61f);
            }
            foreach (int s in new[] { -1, 1 })
            for (int j = -4; j <= 4; j++)
            {
                var station = Ground(j * 24, s * (site.HalfZ + 16));
                if (j == 0) Tower(station, 13);
                else Hangar(station, .54f);
            }
        }

        private void Quay()
        {
            var dock = new Vector3(site.X, 4, site.Z - site.HalfZ);
            mesh.Floor = dock.Y;
            Box(dock - Y * 2.14f, site.HalfX * 2 + 12, 4.28f, 64, Cement, Finish.Masonry);
            for (int i = -11; i <= 11; ++i)
            {
                Vector3 edge = dock + inward * (i * 10) + Z * 32;
                Box(edge - Y * 1.3f, .87f, 3.8f, .71f, Frame);
                Box(edge - Z * 1.72f + Y * .56f, .53f, 1.12f, .53f, Ochre);
                for (int k = 0; k < 4; k++)
                {
                    var p = dock + inward * (i * 10) + Z * (k * 4 - 25);
                    for (int j = 0; j <= (i * i + k) % 3; j++)
                    {
                        Color tint = ((i + k + j) % 4) switch { 0 => Red, 1 => color, 2 => Zinc, _ => Roof };
                        Box(p + Y * (1.32f + j * 2.64f), 8.3f, 2.62f, 2.7f, tint);
                    }
                }
            }
            for (int i = -1; i <= 1; i++)
            {
                var p = dock + Z * 18 + inward * (i * 83);
                foreach (int s in new[] { -1, 1 })
                foreach (int r in new[] { -1, 1 })
                {
                    var leg = p + X * (s * 6) + Z * (r * 6);
                    Bar(leg, leg + Y * 14, 1.14f, Ochre);
                    Bar(leg + Y * 4, leg + Y * 14 - Z * (r * 12), .5f, Ochre);
                }
                Box(p + Y * 14, 15, 1.42f, 14, Frame);
                Box(p + Y * 16.5f, 7, 4, 8, Ochre);
                Box(p + Y * 17, 7.12f, 1.97f, 8.1f, Pane, Finish.Glass);
                Box(p + Y * 19.4f + Z * 7, 2.33f, 2, 42, Ochre);
                Box(p + Y * 18.6f - Z * 11, 5, 4.6f, 6, Frame);
                Bar(p + Y * 19, p + Y * 29, 1.35f, Ochre);
                Bar(p + Y * 29, p + Y * 20 + Z * 25, .24f, Frame);
                Bar(p + Y * 29, p + Y * 20 - Z * 11, .24f, Frame);
                Box(p + Y * 13 + Z * 25, .12f, 11, .12f, Frame);
                Box(p + Y * 7 + Z * 25, 3, 1, 1, Zinc);
            }
        }
    }
}
