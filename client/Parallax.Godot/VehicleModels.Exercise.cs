using Godot;
using System.Runtime.CompilerServices;

namespace Parallax.Client;

internal static partial class VehicleModels
{
    private sealed class Finishes
    {
        public readonly Dictionary<string, (ShaderMaterial Paint, ShaderMaterial Glass)> Surface = [];
        public readonly Dictionary<(Color, string), Mesh> Patches = [];
        public readonly PlaneMesh Wake = new() { Size = new(26, 14), SubdivideWidth = 64, SubdivideDepth = 32 };
    }
    private static readonly ConditionalWeakTable<Texture2D, Finishes> ExerciseFinishes = new();

    // Only the public model id, projected marking, team colour and rendered terrain enter here.
    internal static Node3D Create(string shape, string layer, string badge, Color team, Archipelago terrain,
        out ShaderMaterial? effect)
    {
        if (badge == "" && shape is ("truck" or "sub" or "boat" or "vtol"))
            return Field(layer, team, terrain, out effect);
        var finish = ExerciseFinishes.GetOrCreateValue(terrain.Grain);
        if (!finish.Surface.TryGetValue(layer, out var materials))
        {
            finish.Surface[layer] = materials = (Coating(terrain, layer), Coating(terrain, layer, glass: true));
            materials.Paint.SetShaderParameter("exercise", true);
            materials.Glass.SetShaderParameter("exercise", true);
        }
        var (paint, glass) = materials;
        effect = null;
        var model = shape switch
        {
            "infantry" => Infantry(team, terrain, paint, glass),
            "tank" or "carrier" => Armor(shape == "tank", team, terrain, paint, glass),
            "jet" => Jet(team, terrain, paint, glass),
            "ship" => Ship(team, terrain, paint, glass),
            _ => Field(layer, team, terrain, out effect)
        };
        if (shape is "tank" or "carrier")
        {
            effect = new ShaderMaterial { Shader = GD.Load<Shader>("res://WheelDust.gdshader") };
            effect.SetShaderParameter("grain", terrain.Grain);
            effect.SetShaderParameter("track", shape == "tank" ? TankHalfTrack : CarrierHalfTrack);
            effect.SetShaderParameter("wet", terrain.Raining);
            var mist = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                Mesh = new QuadMesh { Size = Vector2.One }, InstanceCount = 20
            };
            for (int i = 0; i < mist.InstanceCount; i++) mist.SetInstanceTransform(i, Transform3D.Identity);
            model.AddChild(new MultiMeshInstance3D
            {
                Name = "WheelDust", Multimesh = mist, MaterialOverride = effect, VisibilityRangeEnd = 105,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                CustomAabb = new Aabb(new(-14, -2, -7), new(16, 7, 14))
            });
        }
        if (shape == "ship")
        {
            effect = new ShaderMaterial { Shader = GD.Load<Shader>("res://VehicleWake.gdshader"), RenderPriority = 2 };
            effect.SetShaderParameter("grain", terrain.Grain);
            effect.SetShaderParameter("stripe", team);
            effect.SetShaderParameter("night", terrain.Night);
            model.AddChild(new MeshInstance3D
            {
                Name = "Waterline", Mesh = finish.Wake, MaterialOverride = effect, Scale = new(3.10f, 1, 2.33f),
                Position = new(-13.95f, .018f, 0), VisibilityRangeEnd = 385,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, ExtraCullMargin = .5f
            });
        }
        if (badge == "") return model;

        var parent = shape switch
        {
            "infantry" => model.GetNode<Node3D>("Body"),
            "boat" or "ship" or "sub" => model.GetNode<Node3D>("FloatingBody"),
            _ => model
        };
        if (!finish.Patches.TryGetValue((team, badge), out var patch))
            finish.Patches[(team, badge)] = patch = Marking(team, badge);
        var (offset, scale, facing) = shape switch
        {
            "infantry" => (new Vector3(-.32f, .348f, 0), .162f, -Vector3.Right),
            "tank" => (new Vector3(-1.31f, 2.505f, 0), .79f, Vector3.Up),
            "carrier" => (new Vector3(.09f, 2.328f, 0), .81f, Vector3.Up),
            "jet" => (new Vector3(-1.1f, .688f, 0), .88f, Vector3.Up),
            "ship" => (new Vector3(-12.701f, 1.33f, 0), 1.73f, -Vector3.Right),
            "boat" => (new Vector3(-.74f, 2.463f, 0), .68f, Vector3.Up),
            "sub" => (new Vector3(-.79f, .635f, 0), .44f, Vector3.Up),
            "vtol" => (new Vector3(.07f, .421f, 0), .61f, Vector3.Up),
            _ => (new Vector3(.02f, 2.03f, 0), .72f, Vector3.Up)
        };
        parent.AddChild(new MeshInstance3D
        {
            Name = "TeamMark", Mesh = patch, MaterialOverride = paint,
            Transform = new(new Basis(Vector3.Back, facing == Vector3.Up ? -Mathf.Pi / 2 : 0).Scaled(Vector3.One * scale), offset),
            VisibilityRangeEnd = 115 * scale, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        });
        return model;
    }

    // A removable strip or embroidered crest, with an optional child motif.
    private static Mesh Marking(Color team, string badge)
    {
        Parts p = new();
        Color edge = new("20252a"), ivory = new("fff3ca");
        float h = badge == "stripe" ? .18f : .57f;
        p.Box(edge, new(.037f, 0, 0), new(.119f, h + .05f, 1.05f));
        p.Box(team, new(-.026f, 0, 0), new(.018f, h, 1));
        if (badge == "sun")
            p.Rod(ivory, new(-.034f, 0, 0), new(-.05f, 0, 0), .17f, 24);
        else if (badge == "wave")
            for (int i = 0; i < 12; i++)
            {
                Vector3 At(int k) => new(-.044f, .097f * Mathf.Sin(k * Mathf.Pi / 6), k * .057f - .342f);
                p.Rod(ivory, At(i), At(i + 1), .044f, 8);
            }
        else p.Box(ivory, new(-.044f, 0, -.24f), new(.021f, h, .13f));
        return p.Mesh();
    }
}
