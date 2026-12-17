using Godot;
using Parallax.Adapters;
using Parallax.Adapters.Fields;
using Parallax.App;
using Parallax.App.Fields;
using Parallax.Core.Fields;
using static Parallax.Client.Ui;
using static Godot.HorizontalAlignment;

namespace Parallax.Client;

internal partial class FieldDesk
{
    private sealed record ComparisonData(string FirstPath, FieldSession First, string SecondPath,
        FieldSession Second, FieldComparison Report);
    private Task<ComparisonData>? analysis;
    private Button branchSettings = null!, executeBranch = null!, compareParent = null!, replayFirst = null!, replaySecond = null!;
    private OptionButton branchTeam = null!;
    private readonly List<Button> branchChoices = [], changePoints = [], candidates = [];

    private void BranchOptions()
    {
        if (!game.IsReplay || saved is not { } path || game.Tick >= game.LastTick) return;
        Pause();
        long at = game.Tick;
        var teams = Draft.Teams;
        var p = Modal("ここから分岐", $"T{at}   /   {at * .1:0.0} 秒     選んだ陣営の方針を T{at + 1} から変更します。", 780, 479);
        Text(p, "対象の陣営", 32, 119, 133, 48, 17, White, Bold);
        string current = Draft.Roster[selectedIndex].Team;
        branchTeam = Option(p, 165, 119, 267, 48, teams.Select(t => $"{Short(t.Id, 7)}    {Short(t.Name, 10)}"),
            teams.IndexOf(teams.Single(t => t.Id == current)));
        var before = Text(p, "", 439, 119, 309, 48, 16, Muted, Bold, Right);
        string[] choices = ["score", "bonus"];
        string choice = "";
        void SelectChoice(int index)
        {
            choice = choices[index];
            for (int n = 0; n < branchChoices.Count; n++) Paint(branchChoices[n], n == index);
        }
        void SelectTeam()
        {
            string id = teams[branchTeam.Selected].Id;
            var policy = game.State.Teams.First(t => t.Id == id).Policy;
            var original = game.Inputs.FirstOrDefault(b => b.AtTick == at)?.Choices.First(c => c.TeamId == id).Applied ?? policy;
            before.Text = "元の試合での次の方針    " + Policy(original);
            SelectChoice(original == "score" ? 1 : 0);
        }
        branchChoices.Clear();
        for (int i = 0; i < choices.Length; i++)
        {
            int atIndex = i;
            branchChoices.Add(Button(p, Policy(choices[i]), 32 + i * 365, 197, 351, 56, () => SelectChoice(atIndex), 18));
        }
        branchTeam.ItemSelected += _ => SelectTeam();
        SelectTeam();
        Rect(p, 32, 279, 716, 1, Line);
        Text(p, "元の記録を残し、別の試合として最後まで計算します。\n以降の回答は元の記録から引き継ぎます。モデルへの問い合わせはありません。",
            32, 296, 716, 66, 16, Muted);
        Button(p, "キャンセル", 32, 389, 217, 55, CloseDialog);
        executeBranch = Button(p, "分岐を保存して比較", 437, 389, 311, 55, () =>
        {
            string teamId = teams[branchTeam.Selected].Id;
            var store = library;
            Analyze(() =>
            {
                var parent = FieldRecording.Verify(path);
                var child = FieldRecording.Branch(parent, at, teamId, choice, store);
                return new(path, parent, store.Match(child.Id), child, FieldRecording.Compare(parent, child));
            });
        }, 17, true);
    }

    private void ChooseComparison()
    {
        if (!game.IsReplay || saved is not { } path) return;
        Pause();
        BoundedFiles.NoLinks(library.Matches);
        var p = Modal("比較する記録を選択", "同じマップ・初期配置・ルールで行った試合を比較できます。", 824, 627);
        void Pair(string a, string b) => Analyze(() =>
        {
            var first = FieldRecording.Verify(a);
            var second = FieldRecording.Verify(b);
            return new(a, first, b, second, FieldRecording.Compare(first, second));
        });
        int y = 121;
        string? parent = game.Origin == null ? null : library.Match(game.Origin.ParentId);
        if (parent != null && File.Exists(Path.Combine(parent, "match.json")))
        {
            compareParent = Button(p, $"分岐元と比較     T{game.Origin!.AtTick}    /    {Short(game.Origin.TeamId, 9)}    {Policy(game.Origin.Choice)}",
                31, y, 762, 53, () => Pair(parent, path), 17, true);
            y += 74;
        }
        var scroller = Add(p, new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled }, 31, y, 762, 580 - y);
        var list = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        scroller.AddChild(list);
        candidates.Clear();
        foreach (var dir in Recordings(library.Matches).Where(d => d != path && d != parent).Take(500))
        {
            var item = Button(list, RecordingTitle(dir), 0, 0, 690, 48, () => Pair(path, dir));
            item.CustomMinimumSize = new(0, 49);
            candidates.Add(item);
        }
        if (y == 121 && candidates.Count == 0)
            Text(p, "ほかの記録がありません。「ここで分岐」から条件を変えて試せます。", 31, 140, 750, 54, 17);
    }

    // Restore and verify complete matches on a worker. Godot controls stay on the main thread.
    private void Analyze(Func<ComparisonData> compute)
    {
        Modal("記録を照合中", "両方の試合を再生し、最初の差を調べています。", 610, 144, true);
        analysis = Task.Run(compute);
    }

    private void ReadAnalysis()
    {
        if (analysis is not { IsCompleted: true } task) return;
        analysis = null;
        CloseDialog();
        Guard(() => ShowComparison(task.GetAwaiter().GetResult()));
    }

    private void ShowComparison(ComparisonData data)
    {
        var report = data.Report;
        var origin = data.Second.Origin;
        bool branch = origin?.ParentId == report.FirstId;
        string title = branch ? $"T{origin!.AtTick}    /    {Short(origin.TeamId, 15)}    {Policy(origin.Choice)}    /    T{origin.AtTick + 1} から適用"
            : "同じ初期状態から開始した 2 試合の比較です。";
        int y = 273 + 47 * report.Teams.Length;
        var p = Modal(branch ? "分岐の比較" : "試合の比較", title, 918, y + 183);
        static string Result(SurveyResult r) => $"{(r.Winner == null ? "引き分け" : Short(r.Winner, 9) + " 勝利")}    /    {Describe(r.Reason)}    T{r.Tick}";
        string left = branch ? "分岐元" : "試合 1", right = branch ? "分岐後" : "試合 2";
        void Outcome(int x, string title, Guid id, SurveyResult r, Color color)
        {
            Card(p, x, 110, 419, 97, Ink, Line);
            Text(p, title, x + 16, 120, 108, 32, 17, color, Bold);
            Text(p, id.ToString("N"), x + 104, 120, 299, 32, 14, Muted, Mono, Right);
            Text(p, Result(r), x + 16, 152, 387, 41, 17, White, Bold);
        }
        Outcome(32, left, report.FirstId, report.FirstResult, White);
        Outcome(467, right, report.SecondId, report.SecondResult, Mint);
        Rect(p, 32, 256, 854, 1, Line);
        Text(p, "陣営", 32, 216, 175, 37, 15, Muted);
        Text(p, left, 210, 216, 222, 37, 15, Muted, Bold, Right);
        Text(p, right, 462, 216, 229, 37, 15, Mint, Bold, Right);
        Text(p, "得点の増減", 703, 216, 181, 37, 15, Muted, Bold, Right);
        int peak = Math.Max(1, report.Teams.Max(t => Math.Max(t.First, t.Second)));
        int row = 266;
        foreach (var team in report.Teams)
        {
            Text(p, Short(team.TeamId, 13), 32, row, 166, 41, 17, White, Bold);
            void Bar(int x, int score, Color tint)
            {
                Rect(p, x, row + 16, 145, 9, Tile);
                if (score > 0) Rect(p, x, row + 16, 145f * score / peak, 9, tint);
                Text(p, score.ToString(), x + 148, row, 81, 41, 18, tint, Mono, Right);
            }
            Bar(203, team.First, Muted);
            Bar(462, team.Second, Mint);
            Text(p, $"{team.Delta:+#;-#;0} 点", 702, row, 182, 41, 18, team.Delta == 0 ? Muted : Gold, Bold, Right);
            row += 47;
        }
        Rect(p, 32, y, 854, 1, Line);
        long chosen = 0;
        var startPoints = new long?[] { branch ? origin!.AtTick : 0L, report.FirstDifferentTick, report.FirstScoreTick };
        void SelectTime(int index)
        {
            chosen = startPoints[index]!.Value;
            for (int n = 0; n < changePoints.Count; n++) Paint(changePoints[n], n == index);
        }
        string[] labels = [branch ? "分岐時点" : "開始時点", "最初の状態差", "最初の得点差"];
        changePoints.Clear();
        for (int i = 0; i < startPoints.Length; i++)
        {
            int index = i;
            string point = startPoints[i] is long tick ? "T" + tick : "差なし";
            var b = Button(p, $"{labels[i]}     {point}", 32 + i * 289, y + 19, 276, 43, () => SelectTime(index), 16);
            b.Disabled = startPoints[i] == null;
            changePoints.Add(b);
        }
        SelectTime(report.FirstScoreTick != null ? 2 : report.FirstDifferentTick != null ? 1 : 0);
        void Open(string path, FieldSession session)
        {
            var replay = session.Replay();
            replay.Seek(Math.Min(chosen, session.LastTick));
            saved = path;
            CloseDialog();
            SwitchTo(replay);
        }
        replayFirst = Button(p, left + " を開く", 32, y + 88, 419, 58, () => Open(data.FirstPath, data.First));
        replaySecond = Button(p, right + " を開く", 467, y + 88, 419, 58, () => Open(data.SecondPath, data.Second), 18, true);
    }
}
