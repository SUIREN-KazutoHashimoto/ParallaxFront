using Parallax.Adapters;
using Parallax.App.Fields;
using Parallax.Core.Fields;
using static Parallax.Core.Fields.ArenaDecision;

namespace Parallax.Tests;

public sealed class ArenaRulesTests
{
    private static ArenaProfile Profile(int technique = 1, string cycle = "光波葉光波") =>
        new(80, 10, 13, 1, 1, 9, cycle, "test", 0, 0, technique, 0);

    [Theory]
    [InlineData(0, "1111111111")]
    [InlineData(1, "1231212312")]
    [InlineData(2, "2132121321")]
    [InlineData(3, "1322113221")]
    [InlineData(4, "1122331122")]
    [InlineData(9, "1231213212")]
    public void DeckRoutinesAreReproducible(int routine, string sequence)
    {
        var profile = Profile(routine);
        var full = ArenaState.Start(profile);
        Assert.Equal(sequence, string.Concat(Enumerable.Range(0, sequence.Length)
            .Select(i => Choose(profile, full with { Plays = i }))));
    }

    [Fact]
    public void DecisionsExposeOnlyPrivateValueObjects()
    {
        var args = typeof(ArenaDecision).GetMethod(nameof(Explain))!.GetParameters();
        Assert.Equal([typeof(ArenaProfile), typeof(ArenaState)], args.Select(a => a.ParameterType));
        foreach (var type in new[] { typeof(ArenaProfile), typeof(ArenaState) })
            Assert.All(type.GetProperties(), p => Assert.True(p.PropertyType == typeof(int) || p.PropertyType == typeof(string)));
        Assert.DoesNotContain(typeof(ArenaDecision).GetFields(), f => !f.IsLiteral);
    }

    [Fact]
    public void ResourceAwareRoutinesReturnReasonsFromTheSameChoice()
    {
        var state = new ArenaState(28, 2, 2, Wave);
        Assert.Equal((Leaf, "cycle"), Explain(Profile(), state));
        Assert.Equal((Recover, "save"), Explain(Profile(5), state));
        Assert.Equal((Recover, "heal"), Explain(Profile(6), state));
        Assert.Equal((Leaf, "cycle"), Explain(Profile(6), state with { Hp = 29 }));
        Assert.Equal((Leaf, "cycle"), Explain(Profile(6), state with { LastCard = Recover }));
        Assert.Equal((Leaf, "cheap"), Explain(Profile(7), state with { Plays = 0 }));
        Assert.Equal((Light, "change"), Explain(Profile(8), state with { Energy = 7, LastCard = Leaf }));
        Assert.Equal((Light, "full"), Explain(Profile(10), state with { Energy = 10 }));
        Assert.Equal((Recover, "empty"), Explain(Profile(1), state with { Plays = 0 }));
        Assert.Equal((Idle, "reset"), Explain(Profile(6), state with { Hp = 0 }));
    }

    private static ArenaPlay Play(int card, int hp = 80)
    {
        var profile = Profile();
        var state = new ArenaState(hp, card == Recover ? 1 : 10, card - 1);
        var play = ArenaPlay.Submit(profile, state);
        Assert.Equal(card, play.Card);
        return play;
    }

    [Theory]
    [InlineData(Light, Leaf, 75, 57, 7, 9)]
    [InlineData(Wave, Light, 72, 59, 8, 7)]
    [InlineData(Leaf, Wave, 74, 60, 9, 8)]
    [InlineData(Wave, Wave, 67, 67, 8, 8)]
    [InlineData(Recover, Light, 74, 80, 10, 7)]
    [InlineData(Recover, Recover, 80, 80, 10, 10)]
    public void TheRefereeUsesBothPreRoundBalances(int a, int b, int leftHp, int rightHp, int leftEn, int rightEn)
    {
        var (left, right) = ArenaReferee.Resolve(Play(a), Play(b));
        Assert.Equal((leftHp, rightHp), (left.Hp, right.Hp));
        Assert.Equal((leftEn, rightEn), (left.Energy, right.Energy));
        Assert.Equal((right, left), ArenaReferee.Resolve(Play(b), Play(a)));
    }

    [Fact]
    public void MutualKoCreditsBothThenRestoresBothExactlyOnce()
    {
        var play = Play(Leaf, 1);
        var (left, right) = ArenaReferee.Resolve(play, play);
        Assert.Equal(left, right);
        Assert.Equal(("double", 0, 1, 1, 3), (left.Outcome, left.Hp, left.Knockouts, left.Falls, left.Points));
        var next = ArenaPlay.Submit(play.Profile, left);
        var (x, y) = ArenaReferee.Resolve(next, next);
        Assert.Equal(x, y);
        Assert.Equal(("return", 80, 10, 3), (x.Outcome, x.Hp, x.Energy, x.Points));
        Assert.Equal(ArenaReferee.Wait(next), x);
        var bye = ArenaReferee.Resolve(play, next).Left;
        Assert.Equal(("bye", 1, play.Own.Plays, 0), (bye.Outcome, bye.Hp, bye.Plays, bye.Points));
    }

    [Theory]
    [InlineData(1, 0, 0, 4)]
    [InlineData(2, 1, 0, 4)]
    [InlineData(3, 2, 0, 4)]
    [InlineData(4, 0, Light, 5)]
    [InlineData(5, 1, Light, 2)]
    [InlineData(6, 0, 0, 5)]
    [InlineData(7, 0, 0, 4)]
    [InlineData(8, 0, Recover, 5)]
    [InlineData(9, 2, 0, 5)]
    [InlineData(10, 0, 0, 4)]
    public void CharmChangesOnlyItsListedBonus(int charm, int plays, int last, int expected)
    {
        var p = Profile();
        var own = new ArenaState(charm == 7 ? 40 : 80, 10, plays, last);
        var plain = ArenaPlay.Submit(p, own);
        var enhanced = ArenaPlay.Submit(p with { Charm = charm }, own);
        var opponent = Play(plain.Card);
        var baseline = ArenaReferee.Resolve(plain, opponent);
        var modified = ArenaReferee.Resolve(enhanced, opponent);
        Assert.Equal(baseline.Left, modified.Left);
        Assert.Equal(expected, baseline.Right.Hp - modified.Right.Hp);
    }

    [Fact]
    public void EveryRecommendedPairCanFinishOneHourWithoutDriftOrInvalidBalances()
    {
        var profiles = Enumerable.Range(0, 10).SelectMany(i => Enumerable.Range(0, 10)
            .Select(j => ArenaGear.Profile(CargoGear.Preset(ArenaGear.Preset(FieldGear.Default, i), j))!)).ToArray();
        for (int i = 0; i < profiles.Length; i++)
        {
            var a = profiles[i];
            var b = profiles[(37 * i + 19) % profiles.Length];
            var x = ArenaState.Start(a);
            var y = ArenaState.Start(b);
            for (int k = 0; k < 1200; k++)
            {
                var p = ArenaPlay.Submit(a, x);
                var q = ArenaPlay.Submit(b, y);
                if (Cost(p.Card) > x.Energy || Cost(q.Card) > y.Energy)
                    Assert.Fail("Insufficient EN for the submitted card.");
                (x, y) = ArenaReferee.Resolve(p, q);
                if (x.Hp < 0 || x.Hp > a.MaxHp || x.Energy < 0 || x.Energy > a.MaxEnergy ||
                    y.Hp < 0 || y.Hp > b.MaxHp || y.Energy < 0 || y.Energy > b.MaxEnergy)
                    Assert.Fail("Resource bounds exceeded.");
            }
            Assert.Equal((x.Knockouts, y.Knockouts), (y.Falls, x.Falls));
            Assert.Equal((3 * x.Knockouts, 3 * y.Knockouts), (x.Points, y.Points));
            Assert.True(x.Points + y.Points > 0);
        }
    }

    [Theory]
    [InlineData(1, 1, 1, 1)]
    [InlineData(1, 2, 2, 1)]
    [InlineData(4, 4, 4, 0)]
    [InlineData(8, 1, 1, 6)]
    public void MultiTeamRoundsUseEverySeatExactlyOnceRegardlessOfInputOrder(int a, int b, int c, int byes)
    {
        int[] counts = [a, b, c];
        string[] ids = ["A", "B", "C"];
        var kit = ArenaGear.Preset(new("rig", []), 0);
        var map = FieldGenerator.Empty(12, 12);
        var teams = map.Teams.Add(map.Teams[1] with { Id = "C", Name = "C" });
        var roster = counts.SelectMany((size, t) => Enumerable.Range(0, size)
            .Select(i => new FieldUnit(ids[t] + i, ids[t], "rover", new(i, 1, t), true, 0, Equipment: kit))).ToArray();
        var scenario = map with
        {
            Teams = teams, Roster = [.. roster], TimeLimitSeconds = 9,
            ScoreRule = new(1, 2, 100, "share"), Tasks = [new("Finish", "collect", "ground", 11, 11, 90)]
        };
        FieldValidator.Validate(scenario);
        var reversed = scenario with { Teams = [.. scenario.Teams.Reverse()], Roster = [.. roster.Reverse()] };
        var first = SurveyBoard.Initial(scenario);
        var other = SurveyBoard.Initial(reversed);
        var idle = new HashSet<string>();
        for (int tick = 1; tick <= 90; tick++)
        {
            first = SurveyBoard.Step(scenario, first.State);
            other = SurveyBoard.Step(reversed, other.State);
            if (tick % 30 != 0) continue;
            Assert.Equal(JsonData.Text(first), JsonData.Text(other));
            var events = first.Events.Where(e => e.Reason.StartsWith("arena-", StringComparison.Ordinal)).ToArray();
            Assert.Equal(roster.Length, events.Length);
            Assert.Equal(roster.Length, events.Select(e => e.UnitId).Distinct().Count());
            Assert.Equal(byes, events.Count(e => e.Reason == "arena-bye"));
            foreach (var e in events.Where(e => e.Reason == "arena-bye")) idle.Add(e.UnitId!);
        }
        if (a == b && b == c && byes == 1) Assert.Equal(3, idle.Count);
    }
}
