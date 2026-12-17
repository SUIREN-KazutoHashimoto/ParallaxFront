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
    private Button priorHand = null!, nextHand = null!;
    private Label matchKeys = null!;
    private string defaultKeys = "";
    private Label actor = null!, reason = null!, information = null!, timer = null!, notices = null!;
    private Button toggle = null!, step = null!, normal = null!, fast = null!, last = null!;
    private Button compareFromResult = null!;
    private Button jump = null!;
    private LineEdit jumpInput = null!;
    private HSlider timeline = null!;
    private bool syncTime;

    private void Start()
    {
        GetViewport().GuiReleaseFocus();
        BeginPlacement();
    }

    private void Launch(FieldContent candidate)
    {
        var session = new FieldSession(candidate, modelId: chat?.ModelId);
        writer = new FieldRecording(library.Match(session.Id), session);
        saved = null;
        SwitchTo(session);
        Play();
    }

    private void SwitchTo(FieldSession session)
    {
        if (session.IsReplay)
        {
            ReleasePlanner();
            providerSetup = null;
        }
        setup = false;
        game = session;
        content = session.Content;
        perspective = Perspective.All;
        if (!Draft.Roster.Any(u => u.Id == selected)) selected = Draft.Roster[0].Id;
        selectedIndex = Draft.Roster.IndexOf(Draft.Roster.First(u => u.Id == selected));
        board.Configure(FieldStage.From(Draft), false);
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

    private void JumpToTick()
    {
        if (!game.IsReplay) return;
        if (game.Status == Progress.Running) Pause();
        var card = Modal("再生位置を指定", $"0 〜 {game.LastTick} tick    /    10 tick で 1 秒です。", 538, 222);
        var input = jumpInput = Ui.Input(card, 30, 112, 200, 52);
        input.MaxLength = 0; // Do not silently turn a longer, out-of-range paste into a valid tick.
        input.Text = game.Tick.ToString();
        var hint = Text(card, "Enter  で移動      Esc  で閉じる", 30, 172, 478, 34, 15, Muted);
        void Submit()
        {
            if (!long.TryParse(input.Text.Trim(), System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture, out var tick) || tick > game.LastTick)
            {
                hint.Text = $"0 から {game.LastTick} までの整数を入力してください。";
                Tint(hint, Red);
                input.GrabFocus();
                input.SelectAll();
                return;
            }
            CloseDialog();
            Seek(tick);
        }
        Text(card, "tick", 244, 112, 70, 52, 17, White, Mono);
        Button(card, "移動", 330, 112, 178, 52, Submit, 17, true);
        input.TextSubmitted += _ => Submit();
        input.GrabFocus();
        input.SelectAll();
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
                chat?.RecordCalls(game);
                ReleasePlanner();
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
        linkStatus = Text(side, "", 20, 323, 320, 31, 14, Mint);
        notices = Text(side, "", 20, 353, 320, 99, 15, Muted);
        Rect(side, 20, 463, 320, 1, Line);
        Text(side, "直近のイベント", 20, 484, 320, 40, 19, White, Bold);
        for (int i = 0; i < history.Length; i++)
            history[i] = Text(side, "", 20, 539 + 43 * i, 320, 38, 15, i == 4 ? Mint : Muted);
        BuildArenaPanel();
        toggle = Button(lower, "一時停止", 19, 19, 152, 51, Toggle, 17, true);
        step = Button(lower, "1 tick   →", 184, 19, 115, 51, Step, 16);
        normal = Button(lower, "×1", 315, 19, 74, 51, () => Speed(1));
        fast = Button(lower, "×4", 397, 19, 74, 51, () => Speed(4));
        if (game.IsReplay)
        {
            jump = Button(lower, "", 484, 19, 183, 51, JumpToTick, 16, tooltip: "再生位置を指定   T");
            branchSettings = Button(lower, "ここで分岐", 680, 19, 144, 51, () => Guard(BranchOptions), 16);
        }
        else timer = Text(lower, "", 477, 20, 330, 49, 16, Muted, Mono, Center);
        last = Button(lower, "結果", 836, 19, 159, 51, () =>
        {
            if (game.IsReplay && game.Result == null) Guard(ChooseComparison);
            else Results();
        });
        timeline = Add(lower, new HSlider
        {
            MinValue = 0, MaxValue = game.IsReplay ? game.LastTick : game.Limit, Step = 1,
            Editable = game.IsReplay, FocusMode = FocusModeEnum.None
        }, 23, 84, 968, 25);
        timeline.AddThemeColorOverride("grabber_area", Mint);
        timeline.ValueChanged += value => { if (!syncTime) Seek((long)value); };
        var keys = game.IsReplay
            ? "Space  停止・再開    ← →  1 tick    T  再生位置    PgUp / PgDn  駒を選択    右ドラッグ  見回す    H  表示切替"
            : "Space  停止・再開     →  1 tick     PgUp / PgDn  駒を選択     右ドラッグ  見回す     Q / E  上下     H  表示切替";
        defaultKeys = keys;
        matchKeys = Text(lower, keys, 21, 115, 975, 34, 15);
        priorHand = Button(lower, "前の判定", 744, 114, 119, 35, () => MoveRound(false), 14);
        nextHand = Button(lower, "次の判定", 873, 114, 120, 35, () => MoveRound(true), 14);
    }

    private void MoveRound(bool forward)
    {
        const int period = ArenaReferee.Period;
        if (game.IsReplay)
        {
            long destination = forward ? (game.Tick / period + 1) * period : Math.Max(0, (game.Tick - 1) / period * period);
            Seek(destination);
            return;
        }
        if (!forward || game.Result != null || game.Status == Progress.PhasePending) return;
        game.Pause();
        long target = (game.Tick / period + 1) * period;
        while (game.Tick < target && game.Status == Progress.Paused) game.SingleStep();
        Arrived(); // A policy prompt or a finished game can precede the requested round.
    }

    private static string Describe(string code) => code switch
    {
        "start" => "開始", "open" => "公開", "closed" => "完了", "received" => "通知を受信",
        "point" => "得点", "score" => "目標点に到達", "time" => "時間終了",
        "no-chart" => "地図端末なし・待機", "no-task" => "対応する課題を待機", "unreachable" => "行動領域外で待機",
        "not-ready" => "始動時刻を待機", "at-known" => "課題の位置に到着", "toward-known" => "受信した課題へ移動",
        _ when code.StartsWith("arena-", StringComparison.Ordinal) => ArenaOutcome(code[6..]),
        _ when code.StartsWith("policy-", StringComparison.Ordinal) => "方針   " + Resolution(code[7..]),
        _ => code
    };

    private void RefreshMatch()
    {
        for (int i = 0; i < 3; i++) Paint(audienceButtons[i], (int)perspective == i);
        var u = view.Units.First(a => a.Id == selected);
        var p = u.Position;
        var kit = view.Equipment[view.Units.IndexOf(u)];
        linkStatus.Text = KitSummary(kit);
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
        ShowReceipt(u, kit);
        RefreshDuel();
        bool arena = arenaToggle.Visible;
        priorHand.Visible = arena && game.IsReplay;
        priorHand.Disabled = game.Tick == 0;
        nextHand.Visible = arena;
        nextHand.Disabled = game.Result != null || game.Status == Progress.PhasePending;
        matchKeys.Text = arena ? "Space  停止・再開    →  1 tick    PgUp / PgDn  駒を選択    L  単体ラベル    H  表示切替" : defaultKeys;
        toggle.Text = game.Result != null ? game.IsReplay ? "先頭から再生" : "結果を見る" :
            game.Status == Progress.Running ? "一時停止" : "再開";
        step.Disabled = game.Status != Progress.Paused;
        if (game.IsReplay)
        {
            jump.Text = $"T {game.Tick} / {game.LastTick}";
            branchSettings.Disabled = saved == null || game.Tick >= game.LastTick;
            last.Text = game.Result == null ? "比較" : "結果";
        }
        else timer.Text = $"T {game.Tick:0000} / {timeline.MaxValue:0000}     {game.Tick * .1:0.0} s";
        last.Disabled = game.Result == null && !game.IsReplay;
        Paint(normal, game.Speed == 1);
        Paint(fast, game.Speed == 4);
        syncTime = true;
        timeline.Value = game.Tick;
        syncTime = false;
    }

    private void Results()
    {
        var result = game.Result;
        if (result == null) return;
        var p = Modal(result.Winner == null ? "引き分け" : $"{Short(result.Winner, 20)}   勝利",
            $"{Describe(result.Reason)}    /    tick {result.Tick}    /    {result.Tick * .1:0.0} 秒", 746, 558);
        Text(p, string.Join("\n", view.Teams.OrderByDescending(t => t.Score).Select(Standing)),
            34, 102, 433, 216, view.Teams.Length > 6 ? 14 : 17, White, Bold);
        if (game.ModelCalls.Count > 0)
            Button(p, "LLM 利用履歴", 478, 99, 236, 42, () => UsageReport(), 15);
        if (view.Units.Any(u => u.Arena != null))
            Button(p, "模擬戦績", 478, 149, 236, 46, ArenaStandings, 15);
        if (game.Inputs.Count > 0)
            showPolicies = Button(p, $"方針の履歴   {game.Inputs.Count} 回", 478, 259, 236, 46, () => PolicyHistory(), 15);
        if (game.IsReplay) compareFromResult = Button(p, "試合を比較", 478, 204, 236, 46, () => Guard(ChooseComparison), 15);
        Text(p, $"試合 ID     {game.Id:N}", 34, 324, 680, 29, 16, Muted, Mono);
        if (game.Origin is { } origin)
            Text(p, $"分岐元      {origin.ParentId:N}    /    T{origin.AtTick}", 34, 356, 680, 29, 16, Gold, Mono);
        Text(p, saved == null ? "保存できませんでした。保存先を確認して再試行してください" : "記録を照合しました",
            34, 395, 680, 36, 16, saved == null ? Red : Mint);
        Button(p, "盤面に戻る", 33, 459, 152, 57, CloseDialog);
        Button(p, "準備へ", 195, 459, 128, 57, () => { CloseDialog(); Prepare(content); });
        Button(p, "再試行", 333, 459, 141, 57, () => { CloseDialog(); Guard(Start); });
        if (saved != null)
            Button(p, "リプレイを開く", 484, 459, 231, 57, () => Guard(() =>
            {
                var playback = FieldRecording.Verify(saved).Replay();
                CloseDialog();
                SwitchTo(playback);
            }), 17, true);
        else Button(p, "保存を再試行", 484, 459, 231, 57, () => Guard(() =>
        {
            FieldRecording.SaveFinished(library.Match(game.Id), game);
            saved = library.Match(game.Id);
            CloseDialog();
            Results();
        }), 17, true);
    }
}
