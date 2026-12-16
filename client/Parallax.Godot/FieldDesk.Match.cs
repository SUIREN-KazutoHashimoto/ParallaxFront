using System.Diagnostics;
using Godot;
using Parallax.Adapters;
using Parallax.Adapters.Fields;
using Parallax.App;
using Parallax.App.Fields;
using Parallax.Core;
using Parallax.Core.Fields;
using static Parallax.Client.Ui;
using static Godot.HorizontalAlignment;

namespace Parallax.Client;

internal partial class FieldDesk
{
    private readonly List<Button> audienceButtons = [];
    private readonly Label[] history = new Label[5];
    private Label actor = null!, reason = null!, information = null!, timer = null!, notices = null!;
    private Button toggle = null!, step = null!, normal = null!, fast = null!, last = null!;
    private HSlider timeline = null!;
    private bool syncTime;

    private void Start()
    {
        GetViewport().GuiReleaseFocus();
        BeginPlacement();
    }

    private void Launch(FieldContent candidate, bool placed = false)
    {
        string? modelId = placed || FieldSession.RequiresPhaseModel(candidate.Draft) ? local.ModelId : null;
        var session = new FieldSession(candidate, modelId: modelId);
        writer = new FieldRecording(library.Match(session.Id), session);
        saved = null;
        SwitchTo(session);
        Play();
    }

    private void SwitchTo(FieldSession session)
    {
        setup = false;
        game = session;
        content = session.Content;
        perspective = Perspective.All;
        if (!Draft.Roster.Any(u => u.Id == selected)) selected = Draft.Roster[0].Id;
        selectedIndex = Draft.Roster.IndexOf(Draft.Roster.First(u => u.Id == selected));
        board.Configure(Draft, false);
        BuildMatch();
        Refresh();
    }

    private void Play()
    {
        if (game.IsReplay && game.Result != null) game.Seek(0);
        game.Play();
        lastUpdate = Stopwatch.GetTimestamp();
        Refresh();
    }

    private void Pause() { game.Pause(); Refresh(); }

    private void Toggle()
    {
        if (game.Status == Progress.Running) Pause();
        else if (game.Result != null && !game.IsReplay) Results();
        else Play();
    }

    private void Step()
    {
        if (game.Status != Progress.Paused) return;
        game.SingleStep();
        Arrived();
    }

    private void Seek(long to)
    {
        if (!game.IsReplay) return;
        game.Seek(Math.Clamp(to, 0, game.LastTick));
        Refresh();
    }

    private void Speed(int value)
    {
        game.SetSpeed(value);
        Refresh();
    }

    private void Arrived()
    {
        if (game.Status == Progress.PhasePending)
        {
            Refresh();
            PromptPhase();
            return;
        }
        if (game.Result != null)
        {
            if (!game.IsReplay && writer != null) Guard(() =>
            {
                writer.Commit();
                saved = writer.Target;
                writer = null;
            });
            if (expanded) Expand(false);
            Refresh();
            Results();
        }
        else Refresh();
    }

    private void BuildMatch()
    {
        Clear(side);
        Clear(lower);
        audienceButtons.Clear();
        Text(side, "観戦視点", 20, 16, 320, 42, 22, White, Bold);
        for (int i = 0; i < 3; i++)
        {
            int index = i;
            audienceButtons.Add(Button(side, new[] { "全体", "陣営", "個体" }[i], 20 + i * 109, 71, 102, 41,
                () => { perspective = (Perspective)index; Refresh(); }));
        }
        Rect(side, 20, 138, 320, 1, Line);
        Button(side, "‹", 20, 159, 42, 43, () => Cycle(-1), 24);
        Button(side, "›", 298, 159, 42, 43, () => Cycle(1), 24);
        actor = Text(side, "", 65, 160, 229, 43, 19, Mint, Bold, Center);
        information = Text(side, "", 20, 220, 320, 38, 16, White, Mono, Center);
        reason = Text(side, "", 20, 264, 320, 56, 16, White, Bold);
        notices = Text(side, "", 20, 332, 320, 111, 15, Muted);
        Rect(side, 20, 463, 320, 1, Line);
        Text(side, "直近のイベント", 20, 484, 320, 40, 19, White, Bold);
        for (int i = 0; i < history.Length; i++)
            history[i] = Text(side, "", 20, 539 + 43 * i, 320, 38, 15, i == 4 ? Mint : Muted);
        toggle = Button(lower, "一時停止", 19, 19, 152, 51, Toggle, 17, true);
        step = Button(lower, "1 tick   →", 184, 19, 115, 51, Step, 16);
        normal = Button(lower, "×1", 315, 19, 74, 51, () => Speed(1));
        fast = Button(lower, "×4", 397, 19, 74, 51, () => Speed(4));
        timer = Text(lower, "", 483, 20, 330, 49, 16, Muted, Mono, Center);
        last = Button(lower, "結果", 836, 19, 159, 51, Results);
        timeline = Add(lower, new HSlider
        {
            MinValue = 0, MaxValue = game.IsReplay ? game.LastTick : game.Limit, Step = 1,
            Editable = game.IsReplay, FocusMode = FocusModeEnum.None
        }, 23, 84, 968, 25);
        timeline.AddThemeColorOverride("grabber_area", Mint);
        timeline.ValueChanged += value => { if (!syncTime) Seek((long)value); };
        Text(lower, "Space  停止・再開     →  1 tick     PgUp / PgDn  駒を選択     右ドラッグ  見回す     Q / E  上下     H  表示切替", 21, 115, 975, 34, 15);
    }

    private static string Describe(string code) => code switch
    {
        "start" => "開始", "open" => "公開", "closed" => "完了", "received" => "通知を受信",
        "point" => "得点", "score" => "目標点に到達", "time" => "時間終了",
        "no-task" => "対応する課題を待機", "unreachable" => "行動領域外で待機",
        "not-ready" => "始動時刻を待機", "at-known" => "課題の位置に到着", "toward-known" => "受信した課題へ移動",
        _ when code.StartsWith("policy-", StringComparison.Ordinal) => "方針   " + Resolution(code[7..]),
        _ => code
    };

    private void RefreshMatch()
    {
        for (int i = 0; i < 3; i++) Paint(audienceButtons[i], (int)perspective == i);
        var u = view.Units.First(a => a.Id == selected);
        var p = u.Position;
        actor.Text = $"{Short(u.Id, 7)}   /   {Short(content.NameOf(Draft.UnitCatalog.First(t => t.Id == u.Type)), 7)}";
        Tint(actor, new Color(Draft.Teams.First(t => t.Id == u.Team).Color).Lightened(.4f));
        information.Text = $"X {p.X}     Y {p.Y}     Z {p.Z}";
        reason.Text = Describe(u.Reason) + "\n" + Short(u.TargetId ?? "—", 25);
        var known = u.Known.Where(n => n.Kind == "open" && (n.Task.Layer == u.Layer || n.Task.Layer == "any")).ToArray();
        string seen = string.Join("\n", known.Take(2).Select(n => $"{(n.Task.Kind == "bonus" ? "加点" : "通常")}  X {n.Task.X}   Z {n.Task.Z}    受信 {n.Due}"));
        notices.Text = $"認識中  {known.Length} 件    /    {Policy(view.Teams.First(t => t.Id == u.Team).Policy)}\n" + (seen.Length == 0 ? "対象なし" : seen);
        var recent = view.History.TakeLast(history.Length).ToArray();
        for (int i = 0; i < history.Length; i++)
        {
            int index = i - history.Length + recent.Length;
            if (index < 0) { history[i].Text = ""; continue; }
            var e = recent[index];
            string who = Short(e.UnitId ?? e.TeamId ?? "—", 6);
            var text = e.Reason == "point" ? $"+{e.Points} 点" : Describe(e.Reason);
            history[i].Text = $"T{e.Tick:000}   {who}    {text}";
        }
        toggle.Text = game.Result != null ? game.IsReplay ? "先頭から再生" : "結果を見る" :
            game.Status == Progress.Running ? "一時停止" : "再開";
        step.Disabled = game.Status != Progress.Paused;
        last.Disabled = game.Result == null;
        Paint(normal, game.Speed == 1);
        Paint(fast, game.Speed == 4);
        timer.Text = $"T {game.Tick:0000} / {timeline.MaxValue:0000}     {game.Tick * .1:0.0} s";
        syncTime = true;
        timeline.Value = game.Tick;
        syncTime = false;
    }

    private void Results()
    {
        var result = game.Result;
        if (result == null) return;
        var p = Modal(result.Winner == null ? "引き分け" : $"{Short(result.Winner, 20)}   勝利",
            $"{Describe(result.Reason)}    /    tick {result.Tick}    /    {result.Tick * .1:0.0} 秒", 746, 510);
        Text(p, string.Join("\n", game.State.Teams.OrderByDescending(t => t.Score)
            .Select((t, i) => $"{game.State.Teams.Count(o => o.Score > t.Score) + 1}     {Short(t.Id, 10)}    {t.Score} 点    {Policy(t.Policy)}")),
            34, 106, 676, 194, game.State.Teams.Length > 5 ? 13 : 19, White, Bold);
        if (game.Inputs.Count > 0)
            showPolicies = Button(p, $"方針の履歴   {game.Inputs.Count} 回", 478, 301, 236, 46, () => PolicyHistory(), 15);
        Text(p, $"ID   {game.Id:N}", 34, 309, 680, 32, 16, Muted, Mono);
        Text(p, saved == null ? "保存できませんでした。保存先を確認して再試行してください" : "記録を照合しました",
            34, 348, 680, 36, 16, saved == null ? Red : Mint);
        Button(p, "盤面に戻る", 33, 411, 152, 57, CloseDialog);
        Button(p, "準備へ", 195, 411, 128, 57, () => { CloseDialog(); Prepare(content); });
        Button(p, "再試行", 333, 411, 141, 57, () => { CloseDialog(); Guard(Start); });
        if (saved != null)
            Button(p, "リプレイを開く", 484, 411, 231, 57, () => Guard(() =>
            {
                var playback = FieldRecording.Verify(saved).Replay();
                CloseDialog();
                SwitchTo(playback);
            }), 17, true);
        else Button(p, "保存を再試行", 484, 411, 231, 57, () => Guard(() =>
        {
            FieldRecording.SaveFinished(library.Match(game.Id), game);
            saved = library.Match(game.Id);
            CloseDialog();
            Results();
        }), 17, true);
    }
}
