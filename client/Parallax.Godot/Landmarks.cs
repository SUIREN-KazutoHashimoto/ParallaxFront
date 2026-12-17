using Godot;

namespace Parallax.Client;

/// <summary>Two roadside survey posts identify the scoring location without obstructing travel.</summary>
internal static class Landmarks
{
    public static Node3D Posts(Color color, bool finish)
    {
        var pair = new Node3D();
        foreach (int side in new[] { -1, 1 })
        {
            var p = Vector3.Back * side * 3.5f;
            var bar = new Color("52554d");
            Box(pair, p + Vector3.Up * .23f, new(.5f, .56f, .46f), bar);
            Box(pair, p + Vector3.Up * 1.35f, new(.13f, 2.55f, .13f), new("cecdc7"));
            Box(pair, p + Vector3.Up * 2.65f, new(.15f, .31f, .15f), color);
            if (finish)
            {
                Box(pair, p + new Vector3(0, 2.08f, side * .62f), new(.07f, .86f, 1.18f), color);
                Box(pair, p + new Vector3(0, 2.08f, side * .62f), new(.09f, .18f, 1.18f), bar);
            }
            for (int i = 0; i < 3; i++)
                Box(pair, p + Vector3.Up * (.76f + i * .4f), new(.14f, .22f, .14f), color);
        }
        return pair;
    }

    private static void Box(Node3D parent, Vector3 position, Vector3 size, Color color)
    {
        parent.AddChild(new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = size }, Position = position,
            MaterialOverride = new StandardMaterial3D { AlbedoColor = color, Roughness = .77f }
        });
    }
}
