using System.Collections.Immutable;
using Godot;
using Parallax.Core.Fields;
using static Godot.HorizontalAlignment;
using static Parallax.Client.Ui;

namespace Parallax.Client;

internal partial class FieldDesk
{
    private Control? loadoutPreview;
    private Button previewBack = null!, previewFit = null!, previewFocus = null!;
    private TextureRect modelView = null!;
    private Archipelago? previewStage;

    private void DismissPreview()
    {
        if (loadoutPreview == null) return;
        loadoutPreview.Visible = false;
        loadoutPreview.QueueFree();
        loadoutPreview = null;
    }

    // A fitting room is isolated from the board. The mesh and its appearance are the only shared code.
    private static Archipelago PreviewStage()
    {
        const int size = 12;
        var flags = Enumerable.Repeat(true, size * size).ToImmutableArray();
        var grid = new FieldMap(size, size, -2, [.. Enumerable.Repeat(0, size * size)], flags);
        return new(new FieldTerrain(grid, new(14, "clear"), 0, flags, true));
    }

    private Node3D PreviewBody(string shape, Color team, GearNode gear, out Node3D? cargo)
    {
        string layer = shape switch
        {
            "jet" or "vtol" => "air", "ship" or "boat" => "surface", "sub" => "underwater", _ => "ground"
        };
        var trim = gear.At("trim");
        var badge = trim?.At("badge")?.Part ?? trim?.Part ?? "";
        var display = VehicleModels.Create(shape, layer, badge, team, previewStage ??= PreviewStage(), out _);
        switch (shape)
        {
            case "infantry":
                VehicleModels.March(display, 0, 0, .3, 0);
#if DEBUG
                foreach (string foot in new[] { "LeftBoot", "RightBoot" })
                    if (Math.Abs(display.GetNode<Node3D>(foot).Position.Y - .104f) > .02f)
                        throw new InvalidOperationException("Foot contact is not on the fitting room floor.");
#endif
                break;
            case "tank": case "carrier": VehicleModels.RollArmor(display, shape == "tank", 0, 0, Vector4.Zero); break;
            case "jet": VehicleModels.FlyJet(display, 0, 0, 0, 0); break;
            case "ship": VehicleModels.SailShip(display, 0, 0, 0); break;
            case "boat": case "sub": VehicleModels.AnimateMarine(display, shape == "sub", 0, false, 0, 0); break;
            case "truck": VehicleModels.Suspension(display, Vector4.Zero, 0, 0); break;
            case "vtol": VehicleModels.Animate(display, true, 0, .35); break;
        }
        foreach (var name in new[] { "WheelDust", "Waterline", "Contact" })
            if (display.GetNodeOrNull<Node3D>(name) is { } effect) effect.Visible = false;
        if (ArenaGear.Profile(gear) is { } arena)
        {
            var kit = VehicleModels.ArenaKit(shape, team, arena.Style, arena.Accent);
            display.AddChild(kit);
            VehicleModels.PoseArenaKit(kit, 0, 1, 0, false);
        }
        cargo = null;
        if (CargoGear.Profile(gear) is { } bag)
        {
            cargo = VehicleModels.CargoKit(shape, bag.Pack, bag.Roll, bag.Supply, bag.Cover);
            display.AddChild(cargo);
            VehicleModels.PoseCargoKit(cargo);
        }
        return display;
    }

    private static void PreviewLighting(Node parent, float size, float floor)
    {
        parent.AddChild(new WorldEnvironment
        {
            Environment = new Godot.Environment
            {
                BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = new("242e2e"),
                AmbientLightSource = Godot.Environment.AmbientSource.Color,
                AmbientLightColor = new("d9e5ec"), AmbientLightEnergy = .37f
            }
        });
        void Light(float x, float y, string paint, float strength, bool shadow = false) =>
            parent.AddChild(new DirectionalLight3D
            {
                LightColor = new(paint), LightEnergy = strength, ShadowEnabled = shadow,
                DirectionalShadowMaxDistance = 5 * size, RotationDegrees = new(x, y, 0)
            });
        Light(-49, -38, "fff0d8", .91f, true);
        Light(-24, 126, "c5defa", .67f);
        Light(-5, 41, "d9e6f1", .23f);
        void Plinth(float radius, float height, string color) =>
            parent.AddChild(new MeshInstance3D
            {
                Mesh = new CylinderMesh { TopRadius = radius, BottomRadius = radius, RadialSegments = 96,
                    Height = height, Material = new StandardMaterial3D { AlbedoColor = new(color), Roughness = .85f } },
                Position = Vector3.Up * (floor - .075f * size + height / 2)
            });
        Plinth(.62f * size, .056f * size, "353f3e");
        Plinth(.61f * size, .062f * size, "8b9667");
        Plinth(.604f * size, .075f * size, "465150");
    }

    private static Aabb? PreviewBounds(Node root)
    {
        Aabb? result = root is MeshInstance3D { Mesh: { } mesh } item ? item.GlobalTransform * mesh.GetAabb() : null;
        foreach (var child in root.GetChildren())
            if (PreviewBounds(child) is { } box) result = result?.Merge(box) ?? box;
        return result;
    }

    private void PreviewLoadout(string shape, string teamColor, GearNode gear)
    {
        if (dialog == null || loadoutPreview != null) return;
        GetViewport().GuiReleaseFocus();
        var veil = loadoutPreview = Add(dialog, new Control { MouseFilter = MouseFilterEnum.Stop }, 0, 0, 1440, 900);
        Rect(veil, 0, 0, 1440, 900, new("080e0cc9"));
        var room = Card(veil, 154, 81, 1132, 738, Surface, Line, 10);
        Text(room, "装備プレビュー", 27, 15, 263, 51, 23, Mint, Bold);
        Text(room, "適用前の装備を表示中", 262, 17, 610, 45, 15, Muted);
        previewBack = Button(room, "装備に戻る", 939, 16, 165, 46, DismissPreview, 16, true);
        var frame = new SubViewport
        {
            Size = new(912, 660), OwnWorld3D = true, Msaa3D = Viewport.Msaa.Msaa4X,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Once
        };
        room.AddChild(frame);
        modelView = Add(room, new TextureRect
        {
            Texture = frame.GetTexture(), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            MouseFilter = MouseFilterEnum.Stop, MouseDefaultCursorShape = CursorShape.Drag
        }, 27, 81, 770, 557);
        var model = PreviewBody(shape, new(teamColor), gear, out var cargo);
        frame.AddChild(model);
        (float size, float y, float bottom) = shape switch
        {
            "infantry" => (1.97f, .91f, -.02f), "tank" or "carrier" => (7.6f, 1.28f, -.02f),
            "ship" => (32f, 3.8f, -2.25f), "boat" => (10f, 1.3f, -.97f), "sub" => (4.1f, 0, -1.41f),
            "jet" => (15.5f, .24f, -2.3f), "vtol" => (9.1f, .29f, -1.33f), _ => (5.4f, 1.06f, -.04f)
        };
        PreviewLighting(frame, size, bottom);
        var lens = new Camera3D { Fov = 31, Near = .015f, Far = 280, Current = true };
        frame.AddChild(lens);
        bool walker = shape == "infantry";
        var full = Vector3.Up * y;
        var detail = cargo == null ? null : PreviewBounds(cargo);
        Vector3 center = full;
        var magnification = Text(room, "", 694, 97, 84, 31, 16, White, Mono, Center);
        magnification.AddThemeStyleboxOverride("normal", Style(new Color("132222bc")));
        float rotation = 0, pitch = 0, zoom = 1, distance = 1;
        void Orient()
        {
            pitch = Mathf.Clamp(pitch, -.15f, 1.47f);
            zoom = Mathf.Clamp(zoom, .69f, 2.8f);
            var facing = new Vector3(Mathf.Sin(rotation) * Mathf.Cos(pitch), Mathf.Sin(pitch),
                Mathf.Cos(rotation) * Mathf.Cos(pitch));
            lens.LookAtFromPosition(center + facing * distance / zoom, center);
            magnification.Text = $"×{zoom:0.00}";
            frame.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
        }
        void Focus(bool bag)
        {
            zoom = 1;
            rotation = walker ? -.97f : -.48f;
            pitch = walker ? .19f : shape is "jet" or "ship" ? .6f : .37f;
            center = full;
            distance = size * (walker ? 2.15f : 1.65f);
            if (bag && detail.HasValue)
            {
                center = detail.Value.GetCenter();
                distance = Mathf.Max(.87f, detail.Value.Size.Length() * 1.71f);
                pitch = walker ? .17f : shape is "vtol" or "jet" or "sub" ? 1.1f : .69f;
                rotation = walker ? -.94f : shape == "boat" ? .42f : -.36f;
            }
            Paint(previewFit, !bag);
            Paint(previewFocus, bag);
            Orient();
        }
        modelView.GuiInput += ev =>
        {
            if (ev is InputEventMouseMotion m && m.ButtonMask.HasFlag(MouseButtonMask.Left))
            {
                rotation -= m.Relative.X * .012f;
                pitch += m.Relative.Y * .008f;
                Orient();
            }
            else if (ev is InputEventMouseButton { Pressed: true } b)
            {
                if (b.ButtonIndex == MouseButton.WheelUp) zoom *= 1.13f;
                if (b.ButtonIndex == MouseButton.WheelDown) zoom /= 1.13f;
                Orient();
            }
        };
        previewFit = Button(room, "全体", 27, 662, 121, 47, () => Focus(false));
        previewFocus = Button(room, "携行品に接近", 158, 662, 164, 47, () => Focus(true));
        previewFocus.Disabled = detail == null;
        Text(room, "左ドラッグ  回転      ホイール  拡大・縮小", 331, 662, 465, 47, 15, Muted, Normal, Right);
        Focus(false);
        var pack = gear.At("pack");
        Text(room, "携行品", 826, 81, 273, 39, 20, White, Bold);
        int line = 0;
        void Entry(string title, GearNode? node)
        {
            int top = 136 + line++ * 73;
            Text(room, title, 826, top, 277, 28, 14, Muted);
            Text(room, node != null ? CargoGear.Name(node.Part) : "なし", 826, top + 27, 201, 34, 18, White, Bold);
            if (node != null) Text(room, $"{FieldGear.Spec(node.Part).Price} 点", 1011, top + 27, 92, 34, 16, Mint, Bold, Right);
        }
        Entry("収納", pack);
        Entry("寝具・シート", pack?.At("roll"));
        Entry("補給品", pack?.At("supply"));
        Entry("カバー", pack?.At("cover"));
        Rect(room, 826, 440, 277, 1, Line);
        Text(room, "模擬戦の分身", 826, 455, 273, 36, 18, White, Bold);
        string status = ArenaGear.Profile(gear) is { } profile ?
            $"HP {profile.MaxHp}    EN {profile.MaxEnergy}\n強さ {profile.Power}    守り {profile.Guard}\n充電 {profile.Regen}    回復 {profile.Healing}" : "端末なし";
        Text(room, status, 826, 496, 276, 102, 16, Muted);
        Rect(room, 826, 622, 277, 1, Line);
        Text(room, "携行品合計", 826, 650, 165, 55, 17, White, Bold);
        Text(room, $"{(pack == null ? 0 : FieldGear.Cost(pack))} 点", 974, 650, 129, 55, 22, Gold, Bold, Right);
    }
}
