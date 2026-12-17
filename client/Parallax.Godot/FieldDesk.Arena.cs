using Godot;
using Parallax.Core;
using Parallax.Core.Fields;
using static Parallax.Client.Ui;
using static Godot.HorizontalAlignment;

namespace Parallax.Client;

// Render only the same receipts and equipment that were projected for the board.
internal partial class FieldDesk
{
    private Control arenaPane = null!;
    private Button arenaToggle = null!, arenaStandings = null!, arenaRules = null!;
    private Label arenaRound = null!, arenaNext = null!, arenaHp = null!, arenaEnergy = null!;
    private Label arenaHand = null!, arenaResult = null!, arenaChange = null!, arenaChoice = null!;
    private Label arenaKOs = null!, arenaFalls = null!, arenaPoints = null!, arenaTactic = null!, arenaCharm = null!;
    private ColorRect hpBar = null!, energyBar = null!, roundBar = null!, cardEdge = null!;
    private readonly Label[] arenaCards = new Label[5];
    private readonly List<Button> arenaRows = [];
    private Button? arenaPageNext;
    private bool showArena;
    private static readonly Color Aqua = new("78dae9");

    private static Color CardColor(int card) => card switch
    {
        1 => Gold, 2 => Aqua, 3 => new("bcdd66"), 4 => new("ffadb9"), _ => Muted
    };
    private static string CardName(int card) => card switch
    {
        1 => "光", 2 => "波", 3 => "葉", 4 => "回復", _ => "—"
    };
    private static string ArenaOutcome(string outcome) => outcome switch
    {
        "ready" => "判定待ち", "win" => "相性有利", "lose" => "相性不利", "draw" => "同じ札",
        "recover" => "回復", "play" => "札を使用", "ko" => "KO   +3 点", "double" => "同時 KO   +3 点",
        "down" => "一時離脱", "bye" => "休み", "return" => "復帰", _ => "待機"
    };
    private static string ArenaReason(string code) => code switch
    {
        "first" => "先頭の札を使用", "cycle" => "札順に従って選択", "empty" => "EN 不足のため回復",
        "save" => "EN を温存するため回復", "heal" => "HP が 35% 以下のため回復",
        "cheap" => "今の EN で使える札を選択", "change" => "前と違う札を選択",
        "full" => "満充電で消費の大きい札を選択", "reset" => "HP と EN が全快",
        _ => "この手は待機"
    };

    private void BuildArenaPanel()
    {
        showArena = true;
        arenaToggle = Button(side, "通知・履歴", 188, 16, 152, 41, () =>
        {
            if (view.Units.First(u => u.Id == selected).Arena == null) { ArenaStandings(); return; }
            showArena = !showArena;
            RefreshMatch();
        }, 15);
        arenaPane = Card(side, 18, 213, 324, 552, Surface);
        var panel = arenaPane;
        arenaRound = Text(panel, "", 3, 0, 171, 36, 18, White, Bold);
        arenaNext = Text(panel, "", 174, 0, 146, 36, 14, Muted, Normal, Right);
        Rect(panel, 3, 41, 316, 3, Line);
        roundBar = Rect(panel, 3, 41, 0, 3, Gold);
        void Meter(int y, string name, Color color, out Label label, out ColorRect bar)
        {
            Text(panel, name, 3, y, 36, 32, 16, color, Bold);
            Rect(panel, 42, y + 11, 174, 10, Line);
            bar = Rect(panel, 42, y + 11, 174, 10, color);
            label = Text(panel, "", 215, y, 105, 32, 16, White, Mono, Right);
        }
        Meter(57, "HP", Mint, out arenaHp, out hpBar);
        Meter(93, "EN", Aqua, out arenaEnergy, out energyBar);
        var item = Card(panel, 3, 137, 316, 108, Ink, Line, 7);
        cardEdge = Rect(item, 1, 11, 4, 86, Gold);
        arenaHand = Text(item, "", 8, 10, 80, 56, 32, Gold, Bold, Center);
        arenaResult = Text(item, "", 91, 6, 222, 34, 18, White, Bold);
        arenaChange = Text(item, "", 91, 36, 220, 31, 15, Muted);
        arenaChoice = Text(item, "", 13, 68, 292, 32, 15, Mint, Normal, Center);
        Label ValueAt(int x, string name)
        {
            Text(panel, name, x, 257, 102, 25, 14, Muted, Normal, Center);
            return Text(panel, "", x, 280, 102, 39, 22, White, Bold, Center);
        }
        arenaKOs = ValueAt(3, "KO");
        arenaFalls = ValueAt(110, "離脱");
        arenaPoints = ValueAt(217, "模擬戦点");
        Tint(arenaPoints, Gold);
        Rect(panel, 3, 328, 316, 1, Line);
        arenaTactic = Text(panel, "", 3, 337, 316, 34, 16, White, Bold);
        for (int i = 0; i < arenaCards.Length; i++)
        {
            var tile = Card(panel, 3 + i * 64, 380, 59, 47, Tile, Line, 6);
            arenaCards[i] = Text(tile, "", 0, 0, 59, 47, 20, White, Bold, Center);
        }
        arenaCharm = Text(panel, "", 3, 436, 316, 53, 14, Muted);
        arenaStandings = Button(panel, "戦績表", 3, 500, 150, 46, ArenaStandings, 16, true);
        arenaRules = Button(panel, "ルール", 164, 500, 155, 46, ArenaRules, 16);
    }

    private void ShowReceipt(SurveyUnit unit, GearNode gear)
    {
        var state = unit.Arena;
        arenaToggle.Visible = state != null || view.Units.Any(u => u.Arena != null);
        arenaPane.Visible = state != null && showArena;
        arenaToggle.Text = state == null ? "戦績表" : showArena ? "通知・履歴" : "模擬戦";
        if (state == null || !showArena || ArenaGear.Profile(gear) is not { } p) return;
        int period = ArenaReferee.Period;
        arenaRound.Text = $"模擬戦    R {view.Tick / period:00}";
        arenaNext.Text = view.Result == null ? $"次の判定まで  {(period - view.Tick % period) * .1:0.0} 秒" : "試合終了";
        roundBar.Size = new(view.Result == null ? 316f * (view.Tick % period) / period : 316, 3);
        arenaHp.Text = $"{state.Hp} / {p.MaxHp}";
        arenaEnergy.Text = $"{state.Energy} / {p.MaxEnergy}";
        hpBar.Size = new(174f * state.Hp / p.MaxHp, 10);
        hpBar.Color = state.Hp * 3 <= p.MaxHp ? Red : Mint;
        energyBar.Size = new(174f * state.Energy / p.MaxEnergy, 10);
        arenaHand.Text = CardName(state.LastCard);
        Tint(arenaHand, cardEdge.Color = CardColor(state.LastCard));
        arenaResult.Text = ArenaOutcome(state.Outcome);
        Tint(arenaResult, state.Hp == 0 ? Red : state.Outcome == "ko" ? Gold : White);
        arenaChange.Text = state.Outcome == "ready" ? "3 秒ごとに同時判定" :
            $"HP {state.Change:+#;-#;±0}     " + (state.Hp == 0 ? "次の回に復帰" : state.LastCard == 4 ? "EN 全快" :
                state.LastCard > 0 ? $"消費 {ArenaDecision.Cost(state.LastCard)} EN" : "");
        arenaChoice.Text = state.Outcome == "ready" ? "光は葉に、葉は波に、波は光に有利" : ArenaReason(state.Choice);
        arenaKOs.Text = state.Knockouts.ToString();
        arenaFalls.Text = state.Falls.ToString();
        arenaPoints.Text = state.Points.ToString();
        var terminal = gear.At("arena")!;
        var deck = terminal.At("deck");
        arenaTactic.Text = $"{ArenaGear.Name(terminal.Part)}    /    {p.Tactic}";
        for (int i = 0; i < arenaCards.Length; i++)
        {
            var symbol = p.Cycle[i];
            arenaCards[i].Text = symbol.ToString();
            Tint(arenaCards[i], CardColor(symbol == '光' ? 1 : symbol == '波' ? 2 : 3));
        }
        arenaCharm.Text = deck?.At("charm") is { } charm ?
            $"チャーム　{ArenaGear.Name(charm.Part)}\n{ArenaGear.Description(charm.Part)}" :
            $"チャームなし\n強さ {p.Power}　  守り {p.Guard}　  充電 {p.Regen}";
    }

    private void ArenaRules()
    {
        Pause();
        var p = Modal("模擬戦のルール", "競技用の分身が札で対戦します。移動と公開課題はそのまま続きます。", 796, 564);
        string[] facts =
        [
            "端末を付けた駒が参加。3 秒ごとに各自の札を決め、一斉に判定します。",
            "光は葉に、葉は波に、波は光に有利。同じ札でも互いの HP が減ります。",
            "札は EN を消費します。光は 4、波は 3、葉は 2。使った後に少し充電します。",
            "EN が足りないと回復します。EN は全快。HP は回復量と相手の札で増減します。",
            "相手の HP を 0 にすると 3 点。同時 KO なら両方に加点します。",
            "離脱した分身は次の回を休み、全快で復帰。相手のいない回は得点なしです。",
            "公開課題と模擬戦の合計点で勝敗が決まります。"
        ];
        for (int i = 0; i < facts.Length; i++)
        {
            Text(p, $"{i + 1:00}", 31, 114 + 49 * i, 46, 42, 16, Gold, Mono);
            Text(p, facts[i], 81, 114 + 49 * i, 690, 42, 16, White);
        }
        Button(p, "観戦に戻る", 545, 478, 218, 51, CloseDialog, 16, true);
    }

    private void ArenaStandings()
    {
        Pause();
        var entries = view.Units.Where(u => u.Arena != null)
            .OrderByDescending(u => u.Arena!.Points).ThenBy(u => u.Arena!.Falls)
            .ThenBy(u => u.Id, StringComparer.Ordinal).ToArray();
        const int rows = 9;
        int pages = (entries.Length + rows - 1) / rows;
        var p = Modal($"模擬戦績     R {view.Tick / ArenaReferee.Period:00}",
            $"現在の視点で見える {entries.Length} 体。左の名前を選ぶと、カメラがその駒を追います。", 968, 748);
        (string Label, int X, int Width)[] columns =
        [
            ("駒", 29, 133), ("陣営", 164, 94), ("HP", 257, 85), ("EN", 342, 71), ("手", 422, 74),
            ("判定", 492, 162), ("KO", 650, 80), ("離脱", 731, 83), ("模擬戦点", 815, 123)
        ];
        foreach (var col in columns) Text(p, col.Label, col.X, 106, col.Width, 39, 15, Muted, Bold, Center);
        var list = Add(p, new Control(), 0, 153, 966, 466);
        int index = 0;
        var pageLabel = Text(p, "", 725, 655, 126, 48, 16, White, Mono, Center);
        Button prev = null!;
        prev = Button(p, "‹", 649, 656, 74, 46, () => Display(index - 1), 21);
        arenaPageNext = Button(p, "›", 857, 656, 74, 46, () => Display(index + 1), 21);
        void Display(int page)
        {
            index = page;
            prev.Disabled = index == 0;
            arenaPageNext!.Disabled = index + 1 >= pages;
            pageLabel.Text = $"{page + 1} / {pages}";
            Clear(list);
            arenaRows.Clear();
            foreach (var u in entries.Skip(index * rows).Take(rows))
            {
                int y = arenaRows.Count * 51;
                var state = u.Arena!;
                if (arenaRows.Count % 2 == 0) Card(list, 24, y, 921, 48, Ink);
                var focus = Button(list, Short(u.Id, 9), 29, y + 3, 133, 42, () =>
                {
                    CloseDialog();
                    showArena = true;
                    Select(u.Id);
                    board.Visit(true);
                }, 16, u.Id == selected, tooltip: u.Id);
                arenaRows.Add(focus);
                string[] values = [Short(u.Team, 5), state.Hp.ToString(), state.Energy.ToString(), CardName(state.LastCard),
                    ArenaOutcome(state.Outcome), state.Knockouts.ToString(), state.Falls.ToString(), state.Points.ToString()];
                for (int j = 0; j < values.Length; j++)
                {
                    var col = columns[j + 1];
                    var color = j switch { 1 when state.Hp == 0 => Red, 3 => CardColor(state.LastCard), 7 => Gold, _ => White };
                    Text(list, values[j], col.X, y, col.Width, 48, 16, color, j is 3 or 7 ? Bold : Normal, Center);
                }
            }
        }
        Display(0);
        Text(p, "KO 1 回につき 3 点。公開課題の得点は含みません。", 30, 654, 602, 50, 16, Mint);
    }

    private string Standing(SurveyTeam team)
    {
        string rank = perspective == Perspective.All ? $"{view.Teams.Count(t => t.Score > team.Score) + 1}     " : "";
        string name = $"{rank}{Short(team.Id, 9)}    {team.Score} 点";
        if (perspective == Perspective.Unit || !view.Units.Any(u => u.Arena != null))
            return $"{name}    {Policy(team.Policy)}";
        int arena = view.Units.Where(u => u.Team == team.Id).Sum(u => u.Arena?.Points ?? 0);
        return $"{name}    課題 {team.Score - arena}   模擬戦 {arena}";
    }
}
