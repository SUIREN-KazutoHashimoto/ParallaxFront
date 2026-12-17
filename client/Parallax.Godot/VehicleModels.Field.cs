using System.Runtime.CompilerServices;
using Godot;

namespace Parallax.Client;

internal static partial class VehicleModels
{
    internal const float HalfWheelbase = 1.41f, HalfTrack = .853f;

    // The field may contain hundreds of copies. Cache immutable geometry and finishes per terrain.
    // Instance transforms, wheel loads and wake uniforms belong to the individual actor.
    private sealed record Kit(Mesh Body, Mesh Windows, Mesh Moving, Mesh Far, ShaderMaterial Paint, ShaderMaterial Glass,
        ShaderMaterial Mechanics, PlaneMesh? Patch);
    private static readonly ConditionalWeakTable<Texture2D, Dictionary<(string Layer, Color Color), Kit>> Kits = new();

    private static ShaderMaterial Coating(Archipelago terrain, string layer, bool glass = false, bool wheels = false)
    {
        var material = new ShaderMaterial { Shader = GD.Load<Shader>("res://Brushwork.gdshader") };
        material.SetShaderParameter("grain", terrain.Grain);
        if (layer is "surface" or "underwater") material.SetShaderParameter("waterline", terrain.Sea);
        material.SetShaderParameter("field_detail", true);
        material.SetShaderParameter("glass", glass);
        material.SetShaderParameter("wheels", wheels);
        material.SetShaderParameter("road", layer == "ground");
        material.SetShaderParameter("launch", layer == "surface");
        material.SetShaderParameter("night", terrain.Night);
        return material;
    }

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
        var paint = Coating(terrain, layer);
        var moving = layer switch { "ground" => Wheel(), "air" => Rotor(), _ => Propeller() };
        PlaneMesh? patch = layer switch
        {
            "ground" => new() { Size = new(6, 3.6f), SubdivideWidth = 11, SubdivideDepth = 7 },
            "surface" => new() { Size = new(26, 14), SubdivideWidth = 50, SubdivideDepth = 27 },
            _ => null
        };
        return new(body.Mesh(), windows.Mesh(), moving.Mesh(), DistantHull(layer, team), paint, Coating(terrain, layer, glass: true),
            layer == "ground" ? Coating(terrain, layer, wheels: true) : paint, patch);
    }

    // A few dozen triangles per distant vehicle, still representing the same family, team and heading.
    // Keep the full geometry close to the lens. Nothing here changes a unit or its projected scope.
    private static Mesh DistantHull(string layer, Color team)
    {
        var p = new Parts();
        switch (layer)
        {
            case "ground":
                p.Box(Graphite, new(0,.51f,0), new(4.34f,.52f,1.88f));
                p.Box(Sage, new(0,.98f,0), new(4.31f,.48f,1.84f));
                p.Box(Glass, new(0,1.58f,0), new(1.68f,.74f,1.74f));
                p.Box(team, new(0,1.96f,0), new(1.74f,.08f,1.78f));
                break;
            case "air":
                p.Box(Ivory, Vector3.Zero, new(4.85f,.64f,.96f));
                p.Box(team, new(0,.31f,0), new(1.14f,.19f,8.34f));
                p.Box(Ivory, new(-2.2f,.34f,0), new(.6f,.24f,3.18f));
                break;
            case "surface":
                p.Box(Ivory, new(0,.28f,0), new(8.65f,1.05f,3.17f));
                p.Box(MarineBlue, new(0,1.54f,0), new(5.05f,1.51f,2.8f));
                p.Box(team, new(0,2.34f,0), new(5.2f,.2f,2.96f));
                break;
            default:
                p.Box(Sunflower, Vector3.Zero, new(3.19f,1.28f,1.77f));
                p.Box(team, new(.19f,.66f,0), new(.51f,.14f,1.68f));
                break;
        }
        return p.Mesh();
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
        float transition = layer switch { "surface" => 438, "air" => 418, "ground" => 325, _ => 220 };
        var box = kit.Body.GetAabb().Grow(.84f);
        if (layer == "air") box = box.Grow(1.45f);
        foreach (GeometryInstance3D part in body.GetChildren())
        {
            part.CustomAabb = box;
            part.VisibilityRangeEnd = transition;
        }
        body.AddChild(new MeshInstance3D
        {
            Name = "DistantHull", Mesh = kit.Far, MaterialOverride = kit.Paint,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            VisibilityRangeBegin = transition, CustomAabb = box
        });
        effect = null;
        if (kit.Patch == null) return root;
        bool water = layer == "surface";
        effect = new ShaderMaterial
        {
            Shader = GD.Load<Shader>(water ? "res://VehicleWake.gdshader" : "res://VehicleContact.gdshader"),
            RenderPriority = 2
        };
        if (water)
        {
            effect.SetShaderParameter("grain", terrain.Grain);
            effect.SetShaderParameter("night", terrain.Night);
            effect.SetShaderParameter("stripe", team);
        }
        root.AddChild(new MeshInstance3D
        {
            Name = water ? "Waterline" : "Contact", Mesh = kit.Patch, MaterialOverride = effect,
            Position = water ? new Vector3(-4.5f, .018f, 0) : Vector3.Zero,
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
