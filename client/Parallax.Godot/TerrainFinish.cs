using Godot;

namespace Parallax.Client;

/// <summary>The light preset changes shading and sampling, keeping the same triangles for picks and camera clearance.</summary>
internal sealed class TerrainFinish
{
    private readonly List<MeshInstance3D> patches = [];
    private readonly ShaderMaterial full, simple;
    private bool lowCost;

    public TerrainFinish(ShaderMaterial full, Texture2D grain, float level, bool road = false, bool sea = false, bool rain = false)
    {
        this.full = full;
        if (!sea) full.SetShaderParameter("loam", SoilDetail.Get());
        simple = new() { Shader = GD.Load<Shader>(sea ? "res://SimpleSea.gdshader" : "res://SimpleGround.gdshader") };
        simple.SetShaderParameter("grain", grain);
        simple.SetShaderParameter("level", level);
        simple.SetShaderParameter("rain", rain ? 1f : 0f);
        if (!sea) simple.SetShaderParameter("road", road);
    }

    public void SetShade(ImageTexture shade)
    {
        full.SetShaderParameter("groves", shade);
        simple.SetShaderParameter("groves", shade);
    }

    public void SetSettlement(Texture2D lanes, Texture2D yards, float spacing)
    {
        foreach (var finish in new[] { full, simple })
        {
            finish.SetShaderParameter("lanes", lanes);
            finish.SetShaderParameter("yards", yards);
            finish.SetShaderParameter("lane_spacing", spacing);
        }
    }

    public void Mount(Node3D parent, MeshInstance3D patch)
    {
        patch.MaterialOverride = full;
        patches.Add(patch);
        parent.AddChild(patch);
    }

    public void Update(bool light, double? time = null)
    {
        if (light != lowCost)
        {
            foreach (var patch in patches) patch.MaterialOverride = light ? simple : full;
            lowCost = light;
        }
        if (time != null) (light ? simple : full).SetShaderParameter("display_time", (float)time.Value);
    }
}
