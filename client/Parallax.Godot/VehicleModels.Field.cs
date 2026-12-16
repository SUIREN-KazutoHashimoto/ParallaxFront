using System.Runtime.CompilerServices;
using Godot;

namespace Parallax.Client;

internal static partial class VehicleModels
{
    internal const float HalfWheelbase = 1.41f, HalfTrack = .853f;

    // The field may contain hundreds of copies. Cache immutable geometry and finishes per terrain.
    // Instance transforms, wheel loads and wake uniforms belong to the individual actor.
    private sealed record Kit(Mesh Body, Mesh Windows, Mesh Moving, ShaderMaterial Paint, ShaderMaterial Glass,
        ShaderMaterial Mechanics, PlaneMesh? Patch);
    private static readonly ConditionalWeakTable<Texture2D, Dictionary<(string Layer, Color Color), Kit>> Kits = new();

    private static Kit BuildKit(string layer, Color team, Archipelago terrain)
    {
        Parts body = new(), windows = new();
        switch (layer)
        {
            case "ground": Truck(body, windows, team); break;
            case "air": Aircraft(body, windows, team); break;
            case "surface": SurveyLaunch(body, windows, team); break;
            default: ObservationPod(body, windows, team); break;
        }
        ShaderMaterial Coating(bool glass = false, bool wheels = false)
        {
            var material = new ShaderMaterial { Shader = GD.Load<Shader>("res://Brushwork.gdshader") };
            material.SetShaderParameter("grain", terrain.Grain);
            if (layer is "surface" or "underwater") material.SetShaderParameter("waterline", terrain.Sea);
            material.SetShaderParameter("field_detail", true);
            material.SetShaderParameter("glass", glass);
            material.SetShaderParameter("wheels", wheels);
            material.SetShaderParameter("road", layer == "ground");
            material.SetShaderParameter("night", terrain.Night);
            return material;
        }
        var paint = Coating();
        var moving = layer switch { "ground" => Wheel(), "air" => Rotor(), _ => Propeller() };
        PlaneMesh? patch = layer switch
        {
            "ground" => new() { Size = new(6, 3.6f), SubdivideWidth = 11, SubdivideDepth = 7 },
            "surface" => new() { Size = new(22, 12) },
            _ => null
        };
        return new(body.Mesh(), windows.Mesh(), moving.Mesh(), paint, Coating(glass: true),
            layer == "ground" ? Coating(wheels: true) : paint, patch);
    }

    internal static Node3D Field(string layer, Color team, Archipelago terrain, out ShaderMaterial? effect)
    {
        var cache = Kits.GetOrCreateValue(terrain.Grain);
        if (!cache.TryGetValue((layer, team), out var kit))
            cache[(layer, team)] = kit = BuildKit(layer, team, terrain);
        var root = new Node3D { Name = "FieldVehicle" };
        Node3D body = root;
        if (layer is "surface" or "underwater")
        {
            body = new Node3D { Name = "FloatingBody" };
            root.AddChild(body);
        }
        var moving = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = kit.Moving,
            InstanceCount = layer switch { "ground" => 5, "air" => 4, _ => 2 }
        };
        if (layer == "ground")
            moving.SetInstanceTransform(4, new(new Basis(Vector3.Up, -Mathf.Pi / 2), new(-2.364f, 1.286f, -.183f)));
        body.AddChild(new MultiMeshInstance3D { Name = "RunningGear", Multimesh = moving, MaterialOverride = kit.Mechanics });
        body.AddChild(new MeshInstance3D { Name = "Body", Mesh = kit.Body, MaterialOverride = kit.Paint });
        body.AddChild(new MeshInstance3D { Name = "Glass", Mesh = kit.Windows, MaterialOverride = kit.Glass });
        effect = null;
        if (kit.Patch == null) return root;
        bool water = layer == "surface";
        effect = new ShaderMaterial
        {
            Shader = GD.Load<Shader>(water ? "res://VehicleWake.gdshader" : "res://VehicleContact.gdshader"),
            RenderPriority = 2
        };
        if (water) effect.SetShaderParameter("grain", terrain.Grain);
        root.AddChild(new MeshInstance3D
        {
            Name = water ? "Waterline" : "Contact", Mesh = kit.Patch, MaterialOverride = effect,
            Position = water ? new Vector3(-6.3f, .018f, 0) : Vector3.Zero,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            VisibilityRangeEnd = water ? 168 : 76, ExtraCullMargin = .5f
        });
        return root;
    }

    internal static void Suspension(Node3D model, Vector4 stroke, float spin, float steering)
    {
        var wheels = model.GetChild<MultiMeshInstance3D>(0).Multimesh;
        var roll = new Basis(Vector3.Back, -spin);
        var turn = new Basis(Vector3.Up, steering);
        int i = 0;
        foreach (int side in Sides)
        foreach (int axle in Sides)
        {
            var hub = new Vector3(HalfWheelbase * axle, Radius + stroke[i], HalfTrack * side);
            var basis = axle > 0 ? turn * roll : roll;
            if (side < 0) basis *= new Basis(Vector3.Up, Mathf.Pi);
            wheels.SetInstanceTransform(i++, new(basis, hub));
        }
    }
}
