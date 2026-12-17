using Godot;
using Parallax.Core.Fields;
using static Parallax.Client.Ui;

namespace Parallax.Client;

internal partial class FieldDesk
{
    private Button gearArenaTab = null!, gearArenaRemove = null!;
    private OptionButton gearArenaPreset = null!;
    private Label gearArenaHint = null!, gearArenaStats = null!;

    private void ArenaControls(Control pane, GearNode[] kits, Action<int> equip, Action remove)
    {
        (gearArenaPreset, gearArenaRemove, gearArenaHint, gearArenaStats) =
            GearSetControls(pane, "模擬戦", kits, ArenaGear.PresetName, equip, remove, 425);
        Rect(pane, 35, 210, 2, 197, Line);
    }

    private void RefreshArenaGear(GearNode root, GearNode[] kits)
    {
        RefreshGearSet("模擬戦", root.At("arena"), kits, gearArenaTab, gearArenaPreset, gearArenaRemove);
        if (ArenaGear.Profile(root) is not { } profile)
        {
            gearArenaHint.Text = "推奨一式を選ぶか、端末から順に取り付けます。";
            gearArenaStats.Text = "模擬戦に参加しません。\n装備すると、ここに初期性能が表示されます。";
            return;
        }
        gearArenaHint.Text = "部品にカーソルを合わせると、効果を確認できます。";
        gearArenaStats.Text =
            $"初期  HP {profile.MaxHp}  EN {profile.MaxEnergy}  強さ {profile.Power}  守り {profile.Guard}  充電 {profile.Regen}  回復 {profile.Healing}\n" +
            $"札順   {profile.Cycle}      方針   {profile.Tactic}";
    }
}
