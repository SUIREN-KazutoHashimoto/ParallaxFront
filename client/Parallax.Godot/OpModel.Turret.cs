using Godot;
using Parallax.Core.Operations;
using System.Runtime.CompilerServices;

namespace Parallax.Client;

internal static partial class VehicleModels
{
    // The older exercise rigs bake the roof, optics and running gear into the same
    // local coordinate frame. Split their triangles once, keeping the original
    // vertex paint and normals. No shared mesh or material is edited in place.
    private sealed record TurretSections(Mesh? Hull, Mesh? Roof, Mesh? Tube);
    private static readonly ConditionalWeakTable<Mesh, TurretSections> TurretMeshes = new();

    private static TurretSections SplitTurret(Mesh mesh, string part)
    {
        using var arrays = mesh.SurfaceGetArrays(0);
        var points = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
        var index = arrays[(int)Mesh.ArrayType.Index];
        // ClearExerciseMark has already removed a group of triangles by index.
        int[] indices = index.VariantType == Variant.Type.Nil ? [] : index.AsInt32Array();
        int count = indices.Length == 0 ? points.Length : indices.Length;
        int At(int i) => indices.Length == 0 ? i : indices[i];
        List<int> hull = [], roof = [], tube = [];
        for (int i = 0; i < count; i += 3)
        {
            int a = At(i), b = At(i + 1), c = At(i + 2);
            var v = points[a]; var w = points[b]; var u = points[c];
            float floor = Math.Min(v.Y, Math.Min(w.Y, u.Y));
            float rear = Math.Min(v.X, Math.Min(w.X, u.X));
            float halfWidth = Math.Max(Math.Abs(v.Z), Math.Max(Math.Abs(w.Z), Math.Abs(u.Z)));
            // The roof sits above the engine deck. Skirts, vehicle lamps, windscreens
            // and the scout's bearing ring remain fixed to the lower hull.
            var section = part switch
            {
                "Body" => floor >= 1.639f ? roof : hull,
                "Glass" => floor > 2.45f ? roof : hull,
                "Mantle" when rear > 1.15f && halfWidth < .223f => tube,
                "Mantle" => floor > 1.4f ? roof : hull,
                "Cab" when rear > .09f && halfWidth < .08f && floor > 2.54f => tube,
                "Cab" => floor > 2.39f ? roof : hull,
                // UpperDeck is the bow mount alone, including its round pedestal.
                "UpperDeck" when rear > 9.95f && halfWidth < .11f && floor > 3.5f => tube,
                "UpperDeck" => roof,
                _ => hull
            };
            section.Add(a);
            section.Add(b);
            section.Add(c);
        }

        Mesh? Build(List<int> faces)
        {
            if (faces.Count == 0) return null;
            arrays[(int)Mesh.ArrayType.Index] = faces.ToArray();
            var result = new ArrayMesh();
            result.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            return result;
        }
        return new(Build(hull), Build(roof), Build(tube));
    }

    internal static Node3D? MountTurret(Node3D model, OpFit fit, Color team, Archipelago stage)
    {
        bool tracked = fit.Kind is Kind.LightTank or Kind.Tank or Kind.HeavyTank;
        bool scout = fit.Kind is (Kind.Four or Kind.Six or Kind.Eight) && fit.Has("cannon");
        bool naval = fit.Kind == Kind.Warship && fit.Has("naval");
        if (!tracked && !scout && !naval) return null;

        // The deck parent inherits the same pitch, roll and heave as the bow.
        var parent = naval ? model.GetNode<Node3D>("FloatingBody") : model;
        Vector3 centre = naval ? new(9.714f, 3.109f, 0) :
            tracked ? new(-.32f, 1.64f, 0) : new(-.183f, 2.4f, 0);
        Vector3 pivot = naval ? new(10.455f, 3.705f, 0) :
            tracked ? new(1.53f, 2.008f, 0) : new(.33f, 2.655f, 0);
        var ring = new Node3D { Name = "Turntable", Position = centre };
        var cradle = new Node3D { Name = "Elevation", Position = pivot - centre };
        var slide = new Node3D { Name = "Slide" };
        parent.AddChild(ring);
        ring.AddChild(cradle);
        cradle.AddChild(slide);
        float range = parent.GetNode<MeshInstance3D>(naval ? "UpperDeck" : "Body").VisibilityRangeEnd;

        void Attach(string name)
        {
            var source = parent.GetNode<MeshInstance3D>(name);
            var split = TurretMeshes.GetValue(source.Mesh, mesh => SplitTurret(mesh, name));
            if (split.Hull != null) source.Mesh = split.Hull;
            else source.Visible = false;
            if (split.Roof != null)
                ring.AddChild(new MeshInstance3D
                {
                    Name = name, Mesh = split.Roof, MaterialOverride = source.MaterialOverride,
                    Position = -centre, VisibilityRangeEnd = range
                });
            if (split.Tube != null)
                slide.AddChild(new MeshInstance3D
                {
                    Name = "Tube", Mesh = split.Tube, MaterialOverride = source.MaterialOverride,
                    Position = -pivot, VisibilityRangeEnd = range
                });
        }

        if (tracked)
        {
            Attach("Body");
            Attach("Glass");
            Attach("Mantle");
        }
        else Attach(naval ? "UpperDeck" : "Cab");
        if (naval || scout || fit.Has("main"))
        {
            // The shield follows elevation but stays on the cradle during recoil.
            var shield = (MeshInstance3D)OpKit(fit, stage, team, naval ? "surface" : "ground", "Shield", p =>
            {
                float size = scout ? .48f : 1;
                p.Rod(Graphite, new Vector3(0, 0, -.32f) * size,
                    new Vector3(0, 0, .32f) * size, .26f * size, 14);
                p.Rod(naval ? Alloy : Olive, new Vector3(.08f, 0, 0) * size,
                    new Vector3(.34f, 0, 0) * size, .236f * size, 16);
                p.Rod(Rubber, new Vector3(.34f, 0, 0) * size,
                    new Vector3(.365f, 0, 0) * size, .22f * size, 16);
                foreach (int side in Sides)
                    p.Rod(naval ? Alloy : Sage, new Vector3(0, 0, side * .319f) * size,
                        new Vector3(0, 0, side * .348f) * size, .18f * size, 12);
            });
            shield.VisibilityRangeEnd = range;
            cradle.AddChild(shield);
        }
        return ring;
    }

    // Evaluate the pose solely from the actor's projected state. The slow sweep is
    // cosmetic and makes no assumptions about the position of any other actor.
    internal static void PoseTurret(Node3D? turret, Unit state, float time, float phase)
    {
        if (turret == null) return;
        bool wreck = state.Mode is Activity.Disabled or Activity.Lost;
        if (wreck) time = Math.Min(time, state.DisabledAt * .1f);
        float age = time - state.LastShot * .1f;
        float hold = state.LastShot > 0 && age >= 0 ? 1 - Mathf.SmoothStep(.2f, 1.12f, age) : 0;
        float clock = time - hold * age;
        float sweep = clock * .47f + phase * Mathf.Tau;
        float yaw = .29f * Mathf.Sin(sweep) + .12f * Mathf.Sin(1.51f * sweep);
        float elevation = .037f + .048f * Mathf.Sin(clock * .68f + phase * 4);
        float recoil = hold * Mathf.SmoothStep(0, .055f, age) * (1 - Mathf.SmoothStep(.055f, .36f, age));
        var cradle = turret.GetChild<Node3D>(0);
        var slide = cradle.GetChild<Node3D>(0);
        turret.Rotation = new(0, yaw, 0);
        cradle.Rotation = new(0, 0, elevation + .016f * recoil);
        slide.Position = Vector3.Left * (.139f * recoil);
    }
}
