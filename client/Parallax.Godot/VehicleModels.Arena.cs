using System.Runtime.CompilerServices;
using Godot;

namespace Parallax.Client;

internal static partial class VehicleModels
{
    // The bib and the short card flourish share one opaque surface per actor. Geometry is
    // common to all teams and numbers. Only the projected presentation updates its material.
    private static readonly ConditionalWeakTable<Shader, Dictionary<(string, int), Mesh>> ArenaMeshes = new();
    private static readonly ConditionalWeakTable<Node3D, ArenaDisplay> ArenaDisplays = new();
    private static readonly Color[] ArenaStripes =
    [
        new("ffb550"), new("70e1ef"), new("bcdd66"), new("ff829f"), new("af9aff"),
        new("57d8ac"), new("ff834f"), new("739dff"), new("f8e475"), new("f4f7e5")
    ];
    // Seven segments in clockwise order from the top, centre last.
    private static readonly int[] BibNumbers = [0x3f, 0x06, 0x5b, 0x4f, 0x66, 0x6d, 0x7d, 0x07, 0x7f, 0x6f];

    private sealed class ArenaDisplay(ShaderMaterial material, string? mount)
    {
        private Node3D? joint;
        private Vector4 last = new(1, 0, 0, 0);

        public void Pose(Node3D kit, Vector4 state)
        {
            // Follow only a sibling within this display model, after March / SailShip / AnimateMarine.
            if (mount != null)
            {
                joint ??= kit.GetParent()?.GetNodeOrNull<Node3D>(mount);
                if (joint != null) kit.Transform = joint.Transform;
            }
            if (state == last) return;
            material.SetShaderParameter("round_state", state);
            last = state;
        }
    }

    internal static Node3D ArenaKit(string shape, Color team, int style, int accent)
    {
        style = Math.Clamp(style, 0, 9);
        accent = Math.Clamp(accent, 0, 9);
        var shader = GD.Load<Shader>("res://VehicleModels.Arena.gdshader");
        var cache = ArenaMeshes.GetOrCreateValue(shader);
        if (!cache.TryGetValue((shape, accent), out var mesh))
            cache[(shape, accent)] = mesh = ArenaBibs(shape, accent);
        var finish = new ShaderMaterial { Shader = shader };
        finish.SetShaderParameter("team", team);
        finish.SetShaderParameter("stripe", ArenaStripes[accent]);
        finish.SetShaderParameter("digits", new Vector2I(BibNumbers[style], BibNumbers[accent]));
        // Local origin and size of the confetti. Keep underwater effects low on the pod.
        Vector4 halo = shape switch
        {
            "infantry" => new(0, .69f, 0, .61f),
            "tank" or "carrier" => new(0, 2.17f, 0, 2.38f),
            "jet" => new(-1, 1.15f, 0, 3.49f),
            "vtol" => new(0, .42f, 0, 1.99f),
            "ship" => new(-8.74f, 3.4f, 0, 4.02f),
            "boat" => new(-1.3f, 2.36f, 0, 2.14f),
            "sub" => new(-.39f, -.17f, 0, 1.16f),
            _ => new(0, 1.67f, 0, 1.69f)
        };
        finish.SetShaderParameter("halo", halo);
        var center = new Vector3(halo.X, halo.Y, halo.Z);
        var extent = Vector3.One * (halo.W * 1.55f);
        var kit = new MeshInstance3D
        {
            Name = "ArenaKit", Mesh = mesh, MaterialOverride = finish,
            CustomAabb = mesh.GetAabb().Merge(new Aabb(center - extent, 2 * extent)),
            VisibilityRangeEnd = shape == "infantry" ? 64 : shape == "ship" ? 228 : 138,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        };
        string? mount = shape switch
        {
            "infantry" => "Body",
            "boat" or "sub" or "ship" => "FloatingBody",
            _ => null
        };
        ArenaDisplays.Add(kit, new ArenaDisplay(finish, mount));
        return kit;
    }

    internal static void PoseArenaKit(Node3D kit, float phase, float hpRatio, int action, bool offline)
    {
        if (!ArenaDisplays.TryGetValue(kit, out var display)) return;
        if (offline || action is < 1 or > 4 || phase >= 2) action = 0;
        display.Pose(kit, new(Mathf.Clamp(hpRatio, 0, 1), action == 0 ? 0 : Mathf.Max(0, phase),
            action, offline ? 1 : 0));
    }

    private static Mesh ArenaBibs(string shape, int emblem)
    {
        Parts p = new();
        // Alpha encodes the layer in VehicleModels.Arena.gdshader. All surfaces stay opaque.
        Color seam = new("242b2f"), screen = new("10191e");
        Color team = new(0, 0, 0, .85f), accent = new(0, 0, 0, .70f);
        void Bib(Vector3 at, Basis basis, float size)
        {
            Vector3 At(float x, float y, float z) => at + basis * new Vector3(x, y, z) * size;
            void Face(Color tint, float x, float y, float w, float h, float z, float skew = 0) =>
                p.Quad(tint, At(x - w, y - h, z), At(x + w, y - h, z),
                    At(x + w + skew, y + h, z), At(x - w + skew, y + h, z), basis.Z);

            // Enamel plate, backlit numerals and a small detachable charm in a contrasting bezel.
            p.Box(seam, at, new Vector3(1, .52f, .062f) * size, basis);
            Face(team, 0, 0, .483f, .243f, .033f);
            Face(screen, .07f, 0, .29f, .226f, .036f);
            Face(seam, -.35f, 0, .118f, .145f, .036f);
            Face(accent, -.35f, -.193f, .117f, .024f, .038f);
            Face(accent, -.35f, .193f, .117f, .024f, .038f);
            Face(accent, .449f, -.115f, .025f, .115f, .038f, -.054f);
            Face(accent, .395f, .115f, .025f, .115f, .038f, .054f);
            Face(Ivory, .457f, 0, .013f, .028f, .038f);
            ArenaCharm(p, At(-.35f, 0, .043f), basis, size * .096f, emblem, accent);
            foreach (int side in Sides)
            {
                float x = .07f + side * .123f;
                void Segment(int index, float dx, float y, bool horizontal)
                {
                    var code = new Color(index / 8f, side > 0 ? 1 : 0, 0, .55f);
                    Face(code, x + dx, y, horizontal ? .076f : .019f,
                        horizontal ? .019f : .049f, .041f);
                }
                Segment(0, 0, .174f, true);
                Segment(1, .074f, .107f, false);
                Segment(2, .074f, -.027f, false);
                Segment(3, 0, -.094f, true);
                Segment(4, -.074f, -.027f, false);
                Segment(5, -.074f, .107f, false);
                Segment(6, 0, .04f, true);
            }
            for (int i = 0; i < 8; i++)
                Face(new Color(i / 8f, 0, 0, .4f), .07f + (i - 3.5f) * .06f, -.173f, .025f, .022f, .041f);
        }
        // Local +Z is the printed face. Each plate faces away from its mounting surface.
        var top = new Basis(Vector3.Back, Vector3.Right, Vector3.Up);
        var rear = new Basis(Vector3.Up, -Mathf.Pi / 2);
        void SidesAt(float x, float y, float z, float size, float rake = 0)
        {
            foreach (int side in Sides)
            {
                var facing = side > 0 ? Basis.Identity : new Basis(Vector3.Up, Mathf.Pi);
                Bib(new(x, y, z * side), new Basis(Vector3.Right, rake * side) * facing, size);
            }
        }
        switch (shape)
        {
            case "infantry":
                Bib(new(.187f, .408f, 0), new Basis(Vector3.Up, Mathf.Pi / 2), .219f);
                Bib(new(-.319f, .465f, 0), new Basis(Vector3.Back, -.22f) * rear, .215f);
                foreach (int side in Sides)
                    p.Box(accent, new(-.004f, .572f, .129f * side), new(.09f, .033f, .047f),
                        new Basis(Vector3.Back, -.107f));
                break;
            case "tank":
                SidesAt(-.47f, 1.975f, 1.552f, .776f);
                Bib(new(-2.759f, 1.639f, -.247f), top, 1.14f);
                break;
            case "carrier":
                SidesAt(-.35f, 1.575f, 1.477f, .662f);
                Bib(new(-3.247f, 1.86f, 0), rear, .889f);
                break;
            case "jet":
            case "vtol":
                foreach (int side in Sides)
                {
                    bool jet = shape == "jet";
                    var center = jet ? new Vector3(-1.62f, .142f, 3.12f * side)
                        : new Vector3(-.115f, .156f, 1.069f * side);
                    var rake = new Basis(Vector3.Right, (jet ? .061f : -.028f) * side);
                    Bib(center, rake * top, jet ? 1.23f : .732f);
                    // A second race number faces down for observers beneath the wings.
                    center.Y = jet ? -.018f : -.032f;
                    Bib(center, new Basis(-Vector3.Back, Vector3.Right, Vector3.Down), jet ? 1.11f : .692f);
                }
                break;
            case "ship":
                SidesAt(-.75f, 1.49f, 3.346f, 2.59f);
                Bib(new(-9.62f, 2.375f, 0), top, 2.88f);
                break;
            case "boat":
                SidesAt(.056f, .526f, 1.448f, 1.023f, .194f);
                Bib(new(-2.383f, 2.497f, 0), new Basis(Vector3.Back, .051f) * top, 1.384f);
                break;
            case "sub":
                SidesAt(-.29f, -.04f, 1.176f, .597f);
                foreach (int side in Sides)
                foreach (int end in Sides)
                    p.Box(seam, new(-.29f + end * .195f, -.04f, side * 1.132f), new(.058f, .235f, .062f));
                break;
            default:
                SidesAt(.222f, .846f, .918f, .763f);
                Bib(new(1.68f, 1.253f, 0), top, .913f);
                break;
        }
        // Small folded paper diamonds, expanded by the vertex shader only during a card cue.
        for (int i = 0; i < 12; i++)
            p.Box(new Color(i / 12f, 0, 0, .1f), Vector3.Zero, new(.044f, .061f, .014f),
                new Basis(Vector3.Back, .75f));
        return p.Mesh();
    }

    // Local linework follows the public accent index, including the terminal's default crest
    // when no charm was selected. The strokes are part of the same mesh as the score strip.
    private static void ArenaCharm(Parts p, Vector3 center, Basis axes, float scale, int emblem, Color color)
    {
        Vector3 At(Vector2 v) => center + scale * (v.X * axes.X + v.Y * axes.Y);
        void Stroke(Vector2 a, Vector2 b)
        {
            var tip = (b - a).Normalized() * .123f;
            var side = new Vector2(tip.Y, -tip.X);
            p.Quad(color, At(a - side - tip), At(a + side - tip), At(b + side + tip), At(b - side + tip), axes.Z);
        }
        void Trace(params Vector2[] path)
        {
            for (int i = 1; i < path.Length; i++) Stroke(path[i - 1], path[i]);
        }
        static Vector2 Ray(int i, int count) => Vector2.Up.Rotated(i * Mathf.Tau / count);
        switch (emblem)
        {
            case 0: // Sun
                for (int i = 0; i < 8; i++)
                {
                    Stroke(Ray(i, 8) * .43f, Ray(i + 1, 8) * .43f);
                    Stroke(Ray(i, 8) * .78f, Ray(i, 8) * .94f);
                }
                break;
            case 1: // Dew
                Trace(new(0, 1), new(.7f, 0), new(.58f, -.62f), new(0, -.95f), new(-.58f, -.62f),
                    new(-.7f, 0), new(0, 1));
                Stroke(new(-.32f, -.17f), new(-.21f, -.42f));
                break;
            case 2: // Sprout
                foreach (int s in Sides)
                    Trace(new(0, -.15f), new(.78f * s, .21f), new(.92f * s, .81f),
                        new(.37f * s, .68f), new(0, -.15f));
                Stroke(new(0, -.15f), new(0, -.9f));
                break;
            case 3: // Mirrors
                foreach (int s in Sides)
                    Trace(new(.25f * s, .48f), new(.9f * s, .9f), new(.9f * s, -.9f),
                        new(.25f * s, -.48f), new(.25f * s, .48f));
                break;
            case 4: // Prism
                Trace(new(0, -.97f), new(.94f, .26f), new(.49f, .83f), new(-.49f, .83f),
                    new(-.94f, .26f), new(0, -.97f));
                Stroke(new(-.92f, .26f), new(.92f, .26f));
                Stroke(new(0, .25f), new(0, -.9f));
                break;
            case 5: // Star
                for (int i = 0; i < 5; i++) Stroke(-Ray(i, 5), -Ray(i + 2, 5));
                break;
            case 6: // Ember
                Trace(new(-.3f, 1), new(.37f, .28f), new(.68f, .59f), new(.77f, -.32f),
                    new(.35f, -.91f), new(-.32f, -.91f), new(-.78f, -.3f), new(-.3f, 1));
                Stroke(new(-.18f, -.49f), new(.02f, -.08f));
                break;
            case 7: // Bow
                foreach (int s in Sides)
                {
                    Trace(new(0, 0), new(.8f * s, .82f), new(.85f * s, .11f), new(0, 0));
                    Stroke(new(0, 0), new(.59f * s, -.93f));
                }
                break;
            case 8: // Hourglass
                Trace(new(-.68f, .91f), new(.68f, .91f), new(-.68f, -.91f), new(.68f, -.91f),
                    new(-.68f, .91f));
                break;
            case 9: // Crystal
                for (int i = 0; i < 6; i++)
                {
                    var arm = Ray(i, 6);
                    Stroke(Vector2.Zero, arm);
                    foreach (int s in Sides)
                        Stroke(arm * .55f, arm * .55f + arm.Rotated(.84f * s) * .34f);
                }
                break;
        }
    }
}
