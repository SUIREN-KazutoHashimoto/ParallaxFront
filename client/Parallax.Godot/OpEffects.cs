using Godot;
using Parallax.Core.Operations;

namespace Parallax.Client;

/// <summary>
/// Rebuild short-lived effects from the *projected* recent history. No particle survivors or
/// hidden endpoints across a change of perspective. The presentation never changes a decision.
/// </summary>
internal sealed partial class OpEffects
{
    private readonly Node3D world;
    private readonly Batch vapor, glow;
    private readonly Dictionary<int, int> visible = [];
    private readonly List<(float Cost, Incident Event)> bursts = [];
    private readonly List<(float Cost, int Row)> plumes = [];
    private readonly List<(string Layer, Vector3 Position, bool Moving)> engines = [];
    private readonly OpMix sound;
    private readonly OmniLight3D spill = new()
    {
        Name = "TransientLight", Visible = false, LightColor = new(1, .51f, .16f),
        ShadowEnabled = false, OmniAttenuation = .77f
    };
    private float lightScore;
    private Transform3D listener;
    private Vector3 Eye => listener.Origin;
    private int clock = -1;
    private int identity;
    private float now;

    public OpEffects(Node3D world)
    {
        this.world = world;
        vapor = new(world, false, 540);
        glow = new(world, true, 640);
        world.AddChild(spill);
        sound = new(world);
    }

    public bool Muted
    {
        get => sound.Muted;
        set => sound.Muted = value;
    }

    public void WritePcm(Stream stream, int frames) => sound.WritePcm(stream, frames);
    public void Stop() => sound.Stop();

    public void ClearTransient()
    {
        sound.Stop();
        clock = -1;
        identity = 0;
        vapor.Begin();
        vapor.End();
        glow.Begin();
        glow.End();
        spill.Visible = false;
        releases.Clear();
        streaks.Clear();
        releasedThrough = -1;
    }

    public void Update(OpView view, Vector3 eye, float t, OpObjectVisual objects, int followed)
    {
        listener = new(world.GetViewport().GetCamera3D()?.GlobalBasis ?? Basis.Identity, eye);
        now = (view.Tick - 1 + t) * .1f;
        vapor.Begin();
        glow.Begin();
        lightScore = 0;
        visible.Clear();
        plumes.Clear();
        bursts.Clear();
        engines.Clear();

        var audience = new HashCode();
        for (int row = 0; row < view.Units.Length; ++row)
        {
            ref readonly var u = ref view.Units[row];
            audience.Add(u.Index);
            audience.Add(u.Entry.Team);
            if (!OpPopulation.Shown(u)) continue;
            visible.Add(u.Index, row);
            bool wreck = u.State.Mode is Activity.Disabled or Activity.Lost;
            Vector3 p = OpPopulation.Point(u);
            float d2 = p.DistanceSquaredTo(eye);
            if (u.Entry.Kind != Kind.Infantry)
            {
                if (wreck || u.State.Hp is > 0 and < 42)
                    plumes.Add((d2, row));
                else if (u.State.Pose.Speed > 2 && d2 < 300 * 300)
                    Travel(u, p);
            }
            if (d2 < 330 * 330 && !wreck)
                engines.Add((Layer(u.Entry.Kind), p, u.State.Pose.Speed > .3f));
        }

        int key = audience.ToHashCode();
        bool jump = key != identity || view.Tick < clock || view.Tick > clock + 10;
        if (jump) sound.Stop();
        identity = key;
        int first = jump || clock < 0 ? view.Tick : clock + 1;

        if (view.V2)
            DrawReleased(view, objects, followed, t, jump || releasedThrough < 0 ? view.Tick : releasedThrough + 1);

        foreach (var ev in view.Events)
        {
            if (ev.Tick > view.Tick || view.Tick - ev.Tick > 30) continue;
            float age = Math.Max(0, now - .1f * ev.Tick);
            if (ev.Kind == "demolish")
            {
                var site = new Vector3(2048, OpLandscape.Height(2048, 2048) + 4, 2048);
                if (ev.Tick >= first) sound.Cue(listener, site, 3, ev.Tick);
                Blast(site, 12, age, ev.Tick);
                for (int i = 0; i < 9; ++i)
                {
                    float angle = i * 2.39f;
                    float r = 6 + age * 8;
                    var column = site + new Vector3(MathF.Cos(angle) * r, 1 + age * (2 + i), MathF.Sin(angle) * r);
                    Puff(column, 12 + age * 11, new(.54f, .47f, .41f, .75f - .21f * age), i + age * .25f);
                }
                continue;
            }
            // Only old replays need reconstructed trajectories and moving endpoints.
            // V2 records the actual burst on ObjectEvents, even for a destroyed actor.
            if (view.V2) continue;
            if (ev.Kind is not ("impact" or "lost" or "disable" or "wreck") ||
                !visible.TryGetValue(ev.Actor, out int a)) continue;
            ref readonly var source = ref view.Units[a];
            Vector3 origin = Centre(source);
            float distance = eye.DistanceSquaredTo(origin);
            bool impact = ev.Kind == "impact";
            if (impact)
            {
                if (!visible.TryGetValue(ev.Other, out int b)) continue;
                Vector3 other = Centre(view.Units[b]);
                distance = Math.Min(distance, eye.DistanceSquaredTo(other));
                if (ev.Tick >= first)
                    sound.Cue(listener, other, source.Entry.Kind == Kind.Infantry ? 0 : 1, ev.Tick + ev.Other);
            }
            else if (source.Entry.Kind != Kind.Infantry && ev.Tick >= first)
                sound.Cue(listener, origin, 2, ev.Tick + ev.Actor);

            // Preserve the most visible flashes under load and avoid filling the horizon with smoke.
            if (age < (impact ? 1.65f : 2.8f) && distance <= 3200f * 3200f)
                bursts.Add(((distance + 1600) * (1 + age * 4) * (impact ? 1 : .25f), ev));
        }

        bursts.Sort(static (a, b) => a.Cost.CompareTo(b.Cost));
        for (int i = 0; i < Math.Min(96, bursts.Count); ++i)
        {
            var ev = bursts[i].Event;
            ref readonly var source = ref view.Units[visible[ev.Actor]];
            int seed = ev.Tick * 31 + ev.Actor;
            float age = Math.Max(0, now - .1f * ev.Tick);
            bool person = source.Entry.Kind == Kind.Infantry;
            if (ev.Kind == "impact")
            {
                ref readonly var target = ref view.Units[visible[ev.Other]];
                Vector3 start = Centre(source, age);
                Vector3 end = Centre(target, age);
                Vector3 delta = end - start;
                start += delta.Normalized() * Math.Min(person ? .7f : 2.7f, delta.Length() * .35f);
                float scale = person ? .62f : 1.8f;
                if (age < .19f)
                {
                    Flash(start, scale * 2, 1 - age / .19f);
                    float progress = Math.Min(1, age * 6.25f + .16f);
                    Vector3 head = start.Lerp(end, progress);
                    Vector3 tail = start.Lerp(end, Math.Max(0, progress - .36f));
                    float radius = Math.Max(.066f * scale, eye.DistanceTo(head) * .0024f);
                    Line(tail, head, radius * 3, new(1, .35f, .08f, .4f));
                    Line(tail, head, radius, new(1, .88f, .49f));
                }
                if (age >= .10f)
                    Blast(end, scale, age - .1f, seed);
            }
            else if (!person)
                Blast(Centre(source), 4.2f, age, seed);
        }
        if (view.Demolished)
        {
            var ruins = new Vector3(2048, OpLandscape.Height(2048, 2048) + 1.2f, 2048);
            Smolder(ruins + Vector3.Back * 18, 11, 1.6f);
            Smolder(ruins - Vector3.Back * 16, 27, 2.2f);
        }
        plumes.Sort(static (a, b) => a.Cost.CompareTo(b.Cost));
        for (int i = 0; i < Math.Min(48, plumes.Count); ++i)
        {
            ref readonly var u = ref view.Units[plumes[i].Row];
            Smolder(Centre(u), u.Index, u.State.Mode is Activity.Disabled or Activity.Lost ? 1 : .5f);
        }

        vapor.End();
        glow.End();
        spill.Visible = lightScore > 0;
        sound.Update(listener, engines);
        clock = view.Tick;
    }

    private static string Layer(Kind kind) => kind switch
    {
        Kind.Infantry => "infantry",
        Kind.Tank or Kind.HeavyTank or Kind.LightTank => "tank",
        Kind.Four or Kind.Six or Kind.Eight => "carrier",
        Kind.Jet or Kind.Twin or Kind.Delta or Kind.Sweep or Kind.Cargo => "jet",
        Kind.Tilt or Kind.Helicopter => "air",
        Kind.Warship or Kind.Support => "ship",
        Kind.Boat => "surface",
        Kind.Sub => "underwater",
        _ => "ground"
    };

    private static Vector3 Centre(in VisibleUnit u, float age = 0)
    {
        Vector3 p = OpPopulation.Point(u);
        var pose = u.State.Pose;
        if (age > 0)
            p -= new Vector3(MathF.Cos(pose.Yaw), MathF.Sin(pose.Pitch), MathF.Sin(pose.Yaw)) * pose.Speed * age;
        return p + Vector3.Up * (Layer(u.Entry.Kind) switch
        {
            "jet" or "air" => .3f, "ship" => 3, "infantry" => 1.32f, _ => 1.75f
        });
    }

    private void Travel(in VisibleUnit u, Vector3 p)
    {
        Domain domain = Catalog.Bodies[(int)u.Entry.Kind].Domain;
        if (domain is not (Domain.Ground or Domain.Sea)) return;
        var pose = u.State.Pose;
        Vector3 back = new(-MathF.Cos(pose.Yaw), 0, -MathF.Sin(pose.Yaw));
        bool sea = domain == Domain.Sea;
        float a = Math.Min(1, pose.Speed * .1f) * .26f;
        for (int i = 0; i < 4; ++i)
        {
            float phase = Mathf.PosMod(now * .9f + u.Index * .274f + i * .25f, 1);
            float r = 1.6f + 3 * phase;
            var source = p + back * (sea ? 6 + 8 * phase : 2 + 7 * phase);
            source.Y += sea ? .08f : .42f + .47f * phase;
            var tint = sea ? new Color(.88f, .93f, .91f, a) : new Color(.78f, .65f, .49f, a);
            tint.A *= MathF.Sin(phase * MathF.PI);
            Puff(source, r, tint, phase + i);
        }
    }

    private void Flash(Vector3 p, float scale, float alpha)
    {
        float distance = Eye.DistanceTo(p);
        // A single local spill lights the surrounding terrain even in a busy scene.
        float score = alpha * scale / (distance + 1);
        if (distance < 90 && score > lightScore)
        {
            lightScore = score;
            spill.Position = p;
            spill.LightEnergy = alpha * 3;
            spill.OmniRange = Math.Clamp(1.9f * scale, 2, 34);
        }
        float width = Math.Max(scale, distance * .013f);
        Sprite(glow, p, width * 3.2f, new(1, .36f, .06f, .53f * alpha));
        Sprite(glow, p, width, new(1, .8f, .29f, alpha));
        Sprite(glow, p, width * .44f, new(1, 1, .9f, alpha));
    }

    private void Blast(Vector3 p, float scale, float age, int seed)
    {
        if (age < .29f)
            Flash(p, scale * (2.4f + age * 3), 1 - age * 3.4f);
        if (age < .63f && Eye.DistanceSquaredTo(p) < 200000 * scale)
        {
            int n = scale < 1 ? 4 : scale > 5 ? 21 : 8;
            for (int i = 0; i < n; ++i)
            {
                float angle = i * 2.39f + seed;
                Vector3 motion = new(MathF.Cos(angle), .6f + .15f * (i % 6), MathF.Sin(angle));
                motion *= (6 + i % 5) * MathF.Sqrt(scale);
                Vector3 head = p + motion * age - Vector3.Up * (14 * age * age);
                float elapsed = Math.Min(.065f, age);
                Line(head - (motion - Vector3.Up * (28 * age)) * elapsed, head,
                    .095f * scale, new(1, .59f, .12f, 1 - age / .63f));
            }
        }
        float life = Math.Min(1, age / (scale <= 2 ? 1.5f : 2.8f));
        float width = (1.5f + 4 * life) * scale;
        var center = p + new Vector3(1.24f * age, width * .26f, .43f * MathF.Sin(seed));
        Puff(center, width, new(.61f, .55f, .47f, .73f * (1 - life)), seed + age * .24f);
        if (scale > 1)
            Puff(center + Vector3.Up * width * .37f, width * .77f,
                new(.25f, .23f, .22f, .68f * (1 - life)), seed * .71f - age * .19f);
    }

    private void Smolder(Vector3 p, int seed, float strength)
    {
        int count = Eye.DistanceSquaredTo(p) > 270000 ? 6 : 10;
        for (int i = 0; i < count; i++)
        {
            float f = Mathf.PosMod(now * .17f + seed * .389f + (float)i / count, 1);
            float offset = now - f * 6 + seed;
            Vector3 drift = new(10 * f * f + MathF.Sin(offset), 17 * f, MathF.Cos(offset * 1.8f) * 1.2f);
            float density = .84f - f * .5f;
            Puff(p + drift * strength, (4.2f + 10 * f) * strength,
                new(.13f + .22f * f, .13f + .22f * f, .14f + .22f * f, density * (1 - f)), offset * .84f + f);
        }
        if (strength > .8f) Flash(p, 2.4f + MathF.Sin(seed + now * 14), .82f);
    }

    private void Puff(Vector3 p, float width, Color tint, float angle) => Sprite(vapor, p, width, tint, angle);
    private void Sprite(Batch batch, Vector3 point, float width, Color tint, float angle = 0)
    {
        float near = Eye.DistanceTo(point);
        tint.A *= Mathf.SmoothStep(.14f, .42f, near / width);
        if (tint.A < .01f) return;
        var facing = listener.Basis;
        if (angle != 0) facing *= new Basis(Vector3.Back, angle);
        batch.Add(new(facing.ScaledLocal(new(width, width, 1)), point), tint);
    }

    private void Line(Vector3 from, Vector3 to, float width, Color tint)
    {
        Vector3 axis = to - from;
        Vector3 cross = axis.Cross(from - Eye);
        if (axis.LengthSquared() < .0001f || cross.LengthSquared() < .0001f) return;
        var basis = new Basis(axis, cross.Normalized() * width, axis.Cross(cross).Normalized());
        glow.Add(new(basis, (from + to) * .5f), tint);
    }

    // Two draw calls for all individual effects. The noise texture is generated once, not in the
    // fragment shader. This makes overlapping smoke inexpensive on software GL.
    private sealed class Batch
    {
        private readonly MultiMesh mesh;
        private readonly int limit;
        private int count;

        public Batch(Node3D world, bool bright, int limit)
        {
            this.limit = limit;
            var material = new StandardMaterial3D
            {
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                BlendMode = bright ? BaseMaterial3D.BlendModeEnum.Add : BaseMaterial3D.BlendModeEnum.Mix,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                CullMode = BaseMaterial3D.CullModeEnum.Disabled,
                DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Disabled,
                RenderPriority = bright ? 3 : 2,
                VertexColorUseAsAlbedo = true,
                DisableFog = bright,
                AlbedoTexture = Texture(bright)
            };
            mesh = new()
            {
                Mesh = new QuadMesh { Size = Vector2.One, Material = material },
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseColors = true, InstanceCount = limit, VisibleInstanceCount = 0
            };
            world.AddChild(new MultiMeshInstance3D
            {
                Name = bright ? "Sparks" : "Smoke", Multimesh = mesh,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
            });
        }

        public void Begin() => count = 0;
        public void End() => mesh.VisibleInstanceCount = count;

        public void Add(Transform3D transform, Color color)
        {
            if (count >= limit) return;
            mesh.SetInstanceTransform(count, transform);
            mesh.SetInstanceColor(count++, color);
        }

        private static ImageTexture Texture(bool bright)
        {
            const int size = 128;
            using var image = Image.CreateEmpty(size, size, false, Image.Format.Rgba8);
            using var noise = new FastNoiseLite { Seed = 518, Frequency = .062f, FractalOctaves = 5 };
            for (int z = 0; z < size; ++z)
                for (int x = 0; x < size; ++x)
                {
                    float r = new Vector2(x - 63.5f, z - 63.5f).Length() / 64;
                    float n = bright ? 0 : noise.GetNoise2D(x, z);
                    float alpha = bright ? MathF.Exp(-r * r * 5.2f)
                        : (1 - Mathf.SmoothStep(.28f, 1, r + n * .38f)) * (.8f + n * .52f);
                    float light = bright ? 1 : .89f + .34f * n - .12f * z / size;
                    image.SetPixel(x, z, new(light, light, light, alpha * (1 - Mathf.SmoothStep(.82f, .999f, r))));
                }
            image.GenerateMipmaps();
            return ImageTexture.CreateFromImage(image);
        }
    }
}
