using Godot;
using Parallax.Adapters.Planning;
using Parallax.Core.Operations;
using static Parallax.Client.Ui;
using ValidationError = Parallax.App.ValidationError;

namespace Parallax.Client;

internal partial class OperationDesk
{
    // The live session belongs to exactly one match. Neither the scenario nor a replay can turn it on.
    private PlannerSetup configured = new([], [], []);
    private OperationPlanner? planner, candidate;
    private bool liveOpenAiPhases;
    private Task<Operation>? request;
    private CancellationTokenSource? cancellation;

    private int ClipAtDecision(int tick) => planner?.Clip(Game, tick) ?? tick;
    private bool DecisionDue => planner?.Due(Game) == true;
    private void NotifyDecision() => Notify("判断時刻で停止しました。再生すると方針を問い合わせます。");

    private void ConfigurePlanner()
    {
        if (audience != -1 || !view.V2 || modal != null || editor != null) return;
        var p = Dialog("LLM 接続設定", 1220, 820);
        PlannerDialog.Mount(p, [("A", "攻撃側"), ("B", "防衛側")], Game.Scenario.Seconds, configured, true,
            setup =>
            {
                resume = false;
                CloseModal();
                Prepare(setup);
            }, CloseModal, lockCredentials: liveOpenAiPhases && ClipAtDecision(int.MaxValue) != int.MaxValue,
            keyBusy: value => busy = value);
    }

    private void Prepare(PlannerSetup setup)
    {
        // The draft survives a placement failure. It must not change the running session's key lock.
        configured = setup;
        try
        {
            candidate = new OperationPlanner(setup.Routes, setup.PhaseTimesSeconds, setup.MaxCalls, setup.MaxOutputTokens);
        }
        catch (ValidationError)
        {
            PlacementError("設定を確認してください。");
            return;
        }
        var token = Progress(true);
        request = candidate.StartAsync(Game.Scenario, token);
    }

    private void Decide()
    {
        var token = Progress(false);
        request = Advance(planner!, Game, token);

        static async Task<Operation> Advance(OperationPlanner session, Operation match, CancellationToken token)
        {
            await session.DecideAsync(match, token);
            return match;
        }
    }

    private CancellationToken Progress(bool placement)
    {
        var p = Dialog(placement ? "新しい試合の準備" : "作戦方針の確認", 662, 246, false);
        busy = true;
        cancellation = new CancellationTokenSource();
        Text(p, placement ? "配置が確定するまで、現在の試合は保持されます。" :
            $"作戦時刻  {Elapsed(view.Tick)}    判断が揃うまで一時停止します。",
            24, 92, 614, 44, 17, Frost);
        KeyButton(p, placement ? "準備を中止" : "中止して自動判断を解除", 377, 169, 261, 46, CancelRequest, "Esc");
        return cancellation.Token;
    }

    private void CancelRequest()
    {
        if (request is { IsCompleted: false }) cancellation?.Cancel();
    }

    // Poll on the Godot thread. Only a fully validated placement can replace the previous operation.
    private void PollPlan()
    {
        if (request is not { IsCompleted: true } completed) return;
        request = null;
        cancellation?.Dispose();
        cancellation = null;
        busy = false;
        bool play = resume;
        resume = false;
        CloseModal();
        var session = candidate;
        candidate = null;
        Operation result;
        try { result = completed.GetAwaiter().GetResult(); }
        catch (Exception error)
        {
            if (session != null)
            {
                var usage = session.Usage;
                string reason = error switch
                {
                    ValidationError { Code: "CALL_LIMIT" } => "初期配置に必要な問い合わせ回数が上限を超えています。",
                    ValidationError { Code: "SCHEDULE" } => "判断時刻を試合時間内に設定してください。",
                    _ => ReasonLabel(usage.LastOrDefault()?.Reason)
                };
                if (session.Calls > 0)
                    reason += $"    /    送信  {session.Calls} 回    入力  {usage.Sum(u => (long)u.InputTokens):N0}    出力  {usage.Sum(u => (long)u.OutputTokens):N0}";
                session.Dispose();
                if (error is OperationCanceledException) Notify("新しい試合の準備を中止しました。");
                else PlacementError(reason);
            }
            else
            {
                StopPlanner();
                Notify("自動判断を解除しました。現在の方針を維持します。");
            }
            return;
        }
        if (session != null)
        {
            Start(result, false);
            planner = session;
            liveOpenAiPhases = configured.Routes.Any(r => r.Provider == "openai" && r.Purpose == "phase");
            RefreshHud();
            Stage.Overview();
            Notify("初期配置を確定しました。再生で試合を始めます。");
            return;
        }
        Running = play;
        if (audience == 2) return;
        bool failed = VisiblePlans().Any(p => p.Tick == view.Tick && p.Reason != "ok");
        Notify(failed ? "問い合わせに失敗した陣営は方針を維持します。履歴は「方針」へ。" :
            "作戦時刻に到達しました。判断履歴は「方針」から確認できます。");
    }

    private void PlacementError(string message)
    {
        var p = Dialog("初期配置を確定できませんでした", 708, 290);
        Text(p, message, 24, 82, 660, 42, 18, Coral, Bold);
        Text(p, "現在の試合を保持しています。再試行すると新たに利用料が発生する場合があります。",
            24, 133, 660, 44, 15, Dim);
        KeyButton(p, "現在の試合へ", 24, 211, 194, 46, CloseModal);
        KeyButton(p, "手動で編成", 257, 211, 194, 46, () => { CloseModal(); Edit(); });
        KeyButton(p, "再設定", 490, 211, 194, 46, () => { CloseModal(); ConfigurePlanner(); }, active: true);
    }

    private static string ReasonLabel(string? reason) => reason switch
    {
        "ok" => "採用", "timeout" => "時間切れ", "disconnected" => "接続失敗",
        "key" => "API キー未設定", "auth" => "認証失敗", "limit" => "回数上限",
        "rate" => "利用制限", "refusal" => "応答拒否", "http" => "通信エラー",
        "stale" => "期限切れ", "cancelled" => "中止", _ => "無効な応答"
    };

    private void StopPlanner()
    {
        planner?.Dispose();
        planner = null;
        liveOpenAiPhases = false;
    }

    public override void _ExitTree()
    {
        CancelRequest();
        candidate?.Dispose();
        StopPlanner();
        cancellation?.Dispose();
        if (request != null)
            _ = request.ContinueWith(t => { _ = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
    }
}
