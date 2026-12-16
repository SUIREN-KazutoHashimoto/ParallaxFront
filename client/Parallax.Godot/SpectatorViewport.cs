using Godot;
using static Parallax.Client.Ui;

namespace Parallax.Client;

/// <summary>Common camera input and post-processing. Subclasses own the visible actors.</summary>
internal abstract partial class SpectatorViewport : Control
{
    protected readonly SubViewport viewport = new();
    protected readonly Node3D scene = new() { Name = "BoardView" };
    protected readonly Camera3D camera = new() { Name = "CameraRig" };
    private TextureRect texture = null!;
    private bool looking;
    private Vector2 pointer;
    public event Action? CameraChanged;
    public bool BlockInput { get; set; }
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
        texture = Add(this, new TextureRect
        {
            Material = new ShaderMaterial { Shader = GD.Load<Shader>("res://Lens.gdshader") },
            Texture = viewport.GetTexture(), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            MouseFilter = MouseFilterEnum.Ignore
        }, 0, 0, Size.X, Size.Y);
        texture.ShowBehindParent = true;
        Resized += () =>
        {
            viewport.Size = (Vector2I)Size;
            texture.Size = Size;
            DrawScene();
        };
    }

    public void Overview() { Rig.Overview(); DrawScene(); }
    public void Skim() { Rig.Skim(); DrawScene(); }
    public bool CameraKey(InputEventKey key, Action<string> notify)
    {
        if (key.Keycode == Key.G && !key.CtrlPressed) { Skim(); return true; }
        if (key.Keycode < Key.Key5 || key.Keycode > Key.Key9 || key.AltPressed || key.MetaPressed) return false;
        int index = (int)key.Keycode - (int)Key.Key0;
        string message = Rig.Viewpoint(index, key.CtrlPressed);
        if (message.Length > 0) notify(message);
        DrawScene();
        return true;
    }
    public void FreeCamera() { Rig.Free(); DrawScene(); }
    public void Zoom(float ratio) { Rig.Zoom(ratio); DrawScene(); }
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
    protected bool Fly(double delta) =>
        !BlockInput && GetViewport().GuiGetFocusOwner() is not LineEdit && GetWindow().HasFocus() && Rig.Process(delta);

    public void EndLook()
    {
        if (!looking) return;
        looking = false;
        Godot.Input.MouseMode = Godot.Input.MouseModeEnum.Visible;
        GetViewport().WarpMouse(pointer);
    }

    public override void _Input(InputEvent input)
    {
        if (!looking) return;
        if (input is InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: false } ||
            input is InputEventKey { Keycode: Key.Escape } || BlockInput)
            EndLook();
        if (looking && input is InputEventMouseMotion motion)
        {
            Rig.Look(motion.Relative);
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
