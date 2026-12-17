using System.Runtime.CompilerServices;
using Godot;
using Parallax.Core.Operations;

namespace Parallax.Client;

internal static partial class VehicleModels
{
    internal static Node3D OpFoil(Kind kind, Color team, Archipelago terrain)
    {
        var cache = Foil.Cache.GetOrCreateValue(terrain.Grain);
        if (!cache.TryGetValue((kind, team), out var kit))
            cache[(kind, team)] = kit = Foil.Build(kind, team, terrain);
        var root = new Node3D { Name = kind.ToString() };
        root.AddChild(new MeshInstance3D { Name = "Body", Mesh = kit.Body, MaterialOverride = kit.Paint });
        root.AddChild(new MeshInstance3D { Name = "Canopy", Mesh = kit.Panes, MaterialOverride = kit.Glass });
        return root;
    }

    private static class Foil
    {
        internal sealed record Model(Mesh Body, Mesh Panes, ShaderMaterial Paint, ShaderMaterial Glass);
        internal static readonly ConditionalWeakTable<Texture2D, Dictionary<(Kind, Color), Model>> Cache = new();
        private static readonly Color Ink = new("17202c"), Coal = new("394957"), Edge = new("586c7a"),
            Steel = new("7c9098"), Pearl = new("dce6e7"), Frost = new("aabec8"), Tint = new("214461");

        internal static Model Build(Kind kind, Color team, Archipelago terrain)
        {
            Parts body = new(), panes = new();
            var (half, width, paint) = kind switch
            {
                Kind.Jet => (6f, .73f, Frost),
                Kind.Delta => (7f, 1.12f, Steel),
                Kind.Sweep => (8f, 1.03f, new Color("92a5a9")),
                _ => throw new ArgumentOutOfRangeException(nameof(kind))
            };
            Spine(body, panes, half, width, paint, team);
            if (kind == Kind.Jet)
            {
                Collar(body, half, 0, .49f);
                Fin(body, -3.84f, 0, .32f, 1.74f, 2.61f, 0, team);
            }
            if (kind == Kind.Sweep)
                Fin(body, -5.16f, 0, .34f, 2.19f, 3.09f, 0, team);

            foreach (int side in Sides)
            {
                if (kind != Kind.Jet) Collar(body, half, .55f * side, .43f);
                Inlet(body, width, side, paint);
                switch (kind)
                {
                    case Kind.Jet:
                        // Short trapezoidal wing and a separate low tailplane.
                        Plane(body, side, paint, team,
                            [new(.48f, 2.07f, -2.63f, .02f, .204f), new(1.45f, .92f, -2.49f, .016f, .141f),
                             new(4.5f, -1.02f, -2.33f, .224f, .056f)]);
                        Plane(body, side, Steel, team,
                            [new(.4f, -3.16f, -5.23f, -.03f, .1f), new(2.32f, -4.65f, -5.83f, .16f, .041f)]);
                        break;
                    case Kind.Delta:
                        // Broad triangular planform and two canted fins, with short foreplanes.
                        Plane(body, side, paint, team,
                            [new(.7f, 3.93f, -5.91f, .04f, .26f), new(2.1f, 1.48f, -5.11f, .012f, .153f),
                             new(6.5f, -4.09f, -4.93f, -.061f, .041f)]);
                        Plane(body, side, Frost, team,
                            [new(.49f, 3.45f, 2.03f, .23f, .081f), new(2.27f, 2.32f, 1.68f, .37f, .037f)]);
                        Fin(body, -4.07f, 1.46f * side, .027f, 1.69f, 2.59f, .76f * side, team);
                        break;
                    case Kind.Sweep:
                        // Cranked outer wings, upturned tips and a high tailplane.
                        Plane(body, side, paint, team,
                            [new(.62f, 2.84f, -2.9f, .012f, .227f), new(2.22f, 1.59f, -2.37f, .051f, .153f),
                             new(6.71f, -3.61f, -5.11f, .26f, .072f), new(7f, -4.2f, -5.22f, .73f, .039f)]);
                        Plane(body, side, Frost, team,
                            [new(0, -5.69f, -7.13f, 2.27f, .084f), new(2.96f, -6.84f, -7.79f, 2.38f, .04f)]);
                        break;
                }
            }
            return new(body.Mesh(), panes.Mesh(), Coating(terrain, "air"), Coating(terrain, "air", glass: true));
        }

        private static Vector3[] Oval(float x, float y, float width, float height, float z = 0)
        {
            Vector3[] ring = new Vector3[20];
            for (int i = 0; i < ring.Length; i++)
            {
                float angle = Mathf.Tau * i / ring.Length;
                ring[i] = new(x, y + height * Mathf.Cos(angle), z + width * Mathf.Sin(angle));
            }
            return ring;
        }

        private static void Spine(Parts body, Parts panes, float h, float w, Color paint, Color team)
        {
            body.Loft([
                Oval(-h + .51f, -.041f, w * .87f, .43f), Oval(-h + .97f, -.017f, w, .51f),
                Oval(-.53f * h, 0, w, .58f), Oval(-.52f * h, 0, w, .59f),
                Oval(-.15f * h, .02f, w * 1.09f, .68f), Oval(.13f * h, .01f, w, .681f),
                Oval(.33f * h, .025f, .71f, .645f), Oval(.52f * h, .03f, .61f, .533f),
                Oval(.66f * h, .016f, .536f, .44f), Oval(.689f * h, .009f, .516f, .429f),
                Oval(.703f * h, .003f, .497f, .417f), Oval(.73f * h, -.01f, .461f, .39f),
                Oval(.86f * h, -.081f, .29f, .257f), Oval(.974f * h, -.13f, .086f, .074f),
                Oval(h, -.129f, .016f, .014f)
            ], (r, i) => r switch
            {
                0 or 2 => Edge, 8 or 10 => team, 9 => Pearl, > 10 => Coal,
                _ when i is 4 or 15 && r >= 3 => team,
                _ when i is >= 6 and <= 13 => Frost,
                _ when i is 0 or 19 => Edge,
                _ => paint
            });
            body.Loft([
                Oval(-.64f * h, .49f, .09f, .04f), Oval(-.21f * h, .61f, .27f, .18f),
                Oval(.08f * h, .633f, .357f, .229f), Oval(.32f * h, .61f, .4f, .236f)
            ], (_, i) => i is 0 or 19 ? team : Edge);

            Vector3[][] canopy =
            [
                Oval(.18f * h, .636f, .239f, .182f), Oval(.253f * h, .693f, .386f, .37f),
                Oval(.39f * h, .652f, .45f, .565f), Oval(.472f * h, .609f, .429f, .53f),
                Oval(.536f * h, .562f, .373f, .404f), Oval(.61f * h, .496f, .262f, .205f),
                Oval(.663f * h, .42f, .098f, .058f)
            ];
            panes.Loft(canopy, (_, i) => i is 0 or 19 ? new Color("32607c") : Tint);
            foreach (int r in new[] { 1, 4 })
                for (int i = 15; i < 25; ++i)
                    body.Rod(Coal, canopy[r][i % 20], canopy[r][(i + 1) % 20], .025f, 6);
            foreach (int i in new[] { 5, 15 })
                for (int r = 1; r < canopy.Length; r++)
                    body.Rod(Ink, canopy[r - 1][i], canopy[r][i], .044f, 7);
        }

        private static void Inlet(Parts p, float width, int side, Color paint)
        {
            float z = width * side;
            p.Loft([
                Oval(-2.85f, -.028f, .3f, .25f, .74f * z), Oval(-1.21f, -.09f, .4f, .46f, .92f * z),
                Oval(.86f, -.11f, .427f, .46f, z), Oval(1.23f, -.122f, .401f, .436f, z),
                Oval(1.33f, -.122f, .372f, .411f, z), Oval(1.35f, -.122f, .32f, .347f, z)
            ], (r, _) => r switch { 2 => Edge, 3 => Frost, 4 => Ink, _ => paint });
            for (int j = 0; j < 4; j++)
                p.Box(Coal, new(.43f - .126f * j, -.089f, z + side * .415f),
                    new(.042f, .271f, .025f), new Basis(Vector3.Back, -.21f));
        }

        private static void Collar(Parts p, float h, float z, float radius)
        {
            Vector3[] Rim(float dx, float scale) => Oval(-h + dx, -.065f, radius * scale, radius * scale, z);
            p.Loft([Rim(.009f, .91f), Rim(.095f, .94f), Rim(.48f, 1.11f), Rim(.55f, 1.11f),
                    Rim(.81f, 1.1f), Rim(1.81f, .97f)],
                (r, i) => r switch { 0 => Ink, 1 => i % 2 == 0 ? Coal : Edge, 2 => Steel, _ => Coal }, false);
            p.Rod(Edge, new(-h + .005f, -.065f, z), new(-h + .03f, -.065f, z), radius * .63f, 20);
            p.Rod(Ink, new(-h, -.065f, z), new(-h + .01f, -.065f, z), radius * .53f, 20);
        }

        // The same chord profile is used along the main span, tail and vertical stabilizers.
        private sealed record Station(float Span, float Front, float Rear, float Rise, float Thickness)
        {
            public Station Between(Station b, float t) => new(Mathf.Lerp(Span, b.Span, t),
                Mathf.Lerp(Front, b.Front, t), Mathf.Lerp(Rear, b.Rear, t), Mathf.Lerp(Rise, b.Rise, t),
                Mathf.Lerp(Thickness, b.Thickness, t));

            public Vector3[] Ring(int side, bool vertical)
            {
                Vector3 Point(float s, float d)
                {
                    float x = Mathf.Lerp(Rear, Front, s);
                    float y = Rise + Thickness * d;
                    return vertical ? new(x, Span, y) : new(x, y, Span * side);
                }
                return [Point(0, .1f), Point(.19f, .47f), Point(.201f, .49f), Point(.64f, 1),
                    Point(.9f, .74f), Point(.975f, .38f), Point(1, 0), Point(.986f, -.36f),
                    Point(.65f, -.78f), Point(.2f, -.36f), Point(0, -.1f)];
            }
        }

        private static void Plane(Parts p, int side, Color paint, Color team, Station[] stations)
        {
            var rings = new List<Vector3[]>();
            // Put the identification bands on the broad outboard panel, before any raised tip.
            int panel = stations.Length == 4 ? 2 : stations.Length - 1;
            for (int i = 1; i < stations.Length; i++)
            {
                var root = stations[i - 1];
                var tip = stations[i];
                rings.Add(root.Ring(side, false));
                if (i != panel) continue;
                foreach (float t in new[] { .69f, .742f, .803f, .936f })
                    rings.Add(root.Between(tip, t).Ring(side, false));
            }
            rings.Add(stations[^1].Ring(side, false));
            p.Loft([.. rings], (r, i) => (r - panel, i) switch
            {
                (_, 1 or 10) => Coal, (0 or 2, _) => team, (1, _) => Pearl,
                (_, 5 or 6) => Edge, (_, 0) => Steel, (_, >= 7) => Frost, _ => paint
            });
        }

        private static void Fin(Parts p, float x, float z, float y, float height, float chord, float cant, Color team)
        {
            var foot = new Station(y, x + chord * .55f, x - chord * .45f, z, .119f);
            var top = new Station(y + height, x - chord * .29f, x - chord * .64f, z + cant, .039f);
            float[] bands = [0, .13f, .59f, .66f, .875f, 1];
            p.Loft(bands.Select(t => foot.Between(top, t).Ring(1, true)).ToArray(),
                (r, i) => i is 1 or 10 ? Ink : r switch { 0 or 4 => Coal, 2 => Pearl, 3 => team, _ => Steel });
        }
    }

    // All nozzles on a given airframe share one draw. The aft edge of the
    // collar is the origin, so stretching the plume cannot move the hot ring.
    private static readonly ConditionalWeakTable<Mesh, Mesh> NozzleMeshes = new();

    internal static Node3D? AddJetGlow(Node3D model, Kind kind)
    {
        if (kind is not (Kind.Jet or Kind.Delta or Kind.Sweep)) return null;
        var hull = model.GetNode<MeshInstance3D>("Body").Mesh;
        var exhaust = new MeshInstance3D
        {
            Name = "JetGlow", Visible = false,
            Position = new(hull.GetAabb().Position.X - .004f, -.065f, 0),
            Mesh = NozzleMeshes.GetValue(hull, _ => NozzleGlow(kind == Kind.Jet)),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = new StandardMaterial3D
            {
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                BlendMode = BaseMaterial3D.BlendModeEnum.Add,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Disabled,
                VertexColorUseAsAlbedo = true
            }
        };
        model.AddChild(exhaust);
        return exhaust;
    }

    private static Mesh NozzleGlow(bool single)
    {
        Parts glow = new();
        void Outlet(float z, float radius)
        {
            Vector3 Point(int i, float r, float x = 0) => new Vector3(x, 0, z)
                + Vector3.Up.Rotated(Vector3.Right, Mathf.Tau * i / 20) * (r * radius);
            for (int i = 0; i < 20; i++)
            {
                glow.Quad(i % 2 == 0 ? Amber : new("d86529"), Point(i,.27f), Point(i,.52f),
                    Point(i+1,.52f), Point(i+1,.27f), Vector3.Left);
                glow.Quad(new("da742756"), Point(i,.52f), Point(i,.62f),
                    Point(i+1,.62f), Point(i+1,.52f), Vector3.Left);
            }
            Vector3[] Ring(float x, float r) => Enumerable.Range(0, 20).Select(i => Point(i,r,x)).ToArray();
            glow.Loft([Ring(0,.48f), Ring(-.102f,.395f), Ring(-.247f,.32f), Ring(-.464f,.11f)],
                (r, _) => r switch { 0 => new("fbb77b38"), 1 => new("acbeed20"), _ => new("879fd10b") });
        }
        if (single) Outlet(0, .49f);
        else foreach (int side in Sides) Outlet(.55f * side, .43f);
        return glow.Mesh();
    }

    internal static void PoseJetGlow(Node3D? exhaust, float drive, float clock, bool wreck)
    {
        if (exhaust is not MeshInstance3D glow) return;
        glow.Visible = !wreck && drive > .045f;
        if (!glow.Visible) return;
        float power = Mathf.Clamp(drive, 0, 1);
        float pulse = .962f + .038f * Mathf.Sin(clock * 17.8f);
        glow.Scale = new(.12f + .88f * power * power * pulse, 1, 1);
        if (glow.MaterialOverride is StandardMaterial3D material)
            material.AlbedoColor = new(1, 1, 1, power * pulse);
    }
}
