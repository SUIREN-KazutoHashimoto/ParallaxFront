using Godot;
using Parallax.Core.Fields;
using static Godot.HorizontalAlignment;
using static Parallax.Client.Ui;

namespace Parallax.Client;

internal partial class FieldDesk
{
    private Panel duel = null!;
    private Label duelRound = null!;
    private readonly Label[] duelPlayers = new Label[2], duelHands = new Label[2], duelOutcomes = new Label[2];
    private readonly ColorRect[] duelBars = new ColorRect[2];

    private void BuildDuel()
    {
        duel = Card(panels, 42, 112, 346, 104, new("0f1715ed"), new("bed2bb87"), 8);
        duel.Visible = false;
        duelRound = Text(duel, "", 149, 14, 49, 27, 14, Muted, Mono, Center);
        Text(duel, "VS", 149, 40, 49, 36, 15, White, Bold, Center);
        for (int i = 0; i < 2; i++)
        {
            int x = 14 + i * 182;
            duelPlayers[i] = Text(duel, "", x, 8, 88, 31, 17, White, Bold);
            duelHands[i] = Text(duel, "", x + 79, 7, 56, 32, 20, White, Bold, Right);
            Rect(duel, x, 48, 135, 6, new("3a4440"));
            duelBars[i] = Rect(duel, x, 48, 135, 6, White);
            duelOutcomes[i] = Text(duel, "", x, 60, 135, 33, 14, Muted, Normal, Center);
        }
    }

    private void RefreshDuel()
    {
        if (setup || !board.ShowTags || view.Opponents.IsEmpty || !showArena)
        {
            ClearDuel();
            return;
        }
        int self = view.Units.IndexOf(view.Units.First(u => u.Id == selected));
        int other = view.Opponents[self];
        if (other < 0) { ClearDuel(); return; }
        duel.Visible = true;
        duelRound.Text = $"R{view.Tick / ArenaReferee.Period:00}";
        for (int i = 0; i < 2; i++)
        {
            int index = i == 0 ? self : other;
            var u = view.Units[index];
            var receipt = u.Arena!;
            int hp = ArenaGear.Profile(view.Equipment[index])!.MaxHp;
            duelPlayers[i].Text = Short(u.Id, 6);
            Color tint = board.DisplayColor(u.Team).Lightened(.39f);
            Tint(duelPlayers[i], tint);
            duelHands[i].Text = CardName(receipt.LastCard);
            Tint(duelHands[i], CardColor(receipt.LastCard));
            duelBars[i].Color = receipt.Hp * 3 > hp ? tint : Red;
            duelBars[i].Size = new(135f * receipt.Hp / hp, 6);
            duelOutcomes[i].Text = receipt.Outcome is "double" or "ko" ? ArenaOutcome(receipt.Outcome)
                : $"HP {receipt.Hp}   {ArenaOutcome(receipt.Outcome)}";
        }
    }

    private void ClearDuel()
    {
        if (!duel.Visible) return;
        duel.Visible = false;
        duelRound.Text = "";
        for (int i = 0; i < 2; i++)
        {
            duelPlayers[i].Text = duelHands[i].Text = duelOutcomes[i].Text = "";
            duelBars[i].Size = new(0, 6);
        }
    }
}

internal partial class FieldBoard
{
    internal Color DisplayColor(string team) => colors.GetValueOrDefault(team, White);
}
