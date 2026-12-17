using Godot;
using Parallax.Core.Fields;
using static Parallax.Client.Ui;

namespace Parallax.Client;

internal partial class FieldDesk
{
    private Button gearCargoTab = null!, gearCargoRemove = null!, gearCargoPreview = null!;
    private OptionButton gearCargoPreset = null!;
    private Label gearCargoHint = null!, gearCargoStats = null!;

    private void CargoControls(Control pane, GearNode[] packs, Action<int> equip, Action remove, Action preview)
    {
        (gearCargoPreset, gearCargoRemove, gearCargoHint, gearCargoStats) =
            GearSetControls(pane, "携行品", packs, CargoGear.PresetName, equip, remove, 360);
        Rect(pane, 35, 213, 2, 125, Line);
        gearCargoPreview = Button(pane, "外観を見る", 30, 412, 143, 43, preview, 16);
        Text(pane, "適用前の姿を確認できます。", 189, 412, 262, 43, 14, Muted);
    }

    private void RefreshCargoGear(GearNode root, GearNode[] packs)
    {
        RefreshGearSet("携行品", root.At("pack"), packs, gearCargoTab, gearCargoPreset, gearCargoRemove);
        if (CargoGear.Profile(root) is not { } cargo)
        {
            gearCargoHint.Text = "推奨一式を選ぶか、収納から順に取り付けます。";
            gearCargoStats.Text = "携行品なし\n性能の補正は模擬戦の分身にだけ反映されます。";
            return;
        }
        gearCargoHint.Text = "携行品にカーソルを合わせると、効果を確認できます。";
        string status = root.At("arena") == null ? "端末を付けると有効" : "携行品による補正";
        gearCargoStats.Text = $"模擬戦の分身   /   {status}\n" +
            $"HP {cargo.Hp:+0;-0;0}    EN {cargo.Energy:+0;-0;0}    守り {cargo.Guard:+0;-0;0}    回復 {cargo.Healing:+0;-0;0}";
    }
}
