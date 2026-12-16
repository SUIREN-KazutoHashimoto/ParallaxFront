using Godot;
using Parallax.App;
using Parallax.Core;
using static Parallax.Client.Ui;

namespace Parallax.Client;

/// <summary>All visible actors and tags are generated from the current perspective's projection.</summary>
internal partial class BoardView : SpectatorViewport
{
    private readonly Dictionary<string, Node3D> pieces = [];
    private readonly Dictionary<string, float> targets = [];
    private readonly Dictionary<string, Rect2> pickRegions = [];
    private Node3D beacon = null!, land = null!, actors = null!;
    private Landscape terrain = null!;
    private Board map;
    private Palette palette = null!;
    private string? selected;
    private Observation current = null!;
    private bool isGlobal, audible;
    private float slideTime;
    private double animationFrom, animationTime;
    private readonly Dictionary<string, float> previous = [];

    public event Action<string?>? Picked;
    public event Action<int>? Placed;
    public bool Editing { get; set; }
    public int MarkerX => current.MarkerX;
    public string[] VisibleIds => pieces.Where(p => p.Value.Visible).Select(p => p.Key).ToArray();

    public void Configure(ScenarioSnapshot scenario, Palette colors)
    {
        map = scenario.Board;
        palette = colors;
        if (terrain == null || terrain.RoadZ != scenario.Lane * Landscape.Scale)
        {
            if (land != null)
            {
                scene.RemoveChild(land);
                land.QueueFree();
            }
            terrain = new Landscape(scenario.Lane * Landscape.Scale);
            land = new Node3D();
            scene.AddChild(land);
            terrain.Build(land);
            land.AddChild(Forest.Create(terrain.Height, terrain.RoadZ, 3987, terrain.AddWind));
            Meadow.Build(land, terrain);
            land.AddChild(Farmstead.Create(terrain));
            var border = Landmarks.Posts(new Color("ee9c44"), false);
            land.AddChild(border);
            border.Position = At(map.GroundMaxX * Landscape.Scale, 0);
            Rig.Setup(terrain);
        }
        pieces.Clear();
        targets.Clear();
        previous.Clear();
        if (actors != null)
        {
            scene.RemoveChild(actors);
            actors.QueueFree();
        }
        actors = new Node3D();
        scene.AddChild(actors);
        foreach (var piece in scenario.Units)
        {
            var model = VehicleModels.Create(piece.Layer == Layer.Air, TeamColor(colors, piece.Team), terrain.Grain);
            actors.AddChild(model);
            pieces.Add(piece.Id, model);
        }
        beacon = Landmarks.Posts(new Color(palette.Marker), true);
        actors.AddChild(beacon);
        DrawScene();
    }

    private Vector3 At(float x, float altitude) => new(x, terrain.Height(x, terrain.RoadZ) + altitude, terrain.RoadZ);

    private void PositionModel(UnitView unit, float x)
    {
        var piece = unit.Self;
        bool airborne = piece.Layer == Layer.Air;
        var model = pieces[piece.Id];
        model.Position = At(x, Landscape.Scale * piece.Y);
        float rise = terrain.Height(x + 1.4f, terrain.RoadZ) - terrain.Height(x - 1.4f, terrain.RoadZ);
        model.Rotation = new(0, 0, Mathf.Atan2(rise, 2.8f));
        VehicleModels.Animate(model, airborne, x, animationTime);
    }

    public void Present(Observation frame, string? selection, bool global, bool interpolate)
    {
        var lastSelected = selected;
        double nextTime = frame.Tick / (double)MarkerBoard.TickHz;
        animationFrom = interpolate && nextTime > animationTime && current != null && frame.Tick >= current.Tick
            ? animationTime : nextTime;
        animationTime = animationFrom;
        if (!interpolate || current == null || !current.Units.Select(u => u.Self.Id).SequenceEqual(frame.Units.Select(u => u.Self.Id)))
            Audio.Stop();
        audible = interpolate;
        current = frame;
        selected = selection;
        isGlobal = global;
        if (selected == null && Following) Rig.Free();
        beacon.Position = At(frame.MarkerX * Landscape.Scale, 0);
        slideTime = 0;
        previous.Clear();
        foreach (var (key, node) in pieces)
        {
            var unit = frame.Units.FirstOrDefault(u => u.Self.Id == key);
            bool visible = node.Visible;
            node.Visible = unit != null;
            if (unit == null) { targets.Remove(key); continue; }
            float x = unit.Self.X * Landscape.Scale;
            if (interpolate && visible && targets.ContainsKey(key) && node.Position.X != x)
                previous[key] = node.Position.X;
            else
                PositionModel(unit, x);
            targets[key] = x;
        }
        if (Following && selected != lastSelected) Follow();
        DrawScene();
    }

    protected override void Approach() => Rig.Transition(Rig.Roadside);
    public void Roadside() { Rig.Roadside(); DrawScene(); }
    public void Follow()
    {
        if (selected == null || !targets.ContainsKey(selected)) return;
        Rig.Follow(pieces[selected].Position, current.Units.Single(p => p.Self.Id == selected).Self.Layer == Layer.Air);
        DrawScene();
    }


    protected override void UpdateLens()
    {
        if (Following && selected != null && targets.ContainsKey(selected)) Rig.Track(pieces[selected].Position);
        terrain?.UpdateDisplay(camera.Position, animationTime, Quality == Detail.Light);
    }

    public float InterpolationSeconds { get; set; } = .1f;

    public override void _Process(double delta)
    {
        if (current == null || !IsVisibleInTree()) return;
        bool changed = false;
        if (previous.Count > 0 || animationTime < current.Tick / (double)MarkerBoard.TickHz)
        {
            slideTime = Mathf.Clamp(slideTime + (float)delta / InterpolationSeconds, 0, 1);
            animationTime = Mathf.Lerp(animationFrom, current.Tick / (double)MarkerBoard.TickHz, slideTime);
            foreach (var unit in current.Units)
            {
                string id = unit.Self.Id;
                PositionModel(unit, previous.TryGetValue(id, out float from)
                    ? Mathf.Lerp(from, targets[id], slideTime) : targets[id]);
            }
            if (slideTime >= 1)
            {
                animationTime = current.Tick / (double)MarkerBoard.TickHz;
                previous.Clear();
            }
            changed = true;
        }
        changed |= Fly(delta);
        if (changed) DrawScene();
        MixAudio(audible);
    }

    internal override void RenderAudio(FieldSound mixer) =>
        mixer.Update(camera.Transform, Rig.Height, null, false, false, current.Units.Select(unit =>
            (unit.Self.Layer == Layer.Air ? "air" : "ground", pieces[unit.Self.Id].Position, previous.ContainsKey(unit.Self.Id))));

    protected override void Hit(Vector2 point)
    {
        if (current == null) return;
        foreach (var (key, region) in pickRegions)
            if (region.HasPoint(point)) { Picked?.Invoke(key); return; }
        foreach (var u in current.Units)
        {
            var pos = pieces[u.Self.Id].Position + Vector3.Up;
            if (!camera.IsPositionBehind(pos) && camera.UnprojectPosition(pos).DistanceTo(point) < 23)
            { Picked?.Invoke(u.Self.Id); return; }
        }
        if (Editing && selected != null)
        {
            // Intersect the visual terrain, then convert once to the nearest integer lane coordinate.
            Vector3 origin = camera.ProjectRayOrigin(point);
            Vector3 ray = camera.ProjectRayNormal(point);
            for (float d = 0; d < 1600; d += .25f)
            {
                var p = origin + ray * d;
                if (p.Y > terrain.Height(p.X, p.Z)) continue;
                if (p.Z >= -1 && p.Z <= map.MaxZ * Landscape.Scale + 1)
                {
                    Placed?.Invoke(Mathf.RoundToInt(p.X / Landscape.Scale));
                    return;
                }
                break;
            }
        }
        Picked?.Invoke(null);
    }

    public override void _Draw()
    {
        pickRegions.Clear();
        if (current == null || Clean) return;
        bool overview = Rig.Mode == CameraMode.Overview;
        if (overview)
        {
            var left = camera.UnprojectPosition(At(0, 0));
            var edge = camera.UnprojectPosition(At(map.GroundMaxX * Landscape.Scale, 0));
            var end = camera.UnprojectPosition(At(map.MaxX * Landscape.Scale, 0));
            DrawDashedLine(left, edge, new Color("dffade9b"), 2, 7);
            DrawDashedLine(edge, end, new Color("ecf4fe84"), 2, 7);
            DrawLine(edge, edge + Vector2.Down * 72, White, 1);
            Tag(edge, edge + new Vector2(-78, 72), $"地上境界   X {map.GroundMaxX}", White, 156, false);
            for (int x = 0; x <= map.MaxX; x += 10)
            {
                Vector2 tick = camera.UnprojectPosition(At(x * Landscape.Scale, 0)) + Vector2.Down * 138;
                DrawLine(tick, tick + Vector2.Down * 7, White, 1.4f);
                if (isGlobal) ShadowText(tick + new Vector2(-20, 27), x.ToString(), 40, 14);
            }
        }

        Rect2? markerBox = null;
        if (Project(beacon.Position + Vector3.Up * 2, out var marker))
        {
            var color = new Color(palette.Marker);
            var lift = overview ? 155 : 82;
            markerBox = Tag(marker, marker + new Vector2(-64, -lift), (isGlobal ? "目標" : "認識") + $"   X {current.MarkerX}", color, 128, false);
            DrawPolyline([marker + Vector2.Up * 9, marker + Vector2.Right * 8, marker + Vector2.Down * 9,
                marker + Vector2.Left * 8, marker + Vector2.Up * 9], color, 2, true);
        }
        foreach (var unit in current.Units)
        {
            var piece = unit.Self;
            var pos = pieces[piece.Id].Position;
            if (!Project(pos + Vector3.Up * (piece.Y == 0 ? 2.5f : 1), out Vector2 point)) continue;
            if (overview && piece.Layer == Layer.Air)
                DrawDashedLine(point, camera.UnprojectPosition(At(pos.X, 0)), new Color("ffffffb2"), 1.5f, 4);
            bool active = selected == piece.Id;
            var accent = TeamColor(palette, piece.Team).Lightened(.38f);
            var offset = new Vector2(overview ? 22 : -55, piece.Layer == Layer.Ground && overview ? 18 : -55);
            if (point.X + offset.X + 110 > Size.X) offset.X = -126;
            if (markerBox is Rect2 reserved && reserved.Grow(6).Intersects(new Rect2(point + offset, new Vector2(110, 31))))
                offset.X = point.X < reserved.GetCenter().X ? -128 : 30;
            if (overview && piece.Layer == Layer.Ground && Math.Abs(piece.X - map.GroundMaxX) <= 12)
                offset = new(-129, 16);
            var box = Tag(point, point + offset, $"{Short(piece.Id, 6)}  X {piece.X}", accent, 110, active);
            pickRegions[piece.Id] = box;
            if (overview)
            {
                DrawCircle(point, 7, Ink);
                DrawCircle(point, 5, accent);
                if (active) DrawArc(point, 13, 0, Mathf.Tau, 32, accent, 2, true);
            }
        }
    }

    private bool Project(Vector3 pos, out Vector2 pixel)
    {
        pixel = camera.UnprojectPosition(pos);
        return !camera.IsPositionBehind(pos) && new Rect2(Vector2.Zero, Size).HasPoint(pixel);
    }

    private void ShadowText(Vector2 at, string text, float width, int size)
    {
        DrawString(Bold, at + Vector2.One, text, HorizontalAlignment.Center, width, size, Ink);
        DrawString(Bold, at, text, HorizontalAlignment.Center, width, size, White);
    }

    private Rect2 Tag(Vector2 anchor, Vector2 point, string text, Color tint, float width, bool active)
    {
        point = point.Clamp(new Vector2(8, 73), Size - new Vector2(width + 8, 88));
        Rect2 box = new(point, new Vector2(width, 31));
        Vector2 end = anchor.Clamp(box.Position, box.End);
        DrawLine(anchor, end, tint, 1.4f, true);
        DrawStyleBox(Style(active ? tint : new Color("101712ed"), tint, 3), box);
        DrawString(Bold, point + new Vector2(3, 21), text, HorizontalAlignment.Center,
            width - 6, 15, active ? Ink : tint);
        return box;
    }
}
