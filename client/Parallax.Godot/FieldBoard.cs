using Godot;
using Parallax.App.Fields;
using Parallax.Core.Fields;
using static Parallax.Client.Ui;

namespace Parallax.Client;

/// <summary>Only the projected view feeds the moving models, public markers and pick targets.</summary>
internal partial class FieldBoard : SpectatorViewport
{
    private sealed class Actor(Node3D model, string layer, string shape, string badge, Color color, ShaderMaterial? effect)
    {
        public readonly Node3D Model = model;
        public readonly Color Accent = color;
        public Node3D? Kit, Cargo;
        public GearNode? Terminal, Bag;
        public ArenaProfile? Profile;
        public ArenaState? Receipt;
        public readonly string Layer = layer, Shape = shape, Badge = badge;
        public Vector3 Start, Target, CellCenter;
        public readonly ShaderMaterial? Effect = effect;
        public double Departed;
        public double? TravelStart, BankStart;
        public float EntryYaw;
        public float Fraction = 1, Seconds, StartYaw, TargetYaw;
    }

    private readonly Dictionary<string, Actor> actors = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Rect2> tags = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Color> colors = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> movement = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> shapes = new(StringComparer.Ordinal);
    private Archipelago terrain = null!;
    private Node3D? land;
    private Godot.Environment underwater = null!;
    private SurveyView? view;
    private FieldMap? map;
    private FieldTerrain? landscape;
    private Lighting? lighting => landscape?.Environment;
    private string? selected;
    private float rate;
    private double elapsed;
    public event Action<string>? Picked;
    public event Action<int, int>? GroundPicked;
    public event Action<int, int, bool>? Stroke;
    public event Action? EndStroke;
    public bool Painting { get; set; }
    public bool ShowTags { get; private set; } = true;
    public void SetLabels(bool enabled)
    {
        ShowTags = enabled;
        foreach (var actor in actors.Values)
            if (actor.Kit != null) actor.Kit.Visible = ShowTags && !Clean;
        QueueRedraw();
    }
    public bool Underwater => camera.Environment != null;
    public string[] VisibleIds => [.. actors.Where(kv => kv.Value.Model.Visible).Select(kv => kv.Key)];
    public static string LayerName(string layer) => layer switch
    {
        "air" => "空中", "ground" => "地上", "surface" => "海上", "underwater" => "水中", _ => "共通"
    };

    public void Configure(FieldStage field, bool reset)
    {
        bool rebuild = landscape != field.Land;
        if (rebuild)
        {
            if (land != null)
            {
                scene.RemoveChild(land);
                land.QueueFree();
            }
            landscape = field.Land;
            map = landscape.Map;
            land = new Node3D();
            scene.AddChild(land);
            terrain = new Archipelago(landscape);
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
        foreach (var team in field.Paint) colors[team.Id] = new(team.Color);
        movement.Clear();
        shapes.Clear();
        foreach (var type in field.Types)
        {
            movement[type.Id] = type.StepTicks;
            shapes[type.Id] = type.ShapeId;
        }
        if (rebuild) foreach (var id in actors.Keys.ToArray()) Remove(id);
    }

    private void Remove(string id)
    {
        var node = actors[id].Model;
        node.Visible = false;
        node.QueueFree();
        actors.Remove(id);
    }

    private Actor Resolve(SurveyUnit unit, GearNode? rig)
    {
        var trim = rig?.At("trim");
        var terminal = rig?.At("arena");
        var bag = rig?.At("pack");
        string shape = shapes[unit.Type];
        string badge = trim?.At("badge")?.Part ?? trim?.Part ?? "";
        Color team = colors.GetValueOrDefault(unit.Team, White);
        if (actors.TryGetValue(unit.Id, out var actor))
        {
            if (actor.Shape == shape && actor.Accent == team && actor.Badge == badge && actor.Terminal == terminal && actor.Bag == bag) return actor;
            Remove(unit.Id);
        }
        var model = VehicleModels.Create(shape, unit.Layer, badge, team, terrain, out var effect);
        scene.AddChild(model);
        model.Visible = false;
        actor = new Actor(model, unit.Layer, shape, badge, team, effect) { Terminal = terminal, Bag = bag };
        if (bag != null && CargoGear.Profile(rig!) is { } cargo)
        {
            actor.Cargo = VehicleModels.CargoKit(shape, cargo.Pack, cargo.Roll, cargo.Supply, cargo.Cover);
            model.AddChild(actor.Cargo);
        }
        if (terminal != null && ArenaGear.Profile(rig!) is { } profile)
        {
            actor.Profile = profile;
            actor.Kit = VehicleModels.ArenaKit(shape, team, profile.Style, profile.Accent);
            actor.Kit.Visible = ShowTags && !Clean;
            model.AddChild(actor.Kit);
        }
        return actors[unit.Id] = actor;
    }

    public void Present(SurveyView next, string? selection, float speed)
    {
        long advance = view == null ? -1 : next.Tick - view.Tick;
        bool moving = speed > 0 && advance >= 0;
        // Pausing a long step must freeze the visible body at the exact sub-tick position.
        // A seek, edited roster or change of audience still starts a fresh projection.
        bool sameFrame = advance == 0 && view!.Units.SequenceEqual(next.Units) && next.Tick != 0;
        bool reseat = selected != selection && Following;
        if (!moving || !view!.Units.Select(u => u.Id).SequenceEqual(next.Units.Select(u => u.Id))) Audio.Stop();
        selected = selection;
        view = next;
        if (!sameFrame) elapsed = next.Tick / (double)FieldScenario.TickHz;
        rate = speed;
        var ids = next.Units.Select(u => u.Id).ToHashSet(StringComparer.Ordinal);
        // A narrower perspective revokes the model, its trim, position, wake and shadows.
        if (actors.Count > 0 && actors.Keys.Any(id => !ids.Contains(id)))
            foreach (var id in actors.Keys.Where(id => !ids.Contains(id)).ToArray()) Remove(id);
        var offsets = SharedCells(next);
        for (int i = 0; i < next.Units.Length; i++)
        {
            var unit = next.Units[i];
            var actor = Resolve(unit, next.Equipment.IsEmpty ? null : next.Equipment[i]);
            actor.Receipt = unit.Arena;
            // Derive the pose from this view even after a seek or a change of audience.
            float yaw = next.Headings.IsEmpty ? 0 : next.Headings[i] switch
            {
                SurveyHeading.North => Mathf.Pi / 2,
                SurveyHeading.West => -Mathf.Pi,
                SurveyHeading.South => -Mathf.Pi / 2,
                _ => 0
            };
            var center = terrain.At(unit.Position);
            var target = center + offsets.GetValueOrDefault(unit.Id);
            var travel = center - actor.CellCenter;
            actor.CellCenter = center;
            bool discontinuity = !actor.Model.Visible || advance < 0 || advance > movement[unit.Type]
                || Mathf.Abs(travel.X) + Mathf.Abs(travel.Z) > Archipelago.Spacing + .01f;
            if (discontinuity || (!moving && !sameFrame))
            {
                // Do not draw a route from an earlier perspective, a seek or a previous setup.
                actor.TravelStart = actor.BankStart = null;
                actor.Start = actor.Target = target;
                actor.Fraction = 1;
                actor.StartYaw = actor.TargetYaw = yaw;
            }
            else if (actor.Target != target)
            {
                // A second visitor may reach the same cell while this model is still moving into it.
                if (actor.Fraction < 1) Pose(actor);
                actor.Start = actor.Fraction < 1 ? actor.Model.Position : actor.Target;
                actor.StartYaw = actor.Fraction < 1 ? actor.Model.Rotation.Y : actor.TargetYaw;
                if (actor.Shape == "jet" && Mathf.Abs(Mathf.AngleDifference(actor.TargetYaw, yaw)) > .02f)
                {
                    var direction = actor.Model.Transform.Basis.X;
                    actor.EntryYaw = Mathf.Atan2(-direction.Z, direction.X);
                    actor.BankStart = elapsed;
                }
                actor.TargetYaw = yaw;
                actor.Target = target;
                actor.Fraction = 0;
                // Continuous travel over a new cell boundary should not abruptly stop the wash.
                // A presentation-only offset at a shared stop cannot start a new wake.
                if (actor.Layer == "surface" || actor.Shape is "infantry" or "tank" or "carrier")
                {
                    if (travel == Vector3.Zero) actor.TravelStart = null;
                    else if (actor.TravelStart == null || elapsed - actor.Departed - actor.Seconds > .055)
                        actor.TravelStart = elapsed;
                }
                actor.Departed = elapsed;
                actor.Seconds = travel == Vector3.Zero ? .32f : movement[unit.Type] / (float)FieldScenario.TickHz;
            }
            actor.Model.Visible = true;
            Pose(actor);
        }
        if (Following && (selected == null || !ids.Contains(selected))) Rig.Free();
        if (reseat && Following) Visit(true);
        DrawScene();
    }

    protected override void Approach()
    {
        if (selected != null && actors.TryGetValue(selected, out var actor) && actor.Model.Visible)
            Rig.Transition(() => Rig.Visit(actor.Model.Transform, actor.Layer, false, actor.Shape));
    }

    public void Visit(bool follow)
    {
        if (selected == null || !actors.TryGetValue(selected, out var actor) || !actor.Model.Visible) return;
        Rig.Visit(actor.Model.Transform, actor.Layer, follow, actor.Shape);
        DrawScene();
    }

    protected override void UpdateLens()
    {
        if (terrain == null) return;
        if (Following && selected != null && actors.TryGetValue(selected, out var actor) && actor.Model.Visible)
            Rig.Track(actor.Model.Position);
        terrain.UpdateDisplay(camera.Position, elapsed, Quality == Detail.Light);
        var medium = camera.Position.Y < terrain.Sea ? underwater : null;
        if (camera.Environment != medium) camera.Environment = medium;
        NightLighting();
    }

    public override void _Process(double delta)
    {
        if (terrain == null || !IsVisibleInTree()) return;
        bool changed = Fly();
        if (rate > 0 && view != null)
        {
            var dt = (float)delta * rate;
            elapsed = Math.Min(elapsed + dt, (view.Tick + 1) / (double)FieldScenario.TickHz);
            foreach (var (id, actor) in actors)
            {
                if (!actor.Model.Visible || actor.Shape == "truck" && actor.Fraction >= 1 && actor.Kit == null) continue;
                // On large boards distant machinery only needs the poses submitted by Present.
                if (actors.Count > 32 && id != selected && camera.Position.DistanceSquaredTo(actor.Target) > 22500)
                    continue;
                Pose(actor);
            }
            changed = true;
        }
        if (changed) DrawScene();
        MixAudio(rate > 0 || FlightAudio);
    }

    internal override void RenderAudio(FieldSound mixer) =>
        mixer.Update(camera.Transform, Rig.Height, terrain.Sea, Underwater, lighting?.Weather == "rain",
            actors.Values.Where(a => a.Model.Visible).Select(a => (a.Shape is "infantry" or "jet" or "tank" or "carrier" or "ship" ? a.Shape : a.Layer, a.Model.Position, a.Fraction < 1)));

    internal (int X, int Z)? ProjectCell(Vector2 point)
    {
        if (map == null) return null;
        var eye = camera.ProjectRayOrigin(point);
        var ray = camera.ProjectRayNormal(point);
        bool aboveWater = eye.Y > terrain.Sea;
        float Above(Vector3 p) => p.Y - Mathf.Max(terrain.Height(p.X, p.Z), aboveWater ? terrain.Sea : float.MinValue);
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
