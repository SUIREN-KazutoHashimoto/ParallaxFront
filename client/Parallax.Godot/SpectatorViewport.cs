using Godot;
using static Parallax.Client.Ui;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace Parallax.Client;

internal enum Detail { Standard, High, Light }

/// <summary>Common camera input and post-processing. Subclasses own the visible actors.</summary>
internal abstract partial class SpectatorViewport : Control
{
    protected readonly SubViewport viewport = new();
    protected readonly Node3D scene = new() { Name = "BoardView" };
    protected readonly Camera3D camera = new() { Name = "CameraRig" };
    private TextureRect texture = null!;
    private bool looking;
    private Vector2 pointer;
    private readonly HashSet<Key> pressed = [];
    public event Action? CameraChanged;
    private static bool muted;
    private static Detail preferred;
    internal Detail Quality { get; private set; } = Detail.Standard;
    internal void SetQuality(Detail choice)
    {
        preferred = choice;
        if (Quality == choice) return;
        Quality = choice;
        viewport.Msaa3D = choice == Detail.High ? Viewport.Msaa.Msaa4X : Viewport.Msaa.Disabled;
        // Scale just the 3D render buffer. UI anchors, world projections and picking keep the same size.
        viewport.Scaling3DScale = choice == Detail.Light ? .50f : 1f;
        ((ShaderMaterial)texture.Material).SetShaderParameter("compact_filter", choice == Detail.Light);
        DrawScene();
    }

    internal void CycleQuality(Action<string> notify)
    {
        SetQuality(Quality switch { Detail.Standard => Detail.High, Detail.High => Detail.Light, _ => Detail.Standard });
        notify(Quality switch
        {
            Detail.High => "画質   高精細   /   4× MSAA",
            Detail.Light => "画質   軽量   /   描画解像度 50%・影を軽減",
            _ => "画質   標準"
        });
    }

    protected FieldSound Audio { get; private set; } = null!;
    public bool BlockInput
    {
        get;
        set
        {
            field = value;
            if (value)
            {
                Audio?.Stop();
                SuspendInput();
            }
        }
    }
    public bool Clean { get; set; }
    public FieldCamera Rig { get; private set; } = null!;
    public bool Following => Rig.Mode == CameraMode.Follow;

    public void Initialize()
    {
        ClipContents = true;
        MouseFilter = MouseFilterEnum.Stop;
        viewport.Size = (Vector2I)Size;
        viewport.OwnWorld3D = true;
        viewport.Msaa3D = Viewport.Msaa.Disabled;
        viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
        AddChild(viewport);
        viewport.AddChild(scene);
        scene.AddChild(camera);
        camera.Current = true;
        Rig = new(camera);
        Audio = new(this);
        texture = Add(this, new TextureRect
        {
            Material = new ShaderMaterial { Shader = GD.Load<Shader>("res://Lens.gdshader") },
            Texture = viewport.GetTexture(), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            MouseFilter = MouseFilterEnum.Ignore
        }, 0, 0, Size.X, Size.Y);
        texture.ShowBehindParent = true;
        SetQuality(preferred);
        VisibilityChanged += () =>
        {
            SuspendInput();
            if (IsVisibleInTree()) SetQuality(preferred);
        };
        Resized += () =>
        {
            viewport.Size = (Vector2I)Size;
            texture.Size = Size;
            if (Rig.Mode == CameraMode.Overview) Rig.Overview();
            DrawScene();
        };
    }

    public void Overview() { Rig.Overview(); DrawScene(); }
    public void Skim() { Rig.Skim(); DrawScene(); }
    public bool CameraKey(InputEventKey key, Action<string> notify)
    {
        if (key.ShiftPressed && !key.CtrlPressed && key.Keycode is Key.R or Key.Home or Key.G)
        {
            if (key.Keycode == Key.Home) Rig.Transition(Rig.Overview);
            else if (key.Keycode == Key.G) Rig.Transition(() => { Rig.Free(); Rig.Skim(); });
            else Approach();
            DrawScene();
            return true;
        }
        if (key.Keycode == Key.F2) { CycleQuality(notify); return true; }
        if (key.Keycode == Key.M && !key.CtrlPressed)
        {
            muted = !muted;
            if (muted) Audio.Stop();
            notify(muted ? "観戦音をオフにしました" : "観戦音をオンにしました");
            return true;
        }
        if (key.Keycode == Key.G && !key.CtrlPressed) { Skim(); return true; }
        var digit = key.PhysicalKeycode is >= Key.Key5 and <= Key.Key9 ? key.PhysicalKeycode : key.Keycode;
        if (digit < Key.Key5 || digit > Key.Key9 || key.AltPressed || key.MetaPressed) return false;
        int index = (int)digit - (int)Key.Key0;
        string message = Rig.Viewpoint(index, key.CtrlPressed, key.ShiftPressed);
        if (message.Length > 0) notify(message);
        DrawScene();
        return true;
    }
    public void FreeCamera() { Rig.Free(); DrawScene(); }
    public void Zoom(float ratio) { Rig.Zoom(ratio); DrawScene(); }
    protected void MixAudio(bool running)
    {
        if (!running || muted || BlockInput || !GetWindow().HasFocus()) Audio.Stop();
        else RenderAudio(Audio);
    }

    protected abstract void Approach();
    internal abstract void RenderAudio(FieldSound mixer);
    protected abstract void Hit(Vector2 point);
    protected virtual bool OnPointer(InputEvent input) => false;
    protected virtual void UpdateLens() { }
    protected void DrawScene()
    {
        UpdateLens();
        viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
        QueueRedraw();
        CameraChanged?.Invoke();
    }

    private bool CanFly => !BlockInput && IsVisibleInTree() && GetViewport().GuiGetFocusOwner() is not LineEdit
        && GetWindow().HasFocus();

    private void SuspendInput()
    {
        pressed.Clear();
        Rig?.SuspendInput();
    }

    protected bool Fly()
    {
        if (!CanFly) { SuspendInput(); return false; }
        int Down(Key key) => pressed.Contains(key) || Godot.Input.IsPhysicalKeyPressed(key) ? 1 : 0;
        var axes = new Vector3(Down(Key.D) - Down(Key.A), Down(Key.E) - Down(Key.Q), Down(Key.W) - Down(Key.S));
        var sight = new Vector2(Down(Key.L) - Down(Key.J), Down(Key.K) - Down(Key.I));
        var controls = new FieldCamera.Controls(axes, sight, pressed.Contains(Key.Shift) || Godot.Input.IsKeyPressed(Key.Shift),
            pressed.Contains(Key.Ctrl) || Godot.Input.IsKeyPressed(Key.Ctrl));
        pressed.Clear();
        return Rig.Process(Stopwatch.GetTimestamp(), controls);
    }

    public void EndLook()
    {
        // The owner can be leaving the tree after its child viewport has already detached.
        bool active = IsInsideTree() && GetWindow().HasFocus();
        if (!active) SuspendInput();
        if (!looking) return;
        looking = false;
        Godot.Input.MouseMode = Godot.Input.MouseModeEnum.Visible;
        if (active) GetViewport().WarpMouse(pointer);
    }

    public override void _Input(InputEvent input)
    {
        // A quick tap may be pressed and released between two frames of a slow renderer.
        if (input is InputEventKey { Pressed: true, Echo: false } key &&
            key.PhysicalKeycode is Key.W or Key.A or Key.S or Key.D or Key.Q or Key.E or Key.I or Key.J or Key.K or Key.L &&
            CanFly)
        {
            pressed.Add(key.PhysicalKeycode);
            if (key.ShiftPressed) pressed.Add(Key.Shift);
            if (key.CtrlPressed) pressed.Add(Key.Ctrl);
        }
        if (!looking) return;
        if (input is InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: false } ||
            input is InputEventKey { Keycode: Key.Escape } || BlockInput)
            EndLook();
        if (looking && input is InputEventMouseMotion motion)
        {
            Rig.Look(motion.ScreenRelative);
            DrawScene();
            GetViewport().SetInputAsHandled();
        }
    }

    public override void _GuiInput(InputEvent input)
    {
        if (BlockInput) return;
        if (OnPointer(input)) return;
        if (input is InputEventMouseMotion drag && (drag.ButtonMask & MouseButtonMask.Middle) != 0)
        {
            Rig.Pan(drag.Relative);
            DrawScene();
        }
        if (input is not InputEventMouseButton { Pressed: true } click) return;
        if (click.ButtonIndex == MouseButton.WheelUp) Zoom(1.12f);
        if (click.ButtonIndex == MouseButton.WheelDown) Zoom(1 / 1.12f);
        if (click.ButtonIndex == MouseButton.Right)
        {
            GetViewport().GuiReleaseFocus();
            pointer = GetViewport().GetMousePosition();
            looking = true;
            Godot.Input.MouseMode = Godot.Input.MouseModeEnum.Captured;
        }
        if (click.ButtonIndex == MouseButton.Left && !Clean) Hit(click.Position);
    }
}
