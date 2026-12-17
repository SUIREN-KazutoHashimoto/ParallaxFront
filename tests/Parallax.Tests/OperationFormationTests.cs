using Parallax.Core.Operations;

namespace Parallax.Tests;

public sealed class OperationFormationTests
{
    [Fact]
    public void BothSidesCanDeployTheAdvertisedMixWithSuppliesAndHeadroom()
    {
        var scenario = Formation.Standard();
        Assert.Equal(250_000, scenario.Budget);
        Assert.Equal(1872, scenario.Roster.Length);
        Assert.Equal(4096, scenario.Size);
        Assert.Equal(900, scenario.Seconds);
        Assert.Equal(30, scenario.HoldSeconds);
        int[] counts = [800, 5, 6, 5, 8, 8, 8, 8, 24, 8, 6, 6, 6, 6, 4, 8, 4, 8, 4, 4, 0];
        var parts = Catalog.Parts.ToDictionary(p => p.Id);
        int Price(Mount[] gear) => gear.Sum(m => parts[m.Part].Price * m.Count + Price(m.Children));

        foreach (int team in new[] { 0, 1 })
        {
            var roster = scenario.Roster.Where(u => u.Team == team).ToArray();
            Assert.Equal(counts, Enum.GetValues<Kind>().Select(k => roster.Count(u => u.Kind == k)));
            Assert.True(roster.Sum(u => Catalog.Bodies[(int)u.Kind].Crew) > 800);
            Assert.All(roster.Where(u => u.Kind is Kind.Transport or Kind.Cargo or Kind.Support), u =>
                Assert.True(Catalog.Evaluate(u.Kind, u.Gear).Reserve > 0));
            int cost = Formation.Cost(scenario, team);
            Assert.Equal(roster.Sum(u => Catalog.Bodies[(int)u.Kind].Price + Price(u.Gear)), cost);
            Assert.InRange(cost, 1, 200_000);
            Assert.True(scenario.Budget - cost >= 50_000);
        }

        for (int i = 0; i < 936; i++)
        {
            var a = scenario.Roster[i];
            var b = scenario.Roster[i + 936];
            Assert.Equal(a.Kind, b.Kind);
            Assert.Equal(a.Z, b.Z);
            Assert.Equal(scenario.Size, a.X + b.X);
            Assert.NotSame(a.Gear, b.Gear);
        }
        int exact = Formation.Cost(scenario, 0);
        Formation.Validate(scenario with { Budget = exact });
        Assert.Throws<ArgumentException>(() => Formation.Validate(scenario with { Budget = exact - 1 }));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4096)]
    [InlineData(4097)]
    [InlineData(8192)]
    public void StressPresetEmitsExactlyTheRequestedTotal(int total)
    {
        var s = Formation.Stress(total);
        Assert.Equal(total, s.Roster.Length);
        Assert.Equal(total, s.Roster.Select(u => u.Id).Distinct().Count());
        Assert.Equal((total + 1) / 2, s.Roster.Count(u => u.Team == 0));
        Assert.Equal(total / 2, s.Roster.Count(u => u.Team == 1));
    }

    [Fact]
    public void BulkEditsAreAtomicAndCanReplaceInfantryWithOtherKinds()
    {
        var start = Formation.Stress(6);
        var first = start.Roster[0];
        var other = start.Roster[1];
        Assert.Throws<ArgumentException>(() => Formation.Move(start, [0], other.X - first.X, other.Z - first.Z));
        Assert.Throws<ArgumentException>(() => Formation.Copy(start, [0, 1], 0, 0));
        Assert.Throws<ArgumentException>(() => Formation.Copy(start, [0, 1], 0, 900));
        Assert.Throws<ArgumentException>(() => Formation.Move(start, [1, 9], 5, 5));
        Assert.Throws<ArgumentException>(() => Formation.Add(start, 1, Kind.Sub, int.MaxValue));

        var moved = Formation.Move(start, [1, 0, 0], 7, 7);
        Assert.Equal(first with { X = first.X + 7, Z = first.Z + 7 }, moved.Roster[0]);
        Assert.Equal(first, start.Roster[0]);
        var copied = Formation.Copy(moved, [1, 0], -7, -7);
        Assert.Equal(first.Z, copied.Roster[6].Z);
        Assert.NotEqual(first.Id, copied.Roster[6].Id);
        Assert.NotSame(first.Gear, copied.Roster[6].Gear);
        Assert.Equal(other.Z, copied.Roster[7].Z);
        var added = Formation.Add(copied, 1, Kind.Sub, 2);
        Assert.Equal(Kind.Sub, added.Roster[^1].Kind);
        Assert.True(added.Roster[^1].Z > Formation.Coast);
        Assert.Equal(added.Budget, start.Budget);
        var swap = added with { Roster = [.. added.Roster.Where(e => e.Team == 0 || e.Kind == Kind.Sub)] };
        Formation.Validate(swap);
        Assert.Equal(2, swap.Roster.Count(e => e.Team == 1));
        Assert.Throws<ArgumentException>(() =>
            Formation.Add(start with { Budget = Formation.Cost(start, 1) }, 1, Kind.Infantry));
    }

    [Fact]
    public void InvalidScenariosFailAtTheBoundary()
    {
        var s = Formation.Stress(2);
        var a = s.Roster[0];
        var b = s.Roster[1];
        Scenario[] invalid =
        [
            s with { Roster = null! }, s with { Roster = [null!, b] }, s with { Roster = [a, a] },
            s with { Seed = -1 }, s with { Ruleset = "survey-v1" }, s with { Size = int.MaxValue },
            s with { Budget = 0 }, s with { Seconds = 0 }, s with { HoldSeconds = 3601 },
            s with { Roster = [a with { Team = 1 }, b] }, s with { Roster = [a with { Kind = (Kind)(-1) }, b] },
            s with { Roster = [a with { X = float.NaN }, b] }, s with { Roster = [a with { Z = 3000 }, b] },
            s with { Roster = [a with { X = 4096 }, b] }, s with { Roster = [a with { Id = "../A" }, b] },
            s with { Roster = [a with { Gear = null! }, b] }
        ];
        foreach (var broken in invalid) Assert.Throws<ArgumentException>(() => Formation.Validate(broken));
        Assert.Throws<ArgumentException>(() => Formation.Stress(8193));
    }
}
