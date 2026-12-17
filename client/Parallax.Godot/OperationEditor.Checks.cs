#if DEBUG
using Godot;
using Parallax.Core.Operations;

namespace Parallax.Client;

internal partial class OperationEditor
{
    // Run from a fresh editor initialized with the built-in standard roster.
    // No keyboard or pointer injection, native dialogs or writes to the user's profile.
    internal async Task<int> EditorChecks()
    {
        int passed = 0;
        var initial = draft;
        async Task WaitFrame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        Button Named(string name) => FindChildren("*", "Button", true, false).OfType<Button>()
            .First(b => b.Text == name);
        Button Labeled(string text) => (Button)FindChildren("*", "Label", true, false).OfType<Label>()
            .First(l => l.Text == text && l.GetParent() is Button).GetParent();
        async Task Press(Button key)
        {
            if (key.Disabled) throw new InvalidOperationException("Editor control inactive: " + key.Text);
            key.EmitSignal(BaseButton.SignalName.Pressed);
            await WaitFrame();
        }
        Task Click(string name) => Press(Named(name));
        void Check(bool condition, string feature)
        {
            if (!condition) throw new InvalidOperationException("Operation editor check failed: " + feature);
            passed++;
        }
        void Search(string value)
        {
            search.Text = value;
            search.EmitSignal(LineEdit.SignalName.TextChanged, value);
        }

        await WaitFrame();
        Check(index == 0 && draft.Roster.Length == 1872, "initial roster");
        if (V3)
        {
            Search("偵察機");
            Check(rows.Sum(row => row.Actor < 0 ? row.Count : 0) > 0, "find scout aircraft by role");
            Search("");
        }
        await Click("次へ");
        Check(page == 1, "next page");
        await Click("前へ");
        Check(page == 0, "previous page");
        await Press(teams[1]);
        Check(Current.Team == 1, "team B");
        await Press(teams[0]);
        Check(Current.Team == 0, "team A");
        int Radios() => draft.Roster.Count(x => x.Team == 0 && x.Kind == Kind.Infantry && x.Gear[0].Part == "radio-1");
        int baseline = Radios();
        await Press(Labeled("軽量型"));
        Check(Current.Gear[0].Part == "radio-1", "mount exchange");
        await Click("同型  800 体");
        await Click("選択中の装備一式を一括反映");
        Check(Radios() == 800, "batch exchange");
        await Click("戻す");
        Check(Radios() == baseline + 1, "undo batch");
        await Click("やり直す");
        Check(Radios() == 800, "redo batch");
        var originalChild = Current.Gear[0].Children[0];
        await Click("子部品を追加");
        await Press(Labeled("軽量型"));
        Check(Current.Gear[0].Children.Length == 2, "duplicate child");
        await Click("取り外す");
        Check(Current.Gear[0].Children.SequenceEqual([originalChild]), "independent child removal");
        int slots = Current.Gear.Length;
        await Click("本体に追加");
        await Press(Labeled("標準型"));
        Check(Current.Gear.Length == slots + 1, "attach to root");
        await Click("標準に戻す");
        Check(Current.Gear.Length == slots, "restore default");
        var origin = Current;
        await Click("移動");
        Check(Current.X == origin.X + 5 && Current.Z == origin.Z + 5, "move");
        await Click("複製");
        Check(draft.Roster.Length == 1873 && Current.Id != origin.Id, "copy");
        await Click("編成から削除");
        Check(draft.Roster.Length == 1872, "delete");
        await Click("追加");
        Check(draft.Roster.Length == 1873, "add");
        Search("B0936");
        Check(rows.Count == 0, "search team isolation");
        await Press(teams[1]);
        Search("B0936");
        Check(rows.Count == 2, "search single result");
        await Press(rosterPanel.GetChild<Button>(1));
        Check(Current.Id == "B0936", "last ID");
        budget.Text = "900";
        await Click("条件変更");
        Check(draft.Budget == initial.Budget, "reject insufficient funds");
        budget.Text = "300000";
        await Click("条件変更");
        Check(draft.Budget == 300000, "scenario budget");
        Check(initial.Roster[0].Gear[0].Part == "radio-2", "input immutable");

        draft = initial;
        undo.Clear();
        redo.Clear();
        expanded.Clear();
        search.Text = "";
        SyncSettings();
        ShowRow(0);
        Message("左で部隊を選択。装備の比較・交換は右側で行います。");
        return passed;
    }
}
#endif
