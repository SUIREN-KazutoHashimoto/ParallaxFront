using Godot;
using Parallax.Core.Operations;

namespace Parallax.Client;

// A projection can contain a released object after the parent has gone home. No lookups
// into the unit roster are needed for the model, its point of origin, or its camera.
internal sealed class OpObjectVisual(Node3D world)
{
    private readonly Dictionary<PropShape, Instances> batches = [];
    private Dictionary<int, WorldObject> previous = [], current = [];
    private readonly Dictionary<int, ObjectEvent> endings = [];
    private readonly Dictionary<int, WorldObject> arrivals = [];
    private readonly List<WorldObject> frame = [];
    public IReadOnlyList<WorldObject> Frame => frame;

    public static PropShape Shape(string family) => family switch
    {
        "aam" or "sam" or "ssm" or "asm" or "agm" => PropShape.Missile,
        "rocket" => PropShape.Rocket,
        "grenade" or "launcher" => PropShape.Grenade,
        "mine" => PropShape.Mine,
        "smoke" => PropShape.Smoke,
        "flare" => PropShape.Flare,
        "main" or "naval" or "cannon" or "shell" => PropShape.Shell,
        _ => PropShape.Round
    };

    public void Reset()
    {
        frame.Clear();
        previous.Clear();
        current.Clear();
        endings.Clear();
        arrivals.Clear();
        foreach (var b in batches.Values) b.Hide();
    }

    public void Present(OpView view, bool consecutive)
    {
        if (consecutive) (previous, current) = (current, previous);
        else previous.Clear();
        current.Clear();
        endings.Clear();
        arrivals.Clear();
        foreach (var o in view.Objects) current[o.Id] = o;
        // Keep the final reported point for a moment so a spectator sees the impact.
        foreach (var e in view.ObjectEvents)
        {
            if (e.Kind is not ("blast" or "expire") || view.Tick - e.Tick is < 0 or > 12) continue;
            endings[e.ObjectId] = e;
            // Interpolate the final interval only when its endpoint is explicitly visible.
            // The same rule applies to the chase camera and the shape.
            if (e.Tick == view.Tick && !current.ContainsKey(e.ObjectId) &&
                previous.TryGetValue(e.ObjectId, out var last))
                arrivals[e.ObjectId] = last with { X = e.X, Y = e.Y, Z = e.Z };
        }
    }

    public static Vector3 Velocity(in WorldObject o) => new(o.Vx, o.Vy, o.Vz);
    public static Vector3 Point(in ObjectEvent e) => new(e.X, e.Y, e.Z);
    public Vector3 Point(in WorldObject o, float t)
    {
        Vector3 p = new(o.X, o.Y, o.Z);
        if (t < 1 && previous.TryGetValue(o.Id, out var before) && before.SpawnTick == o.SpawnTick)
            p = new Vector3(before.X, before.Y, before.Z).Lerp(p, t);
        if (o.Family == "mine" || o.State is "rest" or "smoke")
        {
            float lift = o.Family == "mine" ? .043f : o.State == "smoke" ? .09f : .055f;
            p.Y = Math.Max(p.Y, OpLandscape.Height(p.X, p.Z) + lift);
        }
        return p;
    }

    public bool TryGet(int id, float t, out Vector3 point, out Vector3 velocity, out PropShape shape)
    {
        if (current.TryGetValue(id, out var o) || (t < 1 && arrivals.TryGetValue(id, out o)))
        {
            point = Point(o, t);
            velocity = Velocity(o);
            shape = Shape(o.Family);
            return true;
        }
        velocity = Vector3.Zero;
        if (endings.TryGetValue(id, out var end))
        {
            point = Point(end);
            shape = Shape(end.Family);
            return true;
        }
        point = Vector3.Zero;
        shape = default;
        return false;
    }

    private static Basis Orientation(in WorldObject o, PropShape shape, float age)
    {
        var v = Velocity(o);
        if (shape is PropShape.Mine || o.State is "rest" or "armed" or "smoke" or "light")
            return new Basis(Vector3.Up, o.Id * 1.37f);
        if (shape is PropShape.Grenade or PropShape.Smoke or PropShape.Flare)
            return new Basis(Vector3.Up, o.Id * .29f + age * 3.8f) * new Basis(Vector3.Back, age * 9);
        if (v.LengthSquared() < 1e-8f) return Basis.Identity;
        var x = v.Normalized();
        var z = x.Cross(Math.Abs(x.Y) > .999f ? Vector3.Right : Vector3.Up).Normalized();
        return new Basis(x, z.Cross(x), z);
    }

    public void Draw(OpView view, float t)
    {
        frame.Clear();
        foreach (var batch in batches.Values) batch.Items.Clear();
        foreach (var o in view.Objects)
            if (o.SpawnTick < view.Tick || t >= 1) Add(o);
        if (t < 1)
            foreach (var o in arrivals.Values) Add(o);
        foreach (var batch in batches.Values) batch.Publish();

        void Add(WorldObject o)
        {
            if (t < 1 && previous.TryGetValue(o.Id, out var before) && before.State != o.State)
                o = o with { State = before.State };
            frame.Add(o);
            var shape = Shape(o.Family);
            if (!batches.TryGetValue(shape, out var batch)) batches.Add(shape, batch = new Instances(world, shape));
            float age = Math.Max(0, view.Tick - 1 + t - o.SpawnTick) * .1f;
            batch.Items.Add(new Transform3D(Orientation(o, shape, age), Point(o, t)));
        }
    }

    private sealed class Instances
    {
        private readonly MultiMesh mesh;
        public readonly List<Transform3D> Items = [];

        public Instances(Node3D parent, PropShape shape)
        {
            mesh = new MultiMesh
            {
                Mesh = VehicleModels.OperationProp(shape),
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                InstanceCount = 8, VisibleInstanceCount = 0
            };
            parent.AddChild(new MultiMeshInstance3D
            {
                Name = $"Released{shape}", Multimesh = mesh,
                MaterialOverride = new StandardMaterial3D
                {
                    VertexColorUseAsAlbedo = true, Roughness = .66f, Metallic = .18f
                }
            });
        }

        public void Hide() => mesh.VisibleInstanceCount = 0;

        public void Publish()
        {
            if (Items.Count > mesh.InstanceCount) mesh.InstanceCount = Items.Count * 2;
            for (int i = 0; i < Items.Count; i++) mesh.SetInstanceTransform(i, Items[i]);
            mesh.VisibleInstanceCount = Items.Count;
        }
    }
}
