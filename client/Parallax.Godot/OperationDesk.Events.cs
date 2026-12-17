using Godot;
using Parallax.Core.Operations;
using static Parallax.Client.Ui;
using static Godot.HorizontalAlignment;

namespace Parallax.Client;

internal partial class OperationDesk
{
    private int eventFilter;
    private Panel objectPanel = null!;
    private Label objectTitle = null!, objectState = null!;

    private string EventLabel => eventFilter switch
    {
        0 => "地雷設置", 1 => "投擲", 2 => "ミサイル発射", _ => "交戦"
    };

    private void StopObjectFollow()
    {
        Stage.ClearTransient();
        objectPanel.Visible = false;
    }

    private void SeekObject(int filter)
    {
        if (audience != -1 || !view.V2 || seekTo >= 0 || view.Winner >= 0) return;
        StartEventSeek(filter);
    }

    private void StartEventSeek(int filter)
    {
        StopObjectFollow();
        resumeEncounter = playing;
        eventFilter = filter;
        seekEncounter = true;
        seekTo = Game.Scenario.Seconds * 10;
        Running = false;
    }

    // A seek step spans at most 20 ticks, within the projection’s 30-tick history.
    // Only global spectators can follow world objects. Seeking never authorizes a model call.
    private bool FindEvent(int from)
    {
        if (audience != -1) return false;
        int tick, actor;
        int objectId = -1;
        if (eventFilter < 0)
        {
            var hit = Game.View().Events.FirstOrDefault(e => e.Tick > from && e.Kind == "impact");
            if (hit == null) return false;
            tick = hit.Tick;
            actor = hit.Actor;
        }
        else
        {
            string kind = eventFilter switch { 0 => "plant", 1 => "throw", _ => "launch" };
            var e = Game.View().ObjectEvents.FirstOrDefault(x => x.Tick > from && x.Kind == kind);
            if (e.ObjectId <= 0) return false;
            tick = e.Tick;
            actor = e.Actor;
            objectId = e.ObjectId;
        }
        seekEncounter = false;
        seekTo = -1;
        bool run = eventFilter < 0 && resumeEncounter;
        StopObjectFollow();
        Game.Seek(run ? Math.Max(from, tick - (int)(speed * 10)) : tick);
        Running = run;
        Select(actor, true);
        if (objectId > 0)
        {
            bool tracked = Stage.FollowObject(objectId);
            Notify(tracked ? $"{EventLabel}   {Elapsed(tick)}   /   速度を選び、再生してください" :
                $"{EventLabel}   {Elapsed(tick)}   /   ユニットを表示しています");
            CameraLabel();
        }
        return true;
    }

    private void BuildObjectPanel()
    {
        objectPanel = Bar(hud, 18, 103, 413, 94);
        objectTitle = Text(objectPanel, "", 14, 8, 325, 30, 16, Sky, Bold);
        KeyButton(objectPanel, "解除", 341, 9, 60, 30, () => Stage.FollowObject(-1), "物体の追従を終了", 14);
        objectState = Text(objectPanel, "", 14, 43, 385, 40, 14, Frost);
        objectPanel.Visible = false;
    }

    private void RefreshObjectPanel()
    {
        int tracked = Stage.FollowingObject;
        objectPanel.Visible = tracked > 0 && audience == -1;
        if (!objectPanel.Visible) return;
        foreach (ref readonly var item in view.Objects.AsSpan())
        {
            if (item.Id != tracked) continue;
            string state = item.State switch
            {
                "guided" => "誘導中", "lost" => "追跡喪失", "armed" => "作動待機",
                "rest" => "静止", "smoke" => "発煙中", "light" => "照明中", _ => "飛翔中"
            };
            objectTitle.Text = $"{Catalog.FamilyName(item.Family)}   /   #{tracked}    {state}";
            string receipt = item.Received > 0 ? $"受信  {Elapsed(item.Received)}" : "更新情報なし";
            float velocity = MathF.Sqrt(item.Vx * item.Vx + item.Vy * item.Vy + item.Vz * item.Vz);
            objectState.Text = view.V3
                ? $"{velocity:0.0} m/s    高度 {item.Y:0.0} m    {receipt}"
                : $"経過 {(view.Tick - item.SpawnTick) * .1:0.0} 秒     高度 {item.Y:0.0} m     {receipt}";
            return;
        }
        objectTitle.Text = $"物体   /   #{tracked}";
        objectState.Text = "追従を終了します";
    }

    private void Controls()
    {
        var p = Dialog("観戦の操作", 842, view.V3 ? 715 : 665);
        (string key, string action)[] rows =
        [
            ("右ドラッグ   /   I J K L", "カメラを回転"),
            ("W A S D   /   Q E", "移動・下降・上昇。Shift で高速、Ctrl で低速"),
            ("O   /   G   /   F", "俯瞰・地上視点・選択中のユニットを追従"),
            .. view.V3 ? new[] { ("B   /   出撃機のボタン", "陸・空・海の基地を巡回、出撃中の航空機に順次追従") } : [],
            ("Tab   /   Page Up・Down", "部隊一覧・前後のユニットを選択"),
            ("Space   /   ← →   /   Home", "停止・再生、0.1 秒移動、先頭に戻る"),
            ("Z   X   C   /   1   2   4   8", "0.1・0.25・0.5 倍速と通常・倍速再生"),
            ("H   /   F2   /   F11", "パネル表示・描画解像度・全画面"),
            ("地雷設置へ・投擲へ・発射へ", "全体視点で次の該当時刻へ移動し、物体を追従"),
            ("LLM", "現在の編成から新規試合を設定。記録の再生時は通信なし"),
            ("方針", "方針を切り替え、採用結果や問い合わせ履歴を確認"),
            ("Esc", "パネルを閉じる・メニューに戻る")
        ];
        for (int i = 0; i < rows.Length; i++)
        {
            int y = 86 + i * 50;
            Text(p, rows[i].key, 25, y, 278, 47, 16, Sky, Bold);
            Text(p, rows[i].action, 308, y, 511, 47, 16, Frost, Normal, Left);
            Rect(p, 25, y + 47, 792, 1, Edge);
        }
    }
}
