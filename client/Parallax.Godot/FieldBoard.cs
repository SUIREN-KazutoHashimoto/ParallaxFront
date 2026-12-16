using Godot;
using Parallax.App.Fields;
using Parallax.Core.Fields;
using static Parallax.Client.Ui;

namespace Parallax.Client;

/// <summary>Only the projected view feeds the moving models, public markers and pick targets.</summary>
internal partial class FieldBoard : SpectatorViewport
{
    private sealed class Actor(Node3D model, string layer, Color color)
    {
        public readonly Node3D Model = model;
        public readonly Color Accent = color;
        public readonly string Layer = layer;
        public Vector3 Start, Target;
        public float Fraction = 1, Seconds, Yaw, TargetYaw, Travel;
    }

    private readonly Dictionary<string, Actor> actors = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Rect2> tags = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Color> colors = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> movement = new(StringComparer.Ordinal);
    private Archipelago terrain = null!;
    private Node3D? land;
    private Godot.Environment underwater = null!;
    private SurveyView? view;
    private FieldMap? map;
    private Lighting? lighting;
    private int seed;
    private string? selected;
    private float rate;
    private double elapsed;
    public event Action<string>? Picked;
    public event Action<int, int>? GroundPicked;
    public event Action<int, int, bool>? Stroke;
    public event Action? EndStroke;
    public bool Painting { get; set; }
    public bool ShowTags { get; set; } = true;
    public bool Underwater => camera.Environment != null;
    public string[] VisibleIds => [.. actors.Where(kv => kv.Value.Model.Visible).Select(kv => kv.Key)];
    public static string LayerName(string layer) => layer switch
    {
        "air" => "空中", "ground" => "地上", "surface" => "海上", "underwater" => "水中", _ => "共通"
    };

    public void Configure(FieldScenario field, bool reset)
    {
        bool rebuild = map != field.Map || lighting != field.Environment || seed != field.Generation.Seed;
        if (rebuild)
        {
            if (land != null)
            {
                scene.RemoveChild(land);
                land.QueueFree();
            }
            map = field.Map;
            lighting = field.Environment;
            seed = field.Generation.Seed;
            land = new Node3D();
            scene.AddChild(land);
            terrain = new Archipelago(field);
            terrain.Build(land);
            var sky = land.GetChild<WorldEnvironment>(0).Environment;
            // High mist density can obscure a whole map at altitude. Preserve its hue while flying up.
            underwater = (Godot.Environment)sky.Duplicate();
            underwater.FogLightColor = new("317988");
            underwater.FogDensity = .049f;
            underwater.FogLightEnergy = .82f;
            underwater.FogSkyAffect = .98f;
            underwater.FogSunScatter = .025f;
            underwater.AmbientLightColor = new("8ae0ec");
            underwater.AmbientLightEnergy = .57f;
            Rig.Setup(terrain, reset);
        }
        else if (reset) Rig.Overview();
        if (reset) { selected = null; view = null; }
        colors.Clear();
        foreach (var team in field.Teams) colors[team.Id] = new(team.Color);
        movement.Clear();
        foreach (var type in field.UnitCatalog) movement[type.Id] = type.StepTicks;
        foreach (var id in actors.Keys.ToArray())
            if (rebuild || !field.Roster.Any(u => u.Id == id)) Remove(id);
    }

    private void Remove(string id)
    {
        var node = actors[id].Model;
        node.Visible = false;
        node.QueueFree();
        actors.Remove(id);
    }

    private Actor Resolve(SurveyUnit unit)
    {
        Color team = colors.GetValueOrDefault(unit.Team, White);
        if (actors.TryGetValue(unit.Id, out var actor))
        {
            if (actor.Layer == unit.Layer && actor.Accent == team) return actor;
            Remove(unit.Id);
        }
        var model = unit.Layer is "surface" or "underwater"
            ? VehicleModels.Marine(unit.Layer == "underwater", team, terrain.Grain)
            : VehicleModels.Create(unit.Layer == "air", team, terrain.Grain);
        scene.AddChild(model);
        model.Visible = false;
        return actors[unit.Id] = new Actor(model, unit.Layer, team);
    }

    public void Present(SurveyView next, string? selection, float speed)
    {
        bool moving = view != null && speed > 0 && next.Tick >= view.Tick;
        bool reseat = selected != selection && Following;
        selected = selection;
        view = next;
        elapsed = next.Tick / (double)FieldScenario.TickHz;
        rate = speed;
        var ids = next.Units.Select(u => u.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var (id, actor) in actors) if (!ids.Contains(id)) actor.Model.Visible = false;
        foreach (var unit in next.Units)
        {
            var actor = Resolve(unit);
            var target = terrain.At(unit.Position);
            var travel = target - actor.Target;
            if (actor.Model.Visible && travel.LengthSquared() > .01f)
                actor.TargetYaw = -Mathf.Atan2(travel.Z, travel.X);
            if (!moving || !actor.Model.Visible)
            {
                actor.Start = actor.Target = target;
                actor.Fraction = 1;
                actor.Yaw = actor.TargetYaw;
            }
            else if (actor.Target != target)
            {
                actor.Start = actor.Model.Position;
                actor.Target = target;
                actor.Fraction = 0;
                actor.Seconds = movement[unit.Type] / (float)FieldScenario.TickHz;
            }
            actor.Model.Visible = true;
            Pose(actor);
        }
        if (Following && (selected == null || !ids.Contains(selected))) Rig.Free();
        if (reseat && Following) Visit(true);
        DrawScene();
    }

    private void Pose(Actor actor)
    {
        var model = actor.Model;
        var position = actor.Start.Lerp(actor.Target, actor.Fraction);
        float tilt = 0, roll = 0;
        if (actor.Layer == "ground")
        {
            float Sample(Vector3 p) => terrain.Height(p.X, p.Z);
            var ahead = new Vector3(Mathf.Cos(actor.Yaw), 0, -Mathf.Sin(actor.Yaw));
            var across = ahead.Cross(Vector3.Up);
            float front = Sample(position + ahead * 1.45f), rear = Sample(position - ahead * 1.45f);
            tilt = Mathf.Atan2(front - rear, 2.9f);
            roll = Mathf.Atan2(Sample(position - across) - Sample(position + across), 2f);
            position.Y = Mathf.Max(Sample(position) - .04f, (front + rear) * .5f);
        }
        else if (actor.Layer == "underwater")
            position.Y = Mathf.Clamp(position.Y, terrain.Height(position.X, position.Z) + .8f, terrain.Sea - .8f);
        else if (actor.Layer == "air")
            position.Y = Mathf.Max(position.Y, terrain.Height(position.X, position.Z) + .9f);
        model.Rotation = new(roll, actor.Yaw, tilt);
        if (actor.Layer is "surface" or "underwater")
            VehicleModels.AnimateMarine(model, actor.Layer == "underwater", elapsed, actor.Fraction < 1);
        else
        {
            if (actor.Fraction < 1) actor.Travel += model.Position.DistanceTo(position);
            VehicleModels.Animate(model, actor.Layer == "air", actor.Travel, elapsed);
        }
        model.Position = position;
    }

    public void Visit(bool follow)
    {
        if (selected == null || !actors.TryGetValue(selected, out var actor) || !actor.Model.Visible) return;
        Rig.Visit(actor.Model.Position, actor.Layer, follow);
        DrawScene();
    }

    protected override void UpdateLens()
    {
        if (terrain == null) return;
        if (Following && selected != null && actors.TryGetValue(selected, out var actor) && actor.Model.Visible)
            Rig.Track(actor.Model.Position);
        bool under = camera.Position.Y < terrain.Sea - .02f;
        if (Underwater != under) camera.Environment = under ? underwater : null;
    }

    public override void _Process(double delta)
    {
        if (terrain == null || !IsVisibleInTree()) return;
        bool changed = Fly(delta);
        if (rate > 0 && view != null)
        {
            var dt = (float)delta * rate;
            elapsed = Math.Min(elapsed + dt, (view.Tick + 1) / (double)FieldScenario.TickHz);
            foreach (var actor in actors.Values)
            {
                if (!actor.Model.Visible) continue;
                if (actor.Fraction < 1)
                {
                    actor.Fraction = Mathf.Min(1, actor.Fraction + dt / actor.Seconds);
                    actor.Yaw = Mathf.LerpAngle(actor.Yaw, actor.TargetYaw, Mathf.Min(1, dt * 11));
                }
                Pose(actor);
            }
            changed = true;
        }
        if (changed) DrawScene();
    }

    internal (int X, int Z)? ProjectCell(Vector2 point)
    {
        if (map == null) return null;
        var eye = camera.ProjectRayOrigin(point);
        var ray = camera.ProjectRayNormal(point);
        float Above(Vector3 p) => p.Y - Mathf.Max(terrain.Height(p.X, p.Z), Underwater ? float.MinValue : terrain.Sea);
        // Skip empty sky above the map, then refine the first crossing in world space.
        float start = ray.Y < -.001f ? Math.Max(0, (eye.Y - 95) / -ray.Y) : 0;
        for (float d = start; d < camera.Far; d += 2)
        {
            var p = eye + d * ray;
            if (Above(p) > 0) continue;
            float low = Mathf.Max(0, d - 2), high = d;
            for (int i = 0; i < 9; i++)
            {
                float mid = (low + high) * .5f;
                if (Above(eye + mid * ray) > 0) low = mid;
                else high = mid;
            }
            p = eye + high * ray;
            int x = Mathf.RoundToInt(p.X / Archipelago.Spacing), z = Mathf.RoundToInt(p.Z / Archipelago.Spacing);
            return FieldDomain.InBounds(map, x, z) ? (x, z) : null;
        }
        return null;
    }

    private bool stroking;
    protected override bool OnPointer(InputEvent input)
    {
        if (!Painting || Clean) return false;
        if (input is InputEventMouseButton { ButtonIndex: MouseButton.Left } mouse)
        {
            if (mouse.Pressed && ProjectCell(mouse.Position) is var (x, z))
            {
                stroking = true;
                Stroke?.Invoke(x, z, true);
            }
            else if (stroking)
            {
                stroking = false;
                EndStroke?.Invoke();
            }
            return true;
        }
        if (stroking && input is InputEventMouseMotion motion && ProjectCell(motion.Position) is var (cx, cz))
        {
            Stroke?.Invoke(cx, cz, false);
            return true;
        }
        return false;
    }

    protected override void Hit(Vector2 point)
    {
        foreach (var (id, box) in tags)
            if (box.HasPoint(point)) { Picked?.Invoke(id); return; }
        foreach (var (id, actor) in actors)
        {
            var p = actor.Model.Position;
            if (actor.Model.Visible && !camera.IsPositionBehind(p) && camera.UnprojectPosition(p).DistanceTo(point) < 15)
            { Picked?.Invoke(id); return; }
        }
        if (ProjectCell(point) is var (x, z)) GroundPicked?.Invoke(x, z);
    }
}
