using Godot;
using Parallax.Adapters;
using Parallax.Adapters.Fields;
using Parallax.App;
using Parallax.App.Fields;
using static Parallax.Client.Ui;

namespace Parallax.Client;

internal partial class FieldDesk
{
    private Button commitFile = null!;
    private LineEdit fileName = null!, fileId = null!;

    private void EmptyDialog()
    {
        var p = Modal("空のマップを作成", "保存前の編集を置き換えます。最初は平地のみで、駒と課題はありません。", 704, 325);
        Text(p, "幅   /   12 – 128", 32, 115, 290, 29, 15, Muted, Bold);
        Text(p, "奥行き   /   12 – 128", 366, 115, 293, 29, 15, Muted, Bold);
        fileName = Plain(p, 32, 150, 303, 49, "24", 3);
        fileId = Plain(p, 366, 150, 303, 49, "18", 3);
        commitFile = Button(p, "空のマップを作成", 32, 235, 637, 55, () => Guard(() =>
        {
            if (!int.TryParse(fileName.Text, out int w) || !int.TryParse(fileId.Text, out int d) ||
                w is < 12 or > 128 || d is < 12 or > 128)
                throw new ValidationError("INPUT", "幅と奥行きは 12–128 で指定してください");
            var empty = FieldGenerator.Empty(w, d);
            EnterEditor(library.Installed.ResolveField(PackResolver.LoadProfile(
                Path.Combine(library.DataRoot, "profiles/integrated.json")), empty, unfinished: true), empty);
        }), 17, true);
    }

    private void SaveDialog()
    {
        var p = Modal("下書きの別名保存", "駒や課題が揃っていなくても保存できます。既存の下書きは上書きしません。", 720, 312);
        fileName = Plain(p, 31, 123, 655, 54, $"マップ-{DateTime.Now:yyyyMMdd-HHmmss}");
        commitFile = Button(p, "新しい下書きに保存", 31, 221, 655, 56, () => Guard(() =>
        {
            string name = fileName.Text.Trim();
            new DraftStore(library).SaveAs(name, source, Editing);
            currentName = name;
            savedRevision = work!.Revision;
            CloseDialog();
            RedrawEditor();
            Notify("下書きを保存しました    " + Short(name, 30));
        }), 17, true);
    }

    private void OpenDrafts()
    {
        var store = new DraftStore(library);
        var names = store.Names().ToArray();
        var p = Modal("下書きを開く", "開くと現在の編集を置き換えます。元のパックと版、データの一致を確認します。", 763, 600);
        var scroll = Add(p, new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled }, 28, 117, 706, 451);
        var list = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        scroll.AddChild(list);
        foreach (string file in names)
        {
            string title = Path.GetFileNameWithoutExtension(file);
            var b = Button(list, Short(title, 37), 0, 0, 674, 48, () => Guard(() => EnterEditor(store.Read(file), name: title)));
            b.CustomMinimumSize = new(0, 49);
        }
        if (names.Length == 0) Text(p, "保存された下書きがありません。", 31, 149, 650, 48, 17);
    }

    private void ExportDialog()
    {
        var p = Modal("MOD とプロファイルを書き出す", "元のパックを維持し、新規 ID のコピーを登録します。", 776, 600);
        Text(p, "パック ID   /   例   local.coast", 32, 120, 685, 33, 16, Muted, Bold);
        fileId = Plain(p, 32, 160, 709, 48, "local.island" + Guid.NewGuid().ToString("N")[..7], 64);
        Text(p, "パックの表示名", 32, 230, 680, 31, 16, Muted, Bold);
        fileName = Plain(p, 32, 269, 709, 48, currentName.Length == 0 ? "海岸の調査" : currentName, 80);
        Text(p, "マップ、得点、陣営色と日本語の駒名を出力します。\n編集元のデータは必要な版を固定して参照します。", 32, 345, 710, 74, 16);
        Text(p, "依存先    " + Short(string.Join("   ", source.Lock.Packs.Select(t => $"{t.Id} {t.Version}")), 59),
            32, 425, 708, 41, 15, Mint);
        commitFile = Button(p, "書き出して開く", 32, 508, 710, 55, () => Guard(() =>
        {
            string pack = fileId.Text.Trim();
            var next = FieldExporter.Publish(library, source, Editing, pack, fileName.Text.Trim());
            EnterEditor(next, name: pack);
            Notify($"書き出した構成を開きました    {Short(pack, 31)}");
        }), 17, true);
    }
}
