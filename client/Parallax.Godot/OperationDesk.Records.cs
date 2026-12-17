using Godot;
using Parallax.Adapters;
using Parallax.Core.Operations;
using static Parallax.Client.Ui;
using static Godot.HorizontalAlignment;

namespace Parallax.Client;

internal partial class OperationDesk
{
    private void Records()
    {
        var panel = Dialog("試合の記録", 846, 690);
        string folder = ProjectSettings.GlobalizePath("user://operations");
        Text(panel, $"現在   {Elapsed(Game.Tick)}    /    {Game.Scenario.Roster.Length:N0} 体", 24, 90, 370, 42, 17, Frost, Bold);
        var save = KeyButton(panel, "現在の記録を保存", 580, 90, 242, 44, active: true);
        Text(panel, "保存先", 24, 148, 90, 40, 15, Dim);
        var location = Ui.Input(panel, 110, 148, 712, 40);
        location.MaxLength = 0;
        location.Editable = false;
        location.Text = folder;
        location.AddThemeFontOverride("font", Normal);
        location.AddThemeFontSizeOverride("font_size", 15);
        var rows = Add(panel, new Control(), 24, 213, 798, 341);
        var tally = Text(panel, "", 184, 562, 478, 44, 16, Dim, Normal, Center);
        var feedback = Text(panel, "このフォルダーに .pfop ファイルを置くと、次回から一覧に表示されます。", 24, 620, 798, 45, 15, Sky);
        int page = 0;
        const int perPage = 6;
        var previous = KeyButton(panel, "前のページ", 24, 562, 136, 42);
        var next = KeyButton(panel, "次のページ", 686, 562, 136, 42);
        save.Pressed += () => Transfer(null, false);
        previous.Pressed += () => { page--; Refresh(); };
        next.Pressed += () => { page++; Refresh(); };
        Refresh();

        void Report(string text, bool error = false)
        {
            feedback.Text = Short(text, 52);
            feedback.TooltipText = text;
            feedback.MouseFilter = MouseFilterEnum.Stop;
            Tint(feedback, error ? Coral : Sky);
        }

        void Refresh()
        {
            if (busy) return;
            ClearRows(rows);
            string[] files;
            try
            {
                files = Directory.Exists(folder)
                    ? Directory.EnumerateFiles(folder, "*.pfop").OrderDescending(StringComparer.Ordinal).ToArray()
                    : [];
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Report("一覧を読み込めませんでした。 " + ex.Message, true);
                files = [];
            }
            int pages = Math.Max(1, (files.Length + perPage - 1) / perPage);
            page = Math.Clamp(page, 0, pages - 1);
            previous.Disabled = page == 0;
            next.Disabled = page == pages - 1;
            tally.Text = $"{files.Length:N0} 件    /    {page + 1} ・ {pages} ページ";
            if (files.Length == 0)
                Text(rows, "保存済みの試合はありません。", 0, 112, 798, 68, 19, Dim, Bold, Center);
            int y = 0;
            foreach (string path in files.Skip(page * perPage).Take(perPage))
            {
                Rect(rows, 0, y, 798, 1, Edge);
                Text(rows, Short(Path.GetFileNameWithoutExtension(path), 40), 0, y, 490, 56, 16, Frost, Mono);
                KeyButton(rows, "先頭から", 512, y + 8, 137, 40, () => Transfer(path, true), path);
                KeyButton(rows, "保存時点へ", 657, y + 8, 141, 40, () => Transfer(path, false), path);
                y += 56;
            }
        }

        async void Transfer(string? source, bool fromStart)
        {
            if (busy) return;
            busy = save.Disabled = true;
            Report(source == null ? "記録を書き出しています。" : "記録を読み込み、試合の再現性を検証しています。");
            string destination = Path.Combine(folder, $"op-{DateTime.UtcNow:yyyyMMdd-HHmmss-fff}-T{Game.Tick:D5}.pfop");
            var match = Game;
            try
            {
                // Suspend holds the match at a stable tick. Workers only touch data, never Godot objects.
                var task = Task.Run<Operation?>(() =>
                {
                    if (source != null) return OpStore.Load(source);
                    OpStore.Save(destination, match);
                    return null;
                });
                while (!task.IsCompleted) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                var restored = await task;
                if (restored == null)
                {
                    busy = false;
                    page = 0;
                    Refresh();
                    Report($"保存しました。   {Path.GetFileName(destination)}");
                }
                else
                {
                    int recorded = restored.Tick;
                    if (fromStart) restored.Seek(0);
                    busy = false;
                    resume = false;
                    CloseModal();
                    Start(restored, false);
                    Stage.Overview();
                    Notify($"記録を検証しました。   保存時点 {Elapsed(recorded)}");
                }
            }
            catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException or NotSupportedException)
            {
                Report("記録を処理できませんでした。 " + ex.Message, true);
            }
            finally
            {
                busy = false;
                if (IsInstanceValid(save)) save.Disabled = false;
            }
        }
    }
}
