using Godot;
using Parallax.Adapters;
using Parallax.Adapters.Fields;
using Parallax.App;
using static Parallax.Client.Ui;

namespace Parallax.Client;

internal partial class FieldDesk
{
    private Panel Modal(string name, string context, int w, int h, bool exclusive = false)
    {
        if (dialog != null) CloseDialog();
        GetViewport().GuiReleaseFocus();
        toast.Visible = false;
        board.EndLook();
        board.BlockInput = true;
        dialog = Add(this, new Control { MouseFilter = MouseFilterEnum.Stop }, 0, 0, 1440, 900);
        Rect(dialog, 0, 0, 1440, 900, exclusive ? Ink : new("080d0baf"));
        var p = Card(dialog, (1440 - w) / 2, (900 - h) / 2, w, h, Surface, Line, 10);
        Text(p, name, 30, 17, w - 123, 44, 24, Mint, Bold);
        Text(p, context, 30, 63, w - 59, 35, 16, Muted);
        if (!exclusive) Button(p, "閉じる", w - 107, 18, 87, 40, CloseDialog, 14);
        return p;
    }

    private bool updatingCredentials;

    private void CloseDialog()
    {
        if (updatingCredentials) return;
        DismissPreview();
        StopPlanning();
        board.BlockInput = false;
        if (dialog == null) return;
        dialog.Visible = false;
        dialog.QueueFree();
        dialog = null;
    }

    private static IEnumerable<string> Recordings(string folder) => Directory.EnumerateDirectories(folder)
        .Where(dir => !Path.GetFileName(dir).Contains(".partial-", StringComparison.Ordinal)
            && File.Exists(Path.Combine(dir, "match.json"))).OrderByDescending(Directory.GetLastWriteTimeUtc)
        .ThenBy(d => d, StringComparer.Ordinal);

    private static string RecordingTitle(string path)
    {
        string kind = File.Exists(Path.Combine(path, "branch.json")) ? "分岐" : "試合";
        return $"{kind}    {Directory.GetLastWriteTime(path):yyyy-MM-dd  HH:mm}     {Short(Path.GetFileName(path), 30)}";
    }

    private void Catalog(bool recordings)
    {
        var folder = recordings ? library.Matches : library.Profiles;
        Directory.CreateDirectory(folder);
        BoundedFiles.NoLinks(folder);
        var entries = recordings ? Recordings(folder)
            : Directory.EnumerateFiles(folder, "*.json").Order(StringComparer.Ordinal);
        var p = Modal(recordings ? "広域マップの記録" : "プロファイル",
            recordings ? "記録を選ぶと固定データを照合し、一時停止状態で開きます。" : "読み込みに失敗しても現在の構成を維持します。", 808, 618);
        var scroller = Add(p, new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled }, 28, 118, 752, 402);
        var list = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        scroller.AddChild(list);
        void Row(string text, Action load)
        {
            var b = Button(list, text, 0, 0, 695, 48, () => Guard(load));
            b.CustomMinimumSize = new(0, 49);
        }
        if (!recordings)
        {
            Text(p, Short(string.Join("  /  ", content.Lock.Packs.Select(k => $"{k.Id} {k.Version}")), 73),
                28, 533, 735, 51, 15, Mint, Mono);
            foreach (var option in Presets)
                Row(option switch
                {
                    "exercise" => "合同演習     pf.exercise  /  exercise",
                    "arena" => "海峡模擬戦     pf.arena  /  arena",
                    _ => "標準     pf.survey  /  " + option
                }, () => Prepare(library.BuiltIn(option), true));
        }
        foreach (string path in entries.Take(500))
        {
            if (recordings)
            {
                Row(RecordingTitle(path), () =>
                {
                    var replay = FieldRecording.Verify(path).Replay();
                    CloseDialog();
                    saved = path;
                    board.Configure(FieldStage.From(replay.Scenario), true);
                    SwitchTo(replay);
                });
            }
            else Row("追加     " + Short(Path.GetFileNameWithoutExtension(path), 42), () =>
                Prepare(library.Installed.ResolveField(PackResolver.LoadProfile(path)), true));
        }
        if (list.GetChildCount() == 0) Text(p, "保存した試合がありません。", 32, 128, 694, 54, 17);
    }
}
