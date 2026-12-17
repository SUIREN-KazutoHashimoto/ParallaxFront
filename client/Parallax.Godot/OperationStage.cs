using Godot;
using Parallax.Core.Operations;

namespace Parallax.Client;

/// <summary>
/// Spectator-only projection of an operation. The renderer, camera, sound and pick targets
/// all use the same visible frame. No link back to the live simulation is needed here.
/// </summary>
internal partial class OperationStage : SubViewportContainer
{
    private readonly SubViewport viewport = new() { OwnWorld3D = true };
    private readonly Dictionary<int, int> indices = [];
    private OpLandscape landscape = null!;
    private OpPopulation population = null!;
    private OpView? current, previous;
    private bool dirty;
    private int selected = -1;
    private readonly Control marker = new() { MouseFilter = MouseFilterEnum.Ignore };
    public bool Tags
    {
        get => marker.Visible;
        set { marker.Visible = value; marker.QueueRedraw(); }
    }
    public Camera3D Camera { get; } = new() { Name = "Spectator", Far = 12_000, Near = .15f, Fov = 53 };
    public OpEffects Effects { get; private set; } = null!;
    public event Action<int>? Picked;
    public int Following { get; private set; } = -1;
    public float Rate { get; set; } = 1;
    public bool Playing
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            previous = null;
            dirty = true;
            UpdateMute();
        }
    }
    public bool Muted
    {
        get;
        set { field = value; UpdateMute(); }
    }
    public bool BlockInput
    {
        get;
        set
        {
            field = value;
            if (field) ReleaseInput();
            UpdateMute();
        }
    }

    public float Scale3D
    {
        get => viewport.Scaling3DScale;
        set
        {
            viewport.Scaling3DScale = Mathf.Clamp(value, .5f, 1f);
            if (Material is ShaderMaterial filter)
                filter.SetShaderParameter("compact_filter", value <= .5f);
            dirty = true;
        }
    }

    // Supplied by the match clock. A dropped frame, a seek or a change of perspective
    // cannot extrapolate anyone's position or blend it with a previously visible unit.
    public float TickFraction
    {
        get;
        set
        {
            float next = Mathf.Clamp(value, 0f, 1f);
            if (previous != null && field != next) dirty = true;
            field = next;
        }
    } = 1;
    private float Blend => previous != null && Playing ? TickFraction : 1;

    public void Initialize()
    {
        Stretch = true;
        ClipContents = true;
        MouseTarget = true;
        MouseFilter = MouseFilterEnum.Stop;
        Material = new ShaderMaterial { Shader = GD.Load<Shader>("res://Lens.gdshader") };
        AddChild(viewport);
        AddChild(marker);
        marker.Draw += DrawMarker;
        var world = new Node3D { Name = "Operation" };
        viewport.AddChild(world);
        world.AddChild(Camera);
        Camera.Current = true;
        landscape = new OpLandscape(world);
        population = new OpPopulation(world);
        Effects = new OpEffects(world);
        VisibilityChanged += OnVisibility;
        Resized += Invalidate;
        GetWindow().FocusExited += ReleaseInput;
        ProcessPriority = 200;
        UpdateMute();
        Overview();
    }

    private void Invalidate() => dirty = true;

    public override void _ExitTree()
    {
        GetWindow().FocusExited -= ReleaseInput;
        ReleaseInput();
    }

    private void OnVisibility()
    {
        if (!IsVisibleInTree()) ReleaseInput();
        UpdateMute();
        dirty = true;
    }

    private void UpdateMute()
    {
        if (Effects != null) Effects.Muted = Muted || !Playing || BlockInput || !IsVisibleInTree();
    }

    public void Present(OpView view)
    {
        bool first = current == null;
        bool continuous = Playing && current != null && current.Tick + 1 == view.Tick &&
            current.Units.Length == view.Units.Length;
        indices.Clear();
        for (int i = 0; i < view.Units.Length; i++)
        {
            ref readonly var unit = ref view.Units[i];
            if (continuous)
            {
                ref readonly var before = ref current!.Units[i];
                if (unit.Index != before.Index || !ReferenceEquals(unit.Entry, before.Entry))
                    continuous = false;
            }
            if (OpPopulation.Shown(unit)) indices[unit.Index] = i;
        }

        if (!indices.ContainsKey(selected)) selected = -1;
        if (Following >= 0 && (!indices.TryGetValue(Following, out int slot) ||
            view.Units[slot].Entry.Id != subject))
            DetachSubject();

        previous = continuous ? current : null;
        current = view;
        dirty = true;
        // A wide three-quarter view looks down the first column of the standard scenario.
        // A custom scenario opens on its geography, without selecting any hidden actor.
        if (first && view.Units.Length == 1872 && indices.TryGetValue(807, out int lead)
            && view.Units[lead].Entry is { Id: "A0808", Kind: Kind.Tank })
            Track(807, opening: true);
    }

    private Vector3 PointAt(int slot)
    {
        Vector3 now = OpPopulation.Point(current!.Units[slot]);
        if (previous == null || Blend >= 1 || !OpPopulation.Shown(previous.Units[slot])) return now;
        return OpPopulation.Point(previous.Units[slot]).Lerp(now, Blend);
    }

    public Vector3 PositionOf(int index)
    {
        if (!indices.TryGetValue(index, out int slot)) return Vector3.Zero;
        return !dirty && population.TryPoint(index, out var drawn) ? drawn : PointAt(slot);
    }

    // Draw once per presented frame, after the desk has advanced both simulation and clock.
    // This also handles exact camera placements made by an offline frame recorder.
    private void Render()
    {
        if (!dirty || current == null || !IsVisibleInTree()) return;
        if (Following >= 0) AimAtSubject();
        dirty = false;
        var eye = Camera.Position;
        float fraction = Blend;
        landscape.Update(eye, (current.Tick - 1 + fraction) * .1, current);
        population.Update(current, eye, selected, fraction);
        Effects.Update(current, eye, fraction);
        viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
    }

    private static (float Lift, float Radius) Silhouette(Kind kind) => kind switch
    {
        Kind.Infantry => (.95f, .82f),
        Kind.Warship or Kind.Support => (4f, 12f),
        Kind.Boat or Kind.Sub => (.9f, 4f),
        Kind.Cargo => (.8f, 11f),
        Kind.Jet or Kind.Twin or Kind.Sweep or Kind.Delta => (.55f, 7f),
        Kind.Helicopter or Kind.Tilt => (.75f, 5f),
        _ => (1.36f, 3.2f)
    };

    public void Mark(int index)
    {
        int next = indices.ContainsKey(index) ? index : -1;
        if (selected == next) return;
        selected = next;
        dirty = true;
        marker.QueueRedraw();
    }

    // A single marker for a distant selected unit. At close range keep the model unobscured.
    private void DrawMarker()
    {
        if (!indices.TryGetValue(selected, out int slot) || current == null) return;
        var unit = current.Units[slot];
        var (lift, radius) = Silhouette(unit.Entry.Kind);
        var at = PointAt(slot) + Vector3.Up * lift;
        var eye = Camera.Position;
        if (Camera.IsPositionBehind(at) || Occluded(eye, at)) return;
        var centre = Camera.UnprojectPosition(at).Round();
        if (!new Rect2(Vector2.Zero, Size).HasPoint(centre)) return;
        float extent = radius * Size.Y / (2 * eye.DistanceTo(at) * Mathf.Tan(Mathf.DegToRad(.5f * Camera.Fov)));
        if (extent > 95 || (extent > 44 && selected == Following)) return;
        var accent = unit.Entry.Team == 0 ? new Color("70e4ed") : new Color("ff9479");
        var shade = new Color("08141fde");
        float r = Mathf.Ceil(Math.Max(extent + 6, 11));
        for (int x = -1; x <= 1; x += 2)
        for (int y = -1; y <= 1; y += 2)
        {
            Vector2 corner = centre + new Vector2(x, y) * r;
            Vector2 side = corner - new Vector2(x * 7, 0);
            Vector2 top = corner - new Vector2(0, y * 7);
            marker.DrawLine(corner, side, shade, 4);
            marker.DrawLine(corner, top, shade, 4);
            marker.DrawLine(corner, side, accent, 2);
            marker.DrawLine(corner, top, accent, 2);
        }
        string id = Ui.Short(unit.Entry.Id, 10);
        float width = Ui.Bold.GetStringSize(id, fontSize: 14).X + 14;
        Vector2 label = centre - new Vector2(width / 2, r + 27);
        marker.DrawRect(new Rect2(label, new(width, 21)), shade);
        marker.DrawString(Ui.Bold, label + new Vector2(7, 16), id, fontSize: 14, modulate: accent);
    }

    // Select the closest silhouette to the mouse, rather than the first in roster order.
    // Positions, including the distance test, come only from the current visible population.
    private void Pick(Vector2 point)
    {
        if (current == null) return;
        float best = float.PositiveInfinity;
        int hit = -1;
        var eye = Camera.Position;
        var ray = Camera.ProjectRayNormal(point);
        float perPixel = 2 * Mathf.Tan(Mathf.DegToRad(Camera.Fov * .5f)) / Mathf.Max(Size.Y, 1f);
        foreach (var (index, slot) in indices)
        {
            var (lift, radius) = Silhouette(current.Units[slot].Entry.Kind);
            Vector3 target = PositionOf(index) + Vector3.Up * lift;
            Vector3 offset = target - eye;
            float along = offset.Dot(ray);
            if (along < Camera.Near || along > Camera.Far) continue;
            float distance = (offset - ray * along).Length();
            float margin = Mathf.Max(10f * perPixel * along, radius);
            if (distance > margin) continue;
            float score = distance / margin + Mathf.Min(1, along * .0005f) * .12f;
            if (score >= best || Occluded(eye, target)) continue;
            best = score;
            hit = index;
        }
        if (hit < 0) return;
        selected = hit;
        dirty = true;
        Picked?.Invoke(hit);
    }

    private static bool Occluded(Vector3 eye, Vector3 at)
    {
        int steps = Mathf.Clamp(Mathf.CeilToInt(eye.DistanceTo(at) / 4), 4, 512);
        for (int i = 1; i < steps; i++)
        {
            var p = eye.Lerp(at, i / (float)steps);
            if (p.Y < Surface(p)) return true;
        }
        return false;
    }
}
