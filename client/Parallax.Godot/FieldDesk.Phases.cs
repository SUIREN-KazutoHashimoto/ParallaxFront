using System.Collections.Immutable;
using System.Diagnostics;
using Godot;
using Parallax.App;
using Parallax.App.Fields;
using Parallax.App.Planning;
using static Parallax.Client.Ui;
using static Godot.HorizontalAlignment;

namespace Parallax.Client;

internal partial class FieldDesk
{
    private Button phaseSettings = null!, savePhases = null!, submitPolicy = null!, skipPolicy = null!, showPolicies = null!;
    private readonly List<Button> policies = [];
    private readonly List<OptionButton> phaseModes = [];
    private LineEdit scheduleInput = null!;
    private Label phaseDeadline = null!;
    private CancellationTokenSource? waiting;
    private Task<PhaseAnswer>? inference;
    private PhaseQuestion? question;
    private IPhaseModel? phaseChat;
    private int deadlineSeconds;
    private long requestStarted;
#if DEBUG
    private IPhaseModel? simulatedPhase;
#endif

    private static ImmutableArray<int> ParseTimes(string input)
    {
        if (string.IsNullOrWhiteSpace(input)) return [];
        var times = ImmutableArray.CreateBuilder<int>();
        foreach (var text in input.Split([',', '，', '、']))
        {
            if (!int.TryParse(text.Trim(), out int sec)) throw new ValidationError("INPUT", "時刻は開始からの秒数をカンマで区切ってください");
            times.Add(sec);
        }
        return times.ToImmutable();
    }

    private static string Policy(string name) => name switch
    {
        "bonus" => "ボーナス優先", "score" => "通常優先", _ => "方針維持"
    };

    private static string Origin(string source) => source switch
    {
        "localLlm" => "ローカル LLM", "openai" => "OpenAI", "ollama" => "Ollama", "manual" => "手動", "branch" => "分岐", _ => "設定通り"
    };

    private static string Resolution(string reason) => reason switch
    {
        "ok" => "確定", "skip" => "スキップ", "keep" => "維持", "invalid" => "回答不正",
        "limit" => "送信上限", "key" => "キー未設定", "auth" => "認証失敗", "rate" => "利用制限",
        "refusal" => "回答辞退", "http" => "通信エラー", "cancelled" => "中止",
        "timeout" => "時間切れ", "stale" => "期限外の回答", "disconnected" => "接続失敗", _ => "不明"
    };

    private void PhaseOptions()
    {
        if (providerSetup != null) { ProviderOptions(); return; }
        var p = Modal("作戦フェーズ", "指定した時刻に一時停止し、各陣営が次の方針を選びます。空欄にすると無効になります。", 814, 681);
        Text(p, $"開始からの秒数    /    1 – {Draft.TimeLimitSeconds}     小さい順に指定", 31, 111, 715, 32, 16, Muted, Bold);
        scheduleInput = Ui.Input(p, 31, 156, 604, 48);
        scheduleInput.MaxLength = 22000;
        scheduleInput.Text = string.Join(", ", Draft.PhaseTimesSeconds);
        scheduleInput.PlaceholderText = "3, 10, 15";
        Button(p, "無効にする", 648, 156, 133, 48, () => scheduleInput.Text = "", 15);
        Rect(p, 31, 234, 750, 1, Line);
        Text(p, "陣営ごとの回答方法", 31, 251, 748, 32, 16, Mint, Bold);
        phaseModes.Clear();
        for (int i = 0; i < Draft.Teams.Length; i++)
        {
            var t = Draft.Teams[i];
            int x = 31 + (i % 2) * 390, y = 296 + (i / 2) * 53;
            Text(p, Short(t.Name, 9), x, y, 153, 43, 16, White, Bold);
            phaseModes.Add(Option(p, x + 155, y, 204, 43, ["方針維持", "手動", "ローカル LLM"], Array.IndexOf(Plans, t.Phase)));
        }
        Text(p, "同時に決着した場合は試合終了を優先します。\nローカル LLM のモデル名と期限は「初期配置・モデル設定」で指定します。", 31, 509, 750, 62, 15, Muted);
        Button(p, "キャンセル", 31, 596, 240, 55, CloseDialog);
        savePhases = Button(p, "時刻と回答方法を適用", 421, 596, 360, 55, () => Guard(() =>
        {
            var applied = Draft with
            {
                PhaseTimesSeconds = ParseTimes(scheduleInput.Text),
                Teams = [.. Draft.Teams.Select((t, i) => t with { Phase = Plans[phaseModes[i].Selected] })]
            };
            Edit(applied);
            CloseDialog();
            if (FieldSession.RequiresPhaseModel(applied) && local.Model.Length == 0) PlannerOptions();
            else Notify(applied.PhaseTimesSeconds.IsEmpty ? "作戦フェーズを無効にしました" : "作戦フェーズを設定しました");
        }), 17, true);
    }

    private void PromptPhase()
    {
        var ticket = question = game.Question ?? throw new InvalidOperationException("Expected a phase question.");
        var own = ticket.View;
        bool manual = ticket.Source == "manual";
        var p = Modal($"作戦フェーズ    /    {Short(own.TeamId, 18)}",
            $"経過 {own.Tick / 10.0:0.0} 秒     T{own.Tick}    /    時間停止中     /    次の tick から適用", 813, 544, true);
        Text(p, $"自陣営の得点     {own.Score} 点", 32, 120, 365, 48, 20, White, Bold);
        Text(p, "現在の方針     " + Policy(own.Policy), 398, 120, 383, 48, 20, Mint, Bold, Right);
        string tasks = string.Join("   /   ", own.PublicTasks.Select(t => t == "collect" ? "通常" : "ボーナス"));
        Text(p, "受信済みの課題     " + (tasks.Length == 0 ? "なし" : tasks), 32, 178, 749, 41, 17, White);
        Rect(p, 32, 246, 749, 1, Line);
        if (manual)
        {
            int chosen = 0;
            policies.Clear();
            void SelectPolicy(int index)
            {
                chosen = index;
                for (int n = 0; n < policies.Count; n++) Paint(policies[n], index == n);
            }
            Text(p, "次の方針を選んでください。スキップすると現在の方針を維持します。", 32, 263, 749, 46, 16, Muted);
            for (int i = 0; i < own.AllowedChoices.Length; i++)
            {
                int at = i;
                policies.Add(Button(p, Policy(own.AllowedChoices[i]), 32 + 254 * i, 323, 241, 59, () => SelectPolicy(at), 18));
            }
            SelectPolicy(0);
            void Answer(string? choice)
            {
                if (!ReferenceEquals(game.Question, ticket)) return;
                game.AnswerManual(ticket, choice);
                AfterAnswer();
            }
            skipPolicy = Button(p, "スキップ", 32, 445, 226, 59, () => Answer(null));
            submitPolicy = Button(p, "方針を確定", 464, 445, 317, 59, () => Answer(own.AllowedChoices[chosen]), 18, true);
        }
        else
        {
            var route = providerSetup?.Routes.Single(r => r.TeamId == own.TeamId && r.Purpose == "phase");
            deadlineSeconds = route?.Seconds ?? local.Seconds;
            Text(p, $"{Origin(route?.Provider ?? "ollama")} に問い合わせています", 32, 274, 749, 44, 20, White, Bold);
            phaseDeadline = Text(p, "", 32, 332, 749, 48, 18, Mint, Bold);
            Text(p, "期限切れ・接続失敗・無効な回答の場合は現在の方針で再開します。\n採用結果は試合後に「方針の履歴」で確認できます。", 32, 419, 749, 72, 16, Muted);
            waiting = new();
            phaseChat = chat!.Router;
            IPhaseModel model = phaseChat;
#if DEBUG
            if (simulatedPhase != null) model = simulatedPhase;
#endif
            requestStarted = Stopwatch.GetTimestamp();
            inference = PhaseModel.RequestAsync(model, own, ticket.PhaseId, TimeSpan.FromSeconds(deadlineSeconds + 1), waiting.Token);
            Countdown();
        }
    }

    private void Countdown()
    {
        double left = Math.Max(0, deadlineSeconds - Stopwatch.GetElapsedTime(requestStarted).TotalSeconds);
        phaseDeadline.Text = $"回答期限まで    {left:0.0} 秒";
    }

    private void ReadPhase()
    {
        if (inference == null || question == null) return;
        if (!inference.IsCompleted) { Countdown(); return; }
        var answer = inference.GetAwaiter().GetResult();
        game.AnswerModel(question, answer);
        AfterAnswer();
    }

    private void StopPhases()
    {
        waiting?.Cancel();
        waiting?.Dispose();
        waiting = null;
        phaseChat = null;
        inference = null;
        question = null;
    }

    private void AfterAnswer()
    {
        StopPhases();
        CloseDialog();
        if (game.Question != null) { PromptPhase(); return; }
        lastUpdate = Stopwatch.GetTimestamp();
        Refresh();
    }

    private void UsageReport(int page = 0)
    {
        var calls = game.ModelCalls;
        int total = (calls.Count + 7) / 8;
        int controlsY = 145 + Math.Min(8, calls.Count) * 60;
        var p = Modal("LLM 利用履歴",
            $"送信 {calls.Count(c => c.Sent)} 件    /    報告されたトークン数    入力 {calls.Sum(c => (long)c.InputTokens)}    出力 {calls.Sum(c => (long)c.OutputTokens)}",
            942, controlsY + 85);
        int y = 117;
        foreach (var c in calls.Skip(page * 8).Take(8))
        {
            Text(p, $"T{c.Tick}    {Short(c.TeamId, 14)}", 32, y, 278, 44, 16, White, Bold);
            Text(p, $"{Origin(c.Provider)}    /    {(c.Purpose == "phase" ? "方針" : "配置")}", 300, y, 192, 44, 16, Mint, Bold);
            Text(p, Resolution(c.Reason), 500, y, 122, 44, 16, c.Reason == "ok" ? Muted : Gold);
            Text(p, c.Sent ? $"入力 {c.InputTokens}    出力 {c.OutputTokens}" : "未送信", 624, y, 284, 44, 15, White, Mono, Right);
            Rect(p, 32, y + 52, 876, 1, Line);
            y += 60;
        }
        Button(p, "試合結果へ", 32, controlsY, 202, 51, Results);
        Button(p, "前へ", 469, controlsY, 117, 51, () => UsageReport(page - 1)).Disabled = page == 0;
        Text(p, $"{page + 1} / {total}", 591, controlsY, 175, 51, 16, White, Mono, Center);
        Button(p, "次へ", 773, controlsY, 117, 51, () => UsageReport(page + 1)).Disabled = page + 1 >= total;
    }

    private void PolicyHistory(int index = 0)
    {
        int pageCount = (game.Inputs.Count + 7) / 8;
        int controlsY = 132 + Math.Min(8, game.Inputs.Count) * 62;
        var p = Modal("方針の履歴", "各時刻の確定結果です。スキップや接続失敗のときは直前の方針を採用します。", 922, controlsY + 81);
        int pagesPerTeam = (Draft.Teams.Length + 1) / 2;
        int total = pageCount * pagesPerTeam;
        int startTeam = (index % pagesPerTeam) * 2;
        int y = 115;
        foreach (var batch in game.Inputs.Skip(index / pagesPerTeam * 8).Take(8))
        {
            Text(p, $"T{batch.AtTick} → {batch.ApplyTick}", 32, y, 174, 54, 15, Mint, Mono);
            int x = 210;
            foreach (var c in batch.Choices.Skip(startTeam).Take(2))
            {
                Text(p, $"{Short(c.TeamId, 10)}    {Policy(c.Applied)}", x, y, 332, 27, 16, White, Bold);
                var call = game.ModelCalls.FirstOrDefault(u => u.Tick == batch.AtTick && u.TeamId == c.TeamId);
                Text(p, $"{Origin(call?.Provider ?? c.Source)}    /    {Policy(c.Choice)}    /    {Resolution(call?.Reason ?? c.Reason)}",
                    x, y + 26, 336, 26, 14, c.Reason is "ok" or "keep" ? Muted : Gold);
                x += 345;
            }
            Rect(p, 32, y + 57, 859, 1, Line);
            y += 62;
        }
        Button(p, "試合結果へ", 32, controlsY, 202, 51, Results);
        Button(p, "前へ", 469, controlsY, 117, 51, () => PolicyHistory(index - 1)).Disabled = index == 0;
        Text(p, $"{index + 1} / {total}", 591, controlsY, 175, 51, 16, White, Mono, Center);
        Button(p, "次へ", 773, controlsY, 117, 51, () => PolicyHistory(index + 1)).Disabled = index + 1 >= total;
    }
}
