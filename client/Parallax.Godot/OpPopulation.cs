using Godot;
using Parallax.Core.Operations;

namespace Parallax.Client;

/// <summary>LOD belongs to the view. The only live data source is the projected pair of snapshots.</summary>
internal sealed partial class OpPopulation(Node3D world)
{
    private const int DetailLimit = 10;
    private sealed record Actor(Entry Entry, OpModel Model);
    private readonly Dictionary<int, Actor> detailed = [];
    private readonly Dictionary<int, Vector3> positions = [];
    private enum Layer { Hull, Distant, Gear, Scout, Contact }
    private readonly Dictionary<(Kind, Layer), Batch> batches = [];
    private readonly Shader shader = new() { Code = Finish };
    private readonly Shader contact = new() { Code = Shade };
    private readonly HashSet<int> wanted = [];
    private readonly List<int> retiring = [];
    private OpView? previous, current;

    // -2 means aboard a carrier hidden by this perspective; do not expose the previous foot position.
    public static bool Shown(VisibleUnit u) => u.State.Carrier == -1 && u.State.Mode != Activity.Home;

    public static Vector3 Point(VisibleUnit u) => Point(u.Entry.Kind, u.State.Pose, u.Service != default);

    private static Vector3 Point(Kind kind, Motion p, bool service)
    {
        float y = p.Y;
        if (service && Catalog.Bodies[(int)kind].Domain == Domain.Air)
        {
            // The position in the projection is the contact reference, not the
            // fuselage centre. Retract the gear only once clear of the runway.
            float floor = OpLandscape.PreparedHeight(p.X, p.Z);
            y = kind is Kind.Helicopter or Kind.Tilt ? floor + y : Math.Max(y, floor);
            y += VehicleModels.Stance(kind);
        }
        else if (Catalog.Bodies[(int)kind].Domain == Domain.Ground || kind is Kind.Helicopter or Kind.Tilt)
            y += OpLandscape.Height(p.X, p.Z);
        else if (Catalog.Bodies[(int)kind].Domain == Domain.Air)
            y = Math.Max(y, OpLandscape.Height(p.X, p.Z));
        return new(p.X, y, p.Z);
    }

    public bool TryPoint(int index, out Vector3 point) => positions.TryGetValue(index, out point);

    private static bool Consecutive(OpView? old, OpView view)
    {
        if (old == null || old.Tick + 1 != view.Tick || old.Units.Length != view.Units.Length) return false;
        for (int i = 0; i < old.Units.Length; i++)
            if (old.Units[i].Index != view.Units[i].Index ||
                !ReferenceEquals(old.Units[i].Entry, view.Units[i].Entry)) return false;
        return true;
    }

    private static Motion Blend(Motion a, Motion b, float t) => new()
    {
        X = Mathf.Lerp(a.X,b.X,t), Y = Mathf.Lerp(a.Y,b.Y,t), Z = Mathf.Lerp(a.Z,b.Z,t),
        Yaw = Mathf.LerpAngle(a.Yaw,b.Yaw,t), Pitch = Mathf.LerpAngle(a.Pitch,b.Pitch,t),
        Bank = Mathf.LerpAngle(a.Bank,b.Bank,t), Distance = Mathf.Lerp(a.Distance,b.Distance,t),
        Speed = Mathf.Lerp(a.Speed,b.Speed,t)
    };

    private static bool Down(Unit u) => u.Mode is Activity.Disabled or Activity.Lost;

    private static Transform3D Orient(Kind kind, Unit u, Vector3 point, float time)
    {
        var pose = u.Pose;
        var heading = new Basis(Vector3.Up, -pose.Yaw);
        float pitch = pose.Pitch, bank = pose.Bank;
        var domain = Catalog.Bodies[(int)kind].Domain;
        if (domain == Domain.Ground && kind != Kind.Infantry)
        {
            var front = heading.X * (kind == Kind.Truck ? 1.4f : 2.1f);
            var side = heading.Z * 1.14f;
            float Stroke(Vector3 d) => OpLandscape.Height(point.X + d.X, point.Z + d.Z);
            float a = Stroke(front + side), b = Stroke(front - side);
            float c = Stroke(-front + side), d = Stroke(-front - side);
            pitch += Mathf.Atan2(a+b-c-d, 4f*front.Length());
            bank += Mathf.Atan2(b+d-a-c, 4f*side.Length());
            point.Y = .25f * (a + b + c + d);
        }
        else if (domain == Domain.Sea && !Down(u))
        {
            float wave = time * 1.37f + point.X * .015f + point.Z * .009f;
            point.Y += .072f * Mathf.Sin(wave);
            bank += .028f * Mathf.Cos(wave * .82f);
            pitch += .013f * Mathf.Sin(wave * .63f);
        }
        if (Down(u) && kind != Kind.Infantry)
        {
            bank += domain switch { Domain.Air => .61f, Domain.Sea => .24f, _ => .07f };
            pitch -= domain == Domain.Air ? .16f : .03f;
            if (domain == Domain.Sea) point.Y -= .62f;
            if (domain == Domain.Ground) point.Y -= .11f;
        }
        if (bank != 0 || pitch != 0)
            heading *= new Basis(Vector3.Back,pitch) * new Basis(Vector3.Right,bank);
        return new(heading,point);
    }

    // Keep a small bounded, distance-ranked set; hysteresis avoids rebuilding models on every step.
    private void Choose(OpView view, Vector3 eye, int selected)
    {
        Span<float> distances = stackalloc float[DetailLimit];
        Span<int> ids = stackalloc int[DetailLimit];
        int n = 0;
        foreach (ref readonly var u in view.Units.AsSpan())
        {
            if (!Shown(u)) continue;
            float radius = u.Entry.Kind switch
            {
                Kind.Infantry => 42f, >= Kind.LightTank and <= Kind.Recovery => 106f,
                Kind.Boat or Kind.Warship or Kind.Support when view.V3 => 245f,
                Kind.Boat or Kind.Sub or Kind.Tilt => 95f, _ => 169f
            };
            float d = eye.DistanceSquaredTo(Point(u)) / (radius * radius);
            if (u.Index == selected) d = -1;
            else if (detailed.ContainsKey(u.Index)) d *= .72f;
            if (d > 1 || n == DetailLimit && distances[n-1] <= d) continue;
            int j = Math.Min(n, DetailLimit - 1);
            while (j > 0 && distances[j - 1] > d)
            {
                ids[j] = ids[j - 1]; distances[j] = distances[j - 1]; j--;
            }
            ids[j] = u.Index; distances[j] = d;
            n = Math.Min(n + 1, DetailLimit);
        }
        wanted.Clear();
        for (int i = 0; i < n; i++) wanted.Add(ids[i]);
        retiring.Clear();
        foreach (int id in detailed.Keys)
            if (!wanted.Contains(id)) retiring.Add(id);
        foreach (var id in retiring) Remove(id);
    }

    private void Remove(int id)
    {
        var model = detailed[id].Model.Root;
        model.Visible = false;
        model.QueueFree();
        detailed.Remove(id);
    }

    public void Update(OpView view, Vector3 eye, int selected, float t)
    {
        if (!ReferenceEquals(current, view))
        {
            previous = Consecutive(current, view) ? current : null;
            current = view;
        }
        if (previous == null) t = 1;
        float time = (view.Tick - 1 + t) * .1f;
        Choose(view, eye, selected);
        positions.Clear();
        for (int i = 0; i < view.Units.Length; i++)
        {
            ref readonly var u = ref view.Units[i];
            if (!Shown(u)) continue;
            var state = u.State;
            if (t < 1 && previous != null && Shown(previous.Units[i]))
                state.Pose = Blend(previous.Units[i].State.Pose, state.Pose, t);
            var kind = u.Entry.Kind;
            var point = Point(kind, state.Pose, view.V3);
            var transform = Orient(kind, state, point, time);
            positions.Add(u.Index,transform.Origin);
            bool parked = u.Service.Duty is Duty.Standby or Duty.Servicing;
            if (view.V3 && Catalog.Bodies[(int)kind].Domain == Domain.Air)
            {
                if (u.Service.Scout)
                    Family(kind, Layer.Scout).Append(transform, u.Entry.Team, state, time, u.Index);
                float height = kind is Kind.Helicopter or Kind.Tilt ? state.Pose.Y : state.Pose.Y - Formation.RunwayHeight;
                if (height is >= -.01f and < 3 && Math.Abs(point.Y - VehicleModels.Stance(kind) - height - Formation.RunwayHeight) < .01f)
                {
                    float size = kind switch { Kind.Cargo => 1.72f, Kind.Tilt => .47f, Kind.Helicopter => .67f, _ => 1 };
                    var basis = new Basis(Vector3.Up, -state.Pose.Yaw).ScaledLocal(new(10 * size, 1, 6.7f * size));
                    var patch = new Transform3D(basis, point with { Y = Formation.RunwayHeight + .058f });
                    Family(Kind.Jet, Layer.Contact).Append(patch, u.Entry.Team, state, time, u.Index, 1 - height / 3);
                }
                float extension = 1 - Mathf.SmoothStep(4, 32, height);
                if (kind != Kind.Helicopter && extension > .01f)
                {
                    var gear = transform;
                    gear.Basis = transform.Basis.ScaledLocal(new(1, extension, 1));
                    Family(kind, Layer.Gear).Append(gear, u.Entry.Team, state, time, u.Index);
                }
            }
            if (wanted.Contains(u.Index))
            {
                if (!detailed.TryGetValue(u.Index, out var a) || !ReferenceEquals(a.Entry, u.Entry))
                {
                    if (a != null) Remove(u.Index);
                    a = new(u.Entry, new OpModel(u.Entry));
                    world.AddChild(a.Model.Root);
                    detailed.Add(u.Index, a);
                }
                a.Model.Root.Transform = transform;
                ObjectEvent? action = null;
                if (kind is <= Kind.Eight or Kind.Warship)
                    for (int j = view.ObjectEvents.Length - 1; j >= 0; j--)
                    {
                        ref readonly var e = ref view.ObjectEvents[j];
                        if (e.Actor != u.Index || e.Kind is not ("plant" or "throw" or "launch" or "shoot")) continue;
                        action = e;
                        break;
                    }
                a.Model.Pose(state, time, u.Components, action, u.Service);
                continue;
            }
            bool far = kind == Kind.Infantry && eye.DistanceSquaredTo(point) > 175f * 175f;
            var batch = Family(kind, far ? Layer.Distant : Layer.Hull);
            if (kind == Kind.Infantry && Down(state))
            {
                transform.Basis *= new Basis(Vector3.Back, -Mathf.Pi / 2);
                transform.Origin.Y += .2f;
            }
            batch.Append(transform, u.Entry.Team, state, parked ? 0 : time, u.Index);
        }
        Transfers(view, eye, time);
        foreach (var batch in batches.Values) batch.Publish();
    }

    private Batch Family(Kind kind, Layer layer)
    {
        var key = (kind, layer);
        if (!batches.TryGetValue(key, out var batch))
            batches.Add(key, batch = new Batch(world, kind, layer, layer == Layer.Contact ? contact : shader));
        return batch;
    }

    // One submission per visible body family. Rows follow RenderingServer.MultimeshSetBuffer.
    private sealed class Batch
    {
        // Godot 4.8 Compatibility multiplies COLOR by the packed custom attribute if the
        // instance colour channel is absent. Reserve a white tint to keep the two distinct.
        private const int Stride = 20;
        private readonly MultiMesh mesh;
        private float[] rows = new float[8 * Stride];
        private int used, last;

        public Batch(Node3D world, Kind kind, Layer layer, Shader shader)
        {
            bool far = layer == Layer.Distant;
            mesh = new()
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, UseCustomData = true,
                Mesh = layer switch
                {
                    Layer.Contact => new PlaneMesh(),
                    Layer.Gear => VehicleModels.OperationGear(kind),
                    Layer.Scout => VehicleModels.OperationPod(kind),
                    _ => VehicleModels.OperationHull(kind, far)
                },
                InstanceCount = rows.Length / Stride, VisibleInstanceCount = 0
            };
            var mat = new ShaderMaterial { Shader = shader };
            if (layer != Layer.Contact)
            {
                mat.SetShaderParameter("walking", kind == Kind.Infantry && !far);
                rotating = kind == Kind.Helicopter;
                mat.SetShaderParameter("rotor", rotating);
            }
            world.AddChild(new MultiMeshInstance3D
            {
                Multimesh = mesh, MaterialOverride = mat, Name = $"Column{kind}{layer}",
                CastShadow = far || layer == Layer.Contact ? GeometryInstance3D.ShadowCastingSetting.Off : GeometryInstance3D.ShadowCastingSetting.On
            });
        }

        public void Append(Transform3D tr, int team, Unit u, float time, int id, float opacity = 1)
        {
            if (rows.Length == used * Stride) Array.Resize(ref rows, rows.Length * 2);
            var a = rows.AsSpan(used++ * Stride, Stride);
            var b = tr.Basis;
            a[0] = b.X.X; a[1] = b.Y.X; a[2] = b.Z.X; a[3] = tr.Origin.X;
            a[4] = b.X.Y; a[5] = b.Y.Y; a[6] = b.Z.Y; a[7] = tr.Origin.Y;
            a[8] = b.X.Z; a[9] = b.Y.Z; a[10] = b.Z.Z; a[11] = tr.Origin.Z;
            a[12] = a[13] = a[14] = 1; a[15] = opacity;
            a[16] = team; a[17] = Down(u) ? .28f : .66f + .34f * Math.Clamp(u.Hp * .01f,0,1);
            a[18] = (u.Pose.Distance * .5f + (id % 9) / 9f) % 1f;
            a[19] = Down(u) ? 0 : Math.Min(1,u.Pose.Speed*.66f);
            if (rotating) a[18] = Down(u) ? 0 : (time * 3.72f) % 1f;
        }

        private readonly bool rotating;

        public void Publish()
        {
            if (used != 0)
            {
                if (mesh.InstanceCount != rows.Length / Stride) mesh.InstanceCount = rows.Length / Stride;
                mesh.Buffer = rows;
            }
            if (last != used) mesh.VisibleInstanceCount = used;
            last = used;
            used = 0;
        }
    }

    private const string Shade = """
        shader_type spatial;
        render_mode unshaded, depth_draw_never, shadows_disabled;
        void fragment() {
            vec2 d = abs(UV - .5) * 2.;
            float body = 1. - smoothstep(.07, 1., length(d * vec2(1., 2.33)));
            float wing = 1. - smoothstep(.08, 1., length(d * vec2(2.6, 1.)));
            ALBEDO = vec3(.019,.017,.012);
            ALPHA = (.34 * body + .2 * wing) * COLOR.a;
        }
        """;

    private const string Finish = """
        shader_type spatial;
        uniform bool walking;
        uniform bool rotor;
        varying vec3 paint;
        void vertex() {
            float phase = INSTANCE_CUSTOM.z * 6.283185;
            float motion = INSTANCE_CUSTOM.w;
            if (walking) {
                float step_x = sin(phase) * sign(VERTEX.z) * motion;
                if (VERTEX.y < .91) {
                    float bend = (.91 - VERTEX.y);
                    VERTEX.x += step_x * bend * .46;
                    VERTEX.y += max(0.,cos(phase) * sign(VERTEX.z)) * bend * motion * .17;
                }
                else if (abs(VERTEX.z) > .22) VERTEX.x -= step_x * (1.49 - VERTEX.y) * .34;
                VERTEX.y += motion * .035 * sin(phase * 2.) * smoothstep(.0,.91,VERTEX.y);
            }
            if (rotor && VERTEX.y > 1.98) {
                mat2 spin = mat2(vec2(cos(phase),sin(phase)),vec2(-sin(phase),cos(phase)));
                VERTEX.xz = spin * VERTEX.xz;
                NORMAL.xz = spin * NORMAL.xz;
            }
            vec3 band = mix(vec3(.2,.63,.74),vec3(.86,.35,.22),INSTANCE_CUSTOM.x);
            paint = (COLOR.b > .96 && COLOR.r > .96 ? band : COLOR.rgb) * INSTANCE_CUSTOM.y;
        }
        void fragment() {
            ALBEDO = paint;
            ROUGHNESS = .78;
            SPECULAR = .19;
        }
        """;
}
