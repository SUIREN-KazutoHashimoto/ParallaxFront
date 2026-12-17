using Godot;
using Parallax.Adapters;
using Parallax.App;
using static Parallax.Client.Ui;

namespace Parallax.Client;

public partial class Main
{
    private void CloseOverlay()
    {
        if (overlay == null) return;
        root.RemoveChild(overlay);
        overlay.QueueFree();
        overlay = null;
        board.BlockInput = showingResults;
    }

    private (Panel, VBoxContainer) Dialog(string title, string context)
    {
        CloseOverlay();
        if (match?.Status == Progress.Running) PauseOrPlay();
        board.BlockInput = true;
        board.EndLook();
        overlay = Rect(root, 0, 0, 1440, 900, new("040910c4"));
        overlay.MouseFilter = Control.MouseFilterEnum.Stop;
        var panel = Card(overlay, 280, 100, 880, 700, Surface, Line, 16);
        Text(panel, title, 36, 24, 590, 53, 28, White, Bold);
        Text(panel, context, 36, 79, 795, 35, 15, Muted);
        Button(panel, "閉じる", 712, 32, 132, 41, CloseOverlay, 16);
        var scroll = Add(panel, new ScrollContainer
        {
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled
        }, 32, 130, 816, 453);
        var list = new VBoxContainer { CustomMinimumSize = new(782, 0) };
        scroll.AddChild(list);
        list.AddThemeConstantOverride("separation", 7);
        Rect(panel, 32, 600, 816, 1, Line);
        return (panel, list);
    }

    private static Control Row(VBoxContainer list, int height)
    {
        var row = new Control { CustomMinimumSize = new(782, height) };
        list.AddChild(row);
        return row;
    }

    private static void Browse(string path)
    {
        Directory.CreateDirectory(path);
        if (OS.ShellOpen(path) != Error.Ok) throw new IOException("Cannot open folder.");
    }

    private void ShowMods()
    {
        var (panel, list) = Dialog("MOD 管理", editing ? "プロファイルを検証してから切り替えます。失敗した場合は現在の配置を維持します。" :
            "進行中の試合には影響しません。選択内容を次の試合に予約します。");
        foreach (var profile in library.ProfilesAvailable())
        {
            var row = Row(list, 84);
            Card(row, 0, 0, 782, 84, Tile);
            Text(row, profile.Title, 18, 8, 566, 33, 18, White, Bold);
            string summary;
            bool valid = false;
            try
            {
                var data = profile.Resolve();
                summary = string.Join("   /   ", data.Lock.Packs.Select(p => p.Id + "  " + p.Version));
                valid = true;
            }
            catch (ValidationError e)
            {
                summary = $"{e.Code}   {Short(e.PackId ?? "", 18)}  {Short(e.JsonPath ?? "", 24)}   " + Repair(e.Code);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            { summary = "読込不可   ファイルの配置と権限を確認してください"; }
            var details = Text(row, Short(summary, 65), 18, 44, 570, 29, 14, valid ? Muted : Red);
            details.MouseFilter = Control.MouseFilterEnum.Pass;
            details.TooltipText = summary;
            var action = Button(row, editing ? "適用" : "次回に予約", 604, 16, 160, 52,
                () => Guard(() => { ApplyChoice(profile); CloseOverlay(); }), 15, true);
            action.Disabled = !valid;
        }
        Text(Row(list, 42), "インストール済みのパック", 6, 4, 760, 34, 16, Mint, Bold);
        var inventory = library.Installed.Inspect().Concat(library.LateBell.Source.Inspect().Where(p => p.Folder != "pf.base"));
        foreach (var pack in inventory)
        {
            string label = pack.Error == null ? $"{pack.Name}   /   {pack.Folder}   {pack.Version}" :
                $"{Short(pack.Folder, 26)}   /   {pack.Error}    {Repair(pack.Error)}";
            Text(Row(list, 34), label, 12, 0, 754, 34, 15, pack.Error == null ? Muted : Red);
        }
        Button(panel, "MOD フォルダを表示", 32, 625, 250, 48, () => Guard(() => Browse(library.Mods)));
        Button(panel, "プロファイルを表示", 300, 625, 250, 48, () => Guard(() => Browse(library.Profiles)));
        Button(panel, "再検証", 614, 625, 230, 48, () => Guard(ShowMods));
    }

    private static string Repair(string code) => code switch
    {
        "MISSING" => "必要なパックを追加",
        "VERSION" or "API" => "対応する版を指定",
        "CYCLE" => "循環する依存を解除",
        "PATH" => "パスとリンクを確認",
        "DUP_PATH" or "DUP_ID" => "重複を解消",
        "RESERVED" => "別の ID を使用",
        "SIZE" => "容量と件数を削減",
        _ => "定義と参照先を確認"
    };

    private void ShowRecords()
    {
        var (panel, list) = Dialog("記録を開く", "保存時のデータを検証して再生します。元の MOD がなくても再生できます。");
        int count = 0;
        foreach (var path in library.Records())
        {
            var row = Row(list, 74);
            Card(row, 0, 0, 782, 74, Tile);
            Text(row, Directory.GetLastWriteTime(path).ToString("yyyy / MM / dd    HH:mm:ss"), 16, 6, 508, 31, 17, White, Bold);
            Text(row, Short(Path.GetFileName(path), 55), 16, 37, 540, 28, 14, Muted, Mono);
            Button(row, "記録を再生", 597, 13, 167, 48, () => Guard(() =>
            {
                OpenRecord(path);
                CloseOverlay();
            }), 15, true);
            count++;
        }
        if (count == 0)
            Text(Row(list, 84), "最初の試合が終了すると、ここに記録が表示されます。", 6, 0, 740, 84, 17, White);
        Button(panel, "記録フォルダを表示", 32, 625, 260, 48, () => Guard(() => Browse(library.Matches)));
        Button(panel, "更新", 620, 625, 224, 48, () => Guard(ShowRecords));
    }
}
