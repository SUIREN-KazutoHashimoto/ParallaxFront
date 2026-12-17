using Godot;

namespace Parallax.Client;

internal static partial class VehicleModels
{
    private static readonly Color Rescue = new("e85e25"), Sunflower = new("f4c335"),
        MarineBlue = new("233947"), Deck = new("bbb6a4"), SeaGlass = new("397595");

    public static Node3D Marine(bool submerged, Color team, Texture2D grain)
    {
        var root = new Node3D { Name = submerged ? "ObservationPod" : "SurveyLaunch" };
        var hull = new Node3D { Name = "FloatingBody" };
        root.AddChild(hull);
        Parts paint = new(), windows = new();
        if (submerged) ObservationPod(paint, windows, team);
        else SurveyLaunch(paint, windows, team);

        var shader = GD.Load<Shader>("res://Brushwork.gdshader");
        var finish = new ShaderMaterial { Shader = shader };
        finish.SetShaderParameter("grain", grain);
        var glass = new ShaderMaterial { Shader = shader };
        glass.SetShaderParameter("grain", grain);
        glass.SetShaderParameter("glass", true);
        var screws = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            Mesh = Propeller().Mesh(), InstanceCount = 2
        };
        hull.AddChild(new MultiMeshInstance3D { Name = "Propellers", Multimesh = screws, MaterialOverride = finish });
        hull.AddChild(new MeshInstance3D { Name = "Hull", Mesh = paint.Mesh(), MaterialOverride = finish });
        hull.AddChild(new MeshInstance3D { Name = "Windows", Mesh = windows.Mesh(), MaterialOverride = glass });
        AnimateMarine(root, submerged, 0, false);
        return root;
    }

    private static Vector3 PropellerCenter(bool submerged, int side) =>
        submerged ? new(-1.633f, -.039f, .941f * side) : new(-4.314f, -.254f, .586f * side);

    public static void AnimateMarine(Node3D model, bool submerged, double seconds, bool moving,
        float drive = 0, float swing = 0)
    {
        // The outer transform belongs to the board. Derive all local motion from display time.
        var hull = model.GetChild<Node3D>(0);
        float t = (float)seconds;
        float phase = model.Position.X * .031f + model.Position.Z * .064f;
        float wave = Mathf.Sin(t * 1.67f + phase);
        float ripple = Mathf.Sin(t * 2.49f - phase * .7f);
        float heave = submerged ? .036f * Mathf.Sin(t * .99f + phase) : .071f * wave + .021f * ripple;
        float roll = .026f * Mathf.Sin(t * 1.13f + phase) - swing * (submerged ? .091f : .073f);
        float pitch = submerged ? .008f * wave : .018f * wave - .008f * ripple + .031f * drive;
        hull.Position = Vector3.Up * heave;
        hull.Rotation = new(roll, 0, pitch);
        var screws = hull.GetChild<MultiMeshInstance3D>(0).Multimesh;
        float spin = moving ? (float)(seconds * 1.43 % 1 * Math.Tau) : 0;
        foreach (int s in Sides)
            screws.SetInstanceTransform(s < 0 ? 0 : 1,
                new Transform3D(new Basis(Vector3.Right, s * (spin + .37f)), PropellerCenter(submerged, s)));
    }

    private static Parts Propeller()
    {
        Parts p = new();
        p.Rod(Alloy, new(-.085f, 0, 0), new(.205f, 0, 0), .054f, 12);
        for (int i = 0; i < 3; i++)
        {
            var twist = new Basis(Vector3.Right, i * Mathf.Tau / 3) * new Basis(Vector3.Up, .35f);
            p.Box(Sand, twist * new Vector3(0, .125f, 0), new(.03f, .189f, .078f), twist);
        }
        return p;
    }

    // A hollow ring in a transverse or longitudinal plane, also used for the striped lifebuoys.
    private static void MarineRing(Parts p, Vector3 center, bool transverse, float radius, float tube,
        Color color, bool stripes = false)
    {
        var axis = transverse ? Vector3.Right : Vector3.Back;
        Vector3 Direction(int i) => Vector3.Up.Rotated(axis, i * Mathf.Tau / 24);
        Vector3 Point(int i, int j)
        {
            float angle = j * Mathf.Tau / 8;
            return center + Direction(i) * (radius + tube * Mathf.Cos(angle)) + axis * (tube * Mathf.Sin(angle));
        }
        for (int i = 0; i < 24; i++)
        {
            var mid = center + (Direction(i) + Direction(i + 1)) * (radius / 2);
            var tint = stripes && i % 6 < 2 ? Ivory : color;
            for (int j = 0; j < 8; j++)
            {
                var a = Point(i, j); var b = Point(i + 1, j);
                var c = Point(i + 1, j + 1); var d = Point(i, j + 1);
                p.Quad(tint, a, b, c, d, (a + b + c + d) / 4 - mid);
            }
        }
    }

    private static void SurveyLaunch(Parts p, Parts glass, Color team)
    {
        // Each station defines a V bottom, a painted sheer stripe, the rubbing strip and a walkable deck.
        (float X, float Width, float Top)[] stations =
        [
            (-4.02f, 1.203f, .844f), (-3.09f, 1.382f, .879f), (-1.92f, 1.446f, .889f),
            (-.69f, 1.471f, .889f), (.61f, 1.452f, .898f), (1.91f, 1.357f, .934f),
            (3.128f, 1.072f, 1.043f), (4.046f, .62f, 1.184f), (4.689f, .049f, 1.301f)
        ];
        static Vector3[] Station((float X, float Width, float Top) section)
        {
            var (x, w, y) = section;
            float rake = Mathf.Max(0, x - 2.91f) * .29f;
            return [
                new(x, y, w), new(x, y - .107f, w + .018f), new(x, y - .194f, w),
                new(x, y - .453f, .971f * w), new(x - rake, .035f, .895f * w),
                new(x - rake, -.221f, .773f * w), new(x - rake, -.587f, .387f * w),
                new(x - rake, -.711f, 0), new(x - rake, -.587f, -.387f * w),
                new(x - rake, -.221f, -.773f * w), new(x - rake, .035f, -.895f * w),
                new(x, y - .453f, -.971f * w), new(x, y - .194f, -w),
                new(x, y - .107f, -w - .018f), new(x, y, -w)
            ];
        }
        p.Loft(stations.Select(Station).ToArray(), (_, i) => i switch
        {
            0 or 13 => Rubber, 2 or 11 => team, >= 4 and <= 9 => MarineBlue, 14 => Deck, _ => Ivory
        }, false);
        p.Box(Ivory, new(-4.028f, .452f, 0), new(.069f, .746f, 2.15f));
        p.Box(team, new(-4.07f, .53f, 0), new(.041f, .233f, 2.177f));
        p.Box(Deck, new(-4.273f, .18f, 0), new(.485f, .093f, 1.753f));

        // Forward-raked pilothouse, skylight, aft cabin door and a fabric awning.
        p.Panel(Ivory, 0, 1.915f, [new(-.994f, .86f), new(2.089f, .86f),
            new(1.658f, 1.641f), new(-.994f, 1.641f)]);
        p.Box(team, new(.328f, 1.506f, 0), new(2.706f, .145f, 1.942f));
        glass.Panel(SeaGlass, 0, 1.861f, [new(-.934f, 1.63f), new(1.594f, 1.63f),
            new(1.793f, 2.51f), new(-.934f, 2.51f)]);
        p.Box(Ivory, new(.383f, 2.539f, 0), new(3.113f, .126f, 2.162f));
        p.Box(team, new(.383f, 2.613f, 0), new(3.09f, .042f, .744f));
        p.Box(MarineBlue, new(.113f, 2.653f, 0), new(.833f, .056f, .807f));
        glass.Box(Glass, new(.113f, 2.696f, 0), new(.741f, .041f, .71f));
        p.Box(Ivory, new(-.978f, 1.694f, 0), new(.115f, 1.542f, .686f));
        glass.Box(Glass, new(-1.046f, 2.026f, 0), new(.037f, .678f, .521f));
        p.Box(Graphite, new(-1.058f, 1.496f, .216f), new(.056f, .055f, .138f));
        p.Panel(Sand, 0, 2.129f, [new(-3.682f, 2.361f), new(-1.079f, 2.493f),
            new(-1.079f, 2.553f), new(-3.682f, 2.421f)]);
        p.Box(Flap, new(2.598f, 1.065f, 0), new(.783f, .177f, .902f));
        p.Box(MarineBlue, new(2.598f, 1.163f, 0), new(.672f, .044f, .785f));
        // A short mast with a daylight marker, a cabin roof grab rail and canvas edging.
        p.Box(MarineBlue, new(1.155f, 2.657f, 0), new(.33f, .096f, .37f));
        p.Rod(Alloy, new(1.155f, 2.65f, 0), new(1.016f, 3.61f, 0), .043f);
        p.Rod(Ivory, new(1.065f, 3.251f, -.449f), new(1.065f, 3.251f, .449f), .044f);
        p.Rod(Rescue, new(1.016f, 3.61f, 0), new(1.016f, 3.747f, 0), .067f);
        p.Rod(Graphite, new(1.016f, 3.747f, 0), new(1.016f, 3.779f, 0), .079f);
        p.Rod(MarineBlue, new(-3.68f, 2.373f, -1.063f), new(-3.68f, 2.373f, 1.063f), .029f);
        p.Rod(Alloy, new(-3.53f, 1.83f, -.99f), new(-2.96f, 2.405f, -.99f), .026f);
        p.Rod(Alloy, new(-3.53f, 1.83f, .99f), new(-2.96f, 2.405f, .99f), .026f);
        foreach (int s in Sides)
        {
            Vector3 Rim(float x, float y) => new(x, y, s * .838f);
            p.Rod(Alloy, Rim(-.906f, 2.748f), Rim(1.634f, 2.748f), .02f);
            foreach (float x in new[] { -.906f, .357f, 1.634f })
                p.Rod(Alloy, Rim(x, 2.583f), Rim(x, 2.75f), .024f);
            // Deck cleats, hanging rubber fenders and the lines fastening them to the railing.
            foreach (var (x, half) in new[] { (-2.845f, 1.408f), (1.61f, 1.39f) })
            {
                Vector3 At(float dx, float h, float outboard) => new(x + dx, h, s * (half + outboard));
                p.Box(Alloy, At(0, .943f, -.216f), new(.222f, .085f, .092f));
                p.Rod(Graphite, At(-.18f, 1.011f, -.216f), At(.18f, 1.011f, -.216f), .032f);
                p.Rod(Sand, At(0, 1.501f, -.092f), At(.044f, .939f, .121f), .014f, 7);
                p.Rod(Sand, At(.044f, .939f, .121f), At(.109f, .796f, .113f), .014f, 7);
                p.Rod(MarineBlue, At(.11f, .84f, .113f), At(.173f, .282f, .104f), .106f, 12);
                p.Rod(Ivory, At(.119f, .771f, .113f), At(.163f, .353f, .105f), .114f, 12);
                p.Rod(MarineBlue, At(.132f, .682f, .112f), At(.137f, .638f, .111f), .116f, 12);
            }
            p.Rod(Alloy, new(-4.10f, .82f, s * .876f), new(-4.434f, .212f, s * .843f), .019f);
            for (int i = 0; i < 3; i++)
                p.Box(MarineBlue, new(-2.96f + i * .397f, 1.11f, s * .611f), new(.244f, .074f, .028f));
            Vector3? prev = null;
            foreach (var (x, w, y) in stations)
            {
                var foot = new Vector3(x, y - .041f, Mathf.Max(0, w - .084f) * s);
                var top = foot + .676f * Vector3.Up;
                p.Rod(Alloy, foot, top, .027f);
                if (prev.HasValue)
                {
                    p.Rod(Alloy, prev.Value, top, .031f);
                    p.Rod(Alloy, prev.Value - .302f * Vector3.Up, top - .302f * Vector3.Up, .017f);
                }
                prev = top;
            }
            foreach (float x in new[] { -.913f, -.113f, .739f })
                p.Box(Ivory, new(x, 2.063f, s * .919f), new(.079f, .875f, .089f));
            foreach (float z in new[] { .31f, .918f })
                p.Rod(Ivory, new(1.601f, 1.62f, s * z), new(1.811f, 2.523f, s * z), .039f);
            p.Rod(Alloy, new(-3.547f, .826f, s * .992f), new(-3.547f, 2.405f, s * .992f), .046f);
            p.Rod(MarineBlue, new(-3.647f, 2.37f, s * 1.034f), new(-1.108f, 2.51f, s * 1.034f), .039f);
            p.Box(Flap, new(-2.513f, 1.075f, s * .877f), new(1.809f, .42f, .528f));
            p.Box(team, new(-2.513f, 1.312f, s * .877f), new(1.83f, .102f, .542f));
            p.Rod(Alloy, new(-4.023f, 1.479f, s * 1.128f), new(-4.023f, 1.479f, s * .338f), .032f);
            p.Rod(Alloy, new(-4.023f, 1.494f, s * .338f), new(-4.023f, .791f, s * .338f), .03f);
            MarineRing(p, new(-4.116f, 1.259f, s * .748f), true, .274f, .076f, Rescue, true);
            MarineRing(p, new(-.431f, 1.412f, s * 1.038f), false, .294f, .074f, Rescue, true);
            var screw = PropellerCenter(false, s);
            p.Box(MarineBlue, screw + new Vector3(.178f, .503f, 0), new(.181f, .333f, .272f));
            p.Rod(Graphite, screw + new Vector3(.162f, -.043f, 0), screw + new Vector3(.162f, .421f, 0), .076f);
            p.Rod(Alloy, new(-4.481f, .221f, s * .233f), new(-4.481f, -.413f, s * .233f), .027f);
        }
        for (int rung = 0; rung < 3; rung++)
            p.Rod(Alloy, new(-4.481f, .074f - .226f * rung, -.233f), new(-4.481f, .074f - .226f * rung, .233f), .027f);
    }

    private static void ObservationPod(Parts p, Parts glass, Color team)
    {
        static Vector3[] Section(float x, float y, float w, float h, float z = 0)
        {
            var ring = new Vector3[28];
            for (int i = 0; i < ring.Length; i++)
            {
                float theta = i * Mathf.Tau / ring.Length;
                ring[i] = new(x, y + h * Mathf.Cos(theta), z + w * Mathf.Sin(theta));
            }
            return ring;
        }
        p.Loft([Section(-1.919f, .088f, .163f, .202f), Section(-1.792f, .078f, .443f, .436f),
            Section(-1.46f, .039f, .605f, .587f), Section(-1.296f, .028f, .661f, .649f),
            Section(-.807f, 0, .733f, .724f), Section(.403f, 0, .807f, .796f),
            Section(.809f, .038f, .763f, .743f), Section(1.078f, .096f, .643f, .663f)],
            (r, i) => r == 3 ? team : r == 2 ? Ivory : i is >= 10 and <= 17 ? MarineBlue : Sunflower);
        glass.Loft([Section(1.036f, .096f, .639f, .655f), Section(1.347f, .096f, .609f, .622f),
            Section(1.628f, .096f, .523f, .539f), Section(1.823f, .096f, .353f, .36f),
            Section(1.934f, .096f, .178f, .188f), Section(1.967f, .096f, .017f, .017f)], (_, _) => SeaGlass);
        MarineRing(p, new(1.081f, .096f, 0), true, .654f, .063f, Graphite);
        MarineRing(p, new(1.126f, .096f, 0), true, .663f, .039f, Alloy);
        p.Rod(MarineBlue, new(.026f, .681f, 0), new(.026f, .831f, 0), .394f, 24);
        p.Rod(team, new(.026f, .831f, 0), new(.026f, .924f, 0), .356f, 24);
        p.Rod(Alloy, new(.026f, .991f, -.166f), new(.026f, .991f, .166f), .026f);
        foreach (int s in Sides)
        {
            float z = s * .941f;
            p.Loft([Section(-1.483f, -.039f, .138f, .139f, z), Section(-1.243f, -.042f, .231f, .237f, z),
                Section(-.879f, -.041f, .23f, .239f, z), Section(.564f, -.039f, .228f, .217f, z),
                Section(.864f, -.028f, .179f, .171f, z), Section(.985f, -.026f, .06f, .06f, z)],
                (r, _) => r is 1 or 3 ? team : Sunflower);
            var hub = PropellerCenter(true, s);
            MarineRing(p, hub, true, .287f, .044f, MarineBlue);
            foreach (int direction in Sides)
            {
                p.Rod(Alloy, hub + new Vector3(.177f, direction * .03f, 0),
                    hub + new Vector3(.006f, direction * .275f, 0), .026f);
                float x = .864f * direction;
                p.Rod(Graphite, new(x, -.323f, .357f * s), new(x, -.951f, .611f * s), .061f);
            }
            p.Rod(Alloy, new(.026f, .889f, s * .153f), new(.026f, .991f, s * .153f), .024f);
            p.Rod(Alloy, new(-1.312f, -.933f, s * .611f), new(1.225f, -.933f, s * .611f), .062f);
            p.Rod(Alloy, new(1.225f, -.933f, s * .611f), new(1.462f, -.757f, s * .611f), .062f);
            p.Rod(MarineBlue, new(-.191f, .353f, s * .537f), new(-.191f, .353f, s * .761f), .199f, 20);
            glass.Rod(Glass, new(-.191f, .353f, s * .76f), new(-.191f, .353f, s * .791f), .152f, 20);
            p.Rod(Graphite, new(-.881f, -.036f, s * .488f), new(-.881f, -.036f, s * .846f), .083f);
        }
    }
}
