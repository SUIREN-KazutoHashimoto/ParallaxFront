using Godot;
using Parallax.Adapters;
using static Parallax.Client.Ui;

namespace Parallax.Client;

public partial class Main
{
    private OperationDesk? operationDesk;
    private void OpenOperation()
    {
        if (!editing || fieldDesk != null || operationDesk != null) return;
        board.EndLook();
        board.BlockInput = true;
        root.Visible = false;
        operationDesk = Add(GetNode<CanvasLayer>("Hud"), new OperationDesk(), 0, 0, 1440, 900);
        operationDesk.Initialize(CloseOperation);
        GD.Print($"Parallax Front {Product.Build} / {OS.GetName()} / {operationDesk.Game.Scenario.Ruleset} / {operationDesk.Game.Units.Length}");
#if DEBUG
        if (OS.GetCmdlineUserArgs() is ["--operation", var path, var kind])
            CaptureOperation(operationDesk, Path.GetFullPath(path), kind);
#endif
    }

    private void CloseOperation()
    {
        operationDesk?.QueueFree();
        operationDesk = null;
        root.Visible = true;
        Refresh();
    }
}
