using Parallax.Adapters;
using Parallax.Adapters.Fields;
using Parallax.App;
using Parallax.App.Fields;
using Parallax.Core;
using Parallax.Core.Fields;

namespace Parallax.Tests;

public sealed class CargoTests
{
    private static FieldContent Arena(Sandbox box) => new FieldLibrary(Sandbox.Input("content"), box.At("home")).BuiltIn("arena");

    [Fact]
    public void EveryCarryItemIsReachableAndBothRecommendedSetsComposeInEitherOrder()
    {
        var gear = FieldGear.Swap(FieldGear.Default, "trim", "stripe");
        Assert.Null(CargoGear.Profile(gear));
        var parts = new HashSet<string>();
        for (int i = 0; i < 10; i++)
        {
            var carry = CargoGear.Preset(gear, i);
            Assert.Null(ArenaGear.Profile(carry));
            var pack = carry.At("pack")!;
            Assert.Equal(3, pack.Children.Length);
            foreach (var node in pack.Children.Add(pack))
            {
                Assert.True(parts.Add(node.Part));
                Assert.NotEmpty(CargoGear.Name(node.Part));
                Assert.NotEmpty(CargoGear.Description(node.Part));
            }
            for (int j = 0; j < 10; j++)
            {
                var console = ArenaGear.Preset(gear, j);
                var both = CargoGear.Preset(console, i);
                Assert.Equal(JsonData.Text(both), JsonData.Text(ArenaGear.Preset(carry, j)));
                Assert.Equal(JsonData.Text(console), JsonData.Text(FieldGear.Swap(both, "pack", "none")));
                Assert.Equal(FieldGear.Cost(console) + FieldGear.Cost(pack), FieldGear.Cost(both));
                var avatar = ArenaGear.Profile(console)!;
                var extra = CargoGear.Profile(carry)!;
                Assert.Equal(avatar with
                {
                    MaxHp = avatar.MaxHp + extra.Hp, MaxEnergy = avatar.MaxEnergy + extra.Energy,
                    Guard = avatar.Guard + extra.Guard, Healing = avatar.Healing + extra.Healing
                }, ArenaGear.Profile(both));
            }
        }
        Assert.Equal(40, parts.Count);
        Assert.Equal(CargoGear.Parts.Select(p => p.Id).Order(), parts.Order());
    }

    [Fact]
    public void ACarryItemCannotReplaceAConsoleOrOpenANoticeChannel()
    {
        GearNode empty = new("rig", []);
        var gear = CargoGear.Preset(empty, 0);
        var unit = new FieldUnit("A1", "A", "rover", new(1, 1, 1), false, 0, Equipment: gear);
        Assert.Equal(new CargoProfile(1, 6, 1, 1, 2, 1, 0, 1), CargoGear.Profile(gear));
        Assert.Equal(9, FieldGear.Cost(gear));
        Assert.Null(FieldGear.DeliveryDelay(unit, "collect"));
        Assert.Null(FieldGear.DeliveryDelay(unit, "bonus"));
        Assert.False(FieldGear.HasChart(unit));
        Assert.Throws<ArgumentException>(() => FieldGear.Swap(empty, "pack/cover", "cover-01"));
        Assert.Throws<ArgumentException>(() => FieldGear.Swap(gear, "pack", "arena-04"));
        Assert.Throws<ArgumentException>(() => FieldGear.Swap(gear, "pack/supply", "radio"));
        var swapped = FieldGear.Swap(gear, "pack", "pack-02");
        Assert.Equal(gear.At("pack")!.Children.ToArray(), swapped.At("pack")!.Children.ToArray());
        Assert.Equal(12, FieldGear.Cost(swapped));
        Assert.Equal(0, FieldGear.Cost(FieldGear.Swap(swapped, "pack", "none")));
    }

    [Fact]
    public void EveryCoverChangesOnlyCostAndAppearance()
    {
        var rig = ArenaGear.Preset(CargoGear.Preset(FieldGear.Default, 4), 0);
        var original = ArenaGear.Profile(rig);
        var bare = FieldGear.Swap(rig, "pack/cover", "none");
        foreach (var item in CargoGear.Parts.Where(s => s.Slot == "cover"))
        {
            var changed = FieldGear.Swap(rig, "pack/cover", item.Id);
            Assert.Equal(original, ArenaGear.Profile(changed));
            Assert.Equal(FieldGear.Cost(bare) + item.Price, FieldGear.Cost(changed));
        }
    }

    [Fact]
    public void AllNewPartsAreMountedOnTheExampleCourseAndBothBudgetsIncludeEveryDescendant()
    {
        using var box = new Sandbox();
        var grid = Arena(box).Draft;
        static IEnumerable<string> Tree(GearNode node) => node.Children.SelectMany(Tree).Prepend(node.Part);
        var ids = grid.Roster.SelectMany(u => Tree(FieldGear.Loadout(u))).ToHashSet(StringComparer.Ordinal);
        Assert.All(ArenaGear.Parts.Concat(CargoGear.Parts), s => Assert.Contains(s.Id, ids));
        Assert.Equal([1373, 1365], grid.Teams.Select(t => FieldGear.Spent(grid, t.Id)));
        var t = grid.Teams[0] with { Budget = 1373 };
        var exact = grid with { Teams = grid.Teams.SetItem(0, t) };
        FieldValidator.Validate(exact);
        var shortfall = exact with { Teams = exact.Teams.SetItem(0, t with { Budget = 1372 }) };
        Assert.Equal("BUDGET", Assert.Throws<ValidationError>(() => FieldValidator.Validate(shortfall)).Code);
    }

    [Fact]
    public void ThePublishedBracketNeverEntersAnIndividualOrTeamViewAndRewindsConsistently()
    {
        using var box = new Sandbox();
        var game = new FieldSession(Arena(box));
        game.Finish();
        var replay = game.Replay();
        var all = new Audience(Perspective.All);
        var opponents = new HashSet<int>();
        foreach (int tick in Enumerable.Range(1, 9).Select(i => i * 30))
        {
            replay.Seek(tick);
            var view = replay.Observe(all);
            Assert.Equal(18, view.Opponents.Length);
            for (int i = 0; i < view.Units.Length; i++)
            {
                int j = view.Opponents[i];
                Assert.NotEqual(view.Units[i].Team, view.Units[j].Team);
                Assert.Equal(i, view.Opponents[j]);
            }
            Assert.Empty(replay.Observe(new(Perspective.Unit, "A1")).Opponents);
            Assert.Empty(replay.Observe(new(Perspective.Team, "B")).Opponents);
            Assert.True(opponents.Add(view.Opponents[0]));
            replay.Seek(tick + 29);
            Assert.Equal(view.Opponents.ToArray(), replay.Observe(all).Opponents.ToArray());
        }
        replay.Seek(29);
        Assert.Empty(replay.Observe(all).Opponents);
        replay.Seek(30);
        Assert.Equal(9, replay.Observe(all).Opponents[0]);
    }

    [Fact]
    public void SwappingOneTerminalSetCanChangeTheWinnerWithoutChangingThePublicGrid()
    {
        using var box = new Sandbox();
        var content = Arena(box);
        var first = new FieldSession(content);
        var grid = content.Draft;
        var owner = grid.Roster[0];
        var replacement = owner with { Equipment = ArenaGear.Preset(FieldGear.Loadout(owner), 1) };
        var second = new FieldSession(content.Edit(grid with { Roster = grid.Roster.SetItem(0, replacement) }));
        first.Finish();
        second.Finish();
        Assert.Equal(("A", 577L), (first.Result!.Winner, first.Tick));
        Assert.Equal(("B", 600L), (second.Result!.Winner, second.Tick));
        Assert.Equal([100, 99], first.State.Teams.Select(t => t.Score));
        Assert.Equal([98, 103], second.State.Teams.Select(t => t.Score));
        var replay = second.Replay();
        replay.Seek(first.Tick);
        Assert.Equal(first.State.Units.Select(u => u.Position), replay.State.Units.Select(u => u.Position));
        Assert.Equal(first.State.Collected.ToArray(), replay.State.Collected.ToArray());
    }
}
