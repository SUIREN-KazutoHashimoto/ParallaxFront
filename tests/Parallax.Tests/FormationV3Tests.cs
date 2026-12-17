using Parallax.Core.Operations;

namespace Parallax.Tests;

public sealed class FormationV3Tests
{
    [Theory]
    [InlineData(0)]
    [InlineData(42)]
    [InlineData(int.MaxValue)]
    public void BothForcesStartInTheirOwnThreeBasesWithSeparateAirLanes(int seed)
    {
        var scenario = Formation.StandardV3(seed);
        Assert.Equal("operation-v3", scenario.Ruleset);
        Assert.Equal(1500, scenario.Seconds);
        Assert.Equal(1872, scenario.Roster.Length);
        Assert.Equal(6, Formation.Bases().Distinct().Count());
        foreach (var team in scenario.Roster.GroupBy(e => e.Team))
        {
            Assert.Equal(800, team.Count(e => e.Kind == Kind.Infantry));
            Assert.Equal(80, team.Count(e => e.Kind is >= Kind.LightTank and <= Kind.Recovery));
            Assert.Equal(16, team.Count(e => Catalog.Bodies[(int)e.Kind].Domain == Domain.Sea));
            var aircraft = team.Where(e => Catalog.Bodies[(int)e.Kind].Domain == Domain.Air);
            Assert.Equal(40, aircraft.Select(e => e.Z).Distinct().Count());
            Assert.Equal(32, team.Count(e => e.Kind == Kind.Infantry && Formation.IsScout(e)));
            Assert.Equal(4, aircraft.Count(Formation.IsScout));
            Assert.Equal(36, team.Count(Formation.IsScout));
            Assert.InRange(Formation.Cost(scenario, team.Key), 1, scenario.Budget);
            Assert.All(team, e =>
            {
                var site = Formation.Site(e.Team, Catalog.Bodies[(int)e.Kind].Domain);
                Assert.InRange(e.Team == 0 ? e.X : scenario.Size - e.X, 16, 240);
                Assert.InRange(e.Z, site.Z - site.HalfZ, site.Z + site.HalfZ);
                if (site.Domain == Domain.Air) Assert.True(Terrain.Height(e.X, e.Z) < Formation.RunwayHeight);
            });
        }
        for (int i = 0; i < Formation.PerSide; i++)
        {
            var a = scenario.Roster[i];
            var b = scenario.Roster[i + Formation.PerSide];
            Assert.Equal(scenario.Size, a.X + b.X);
            Assert.Equal(a.Z, b.Z);
        }
    }

    [Fact]
    public void ScoutsUseCheaperSensorKitsAndLoseTheirRoleWhenRearmed()
    {
        var scouts = Formation.StandardV3().Roster.Where(Formation.IsScout);
        foreach (var e in scouts)
        {
            var standard = Catalog.Default(e.Kind);
            var kit = Catalog.Evaluate(e.Kind, e.Gear);
            Assert.True(kit.Cost < Catalog.Evaluate(e.Kind, standard).Cost);
            Assert.Contains(e.Gear, m => Catalog.Get(m.Part).Family == "radio");
            string sensor = e.Kind == Kind.Infantry ? "optics" : "radar";
            if (sensor == "radar") Assert.Equal(0, kit.Strength);
            Assert.False(Formation.IsScout(e with { Gear = [.. e.Gear.Where(m => Catalog.Get(m.Part).Family != sensor)] }));
            string weapon = e.Kind == Kind.Infantry ? "rifle-2" : "airgun-2";
            var armed = e with { Gear = [.. e.Gear, new("gun", weapon, 1, [])] };
            Assert.True(Catalog.Evaluate(armed.Kind, armed.Gear).Strength > 0);
            Assert.False(Formation.IsScout(armed));
        }
        var observer = scouts.First(e => e.Kind == Kind.Infantry);
        Mount pack = new("bag", "pack-2", 1, [new("bomb", "grenade-2", 1, [])]);
        Assert.False(Formation.IsScout(observer with { Gear = [.. observer.Gear, pack] }));
    }

    [Theory]
    [InlineData(Kind.Infantry, 800)]
    [InlineData(Kind.Tank, 320)]
    [InlineData(Kind.Jet, 144)]
    [InlineData(Kind.Cargo, 16)]
    [InlineData(Kind.Warship, 64)]
    public void AddedUnitsUseReservedSlotsWithoutMovingTheInitialRoster(Kind kind, int count)
    {
        var initial = Formation.StressV3(1872);
        var result = Formation.Add(initial, 0, kind, count);
        Assert.Equal(initial.Roster, result.Roster.Take(initial.Roster.Length));
        Assert.Equal(initial.Roster.Length + count, result.Roster.Length);
        Assert.All(result.Roster.Skip(initial.Roster.Length), e => Assert.Equal(kind, e.Kind));
    }

    [Fact]
    public void V3CannotBeMovedCopiedOrImportedOutsideTheCorrectHomeBase()
    {
        var small = Formation.StressV3(2);
        Assert.Throws<ArgumentException>(() => Formation.Move(small, [0], 11, 0));
        Assert.Throws<ArgumentException>(() => Formation.Copy(small, [1], -11, 0));
        var west = small.Roster[0] with { Z = Formation.Site(0, Domain.Air).Z };
        Assert.Throws<ArgumentException>(() => Formation.Validate(small with { Roster = [west, small.Roster[1]] }));
        var moved = Formation.Move(small, [0], 5, 5);
        Assert.Equal(3, Formation.Copy(moved, [0], 5, 5).Roster.Length);
        var added = Formation.Add(small, 1, Kind.Sub, 3);
        Assert.All(added.Roster.Skip(2), e => Assert.True(e.Z > Formation.Coast && e.X >= 3856));
        Assert.Equal(Formation.Site(1, Domain.Sea), Formation.Site(1, Domain.Sub));
        Formation.Validate(small with { Roster = [west, small.Roster[1]], Ruleset = "operation-v2" });
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4097)]
    [InlineData(Formation.MaxUnits)]
    public void LargeRostersStayInTheSameEdgeStripsWithoutDuplicateSlots(int total)
    {
        var scenario = Formation.StressV3(total);
        Assert.Equal(total, scenario.Roster.Length);
        Assert.Equal(total, scenario.Roster.Select(e => (e.X, e.Z)).Distinct().Count());
        Assert.All(scenario.Roster, e => Assert.InRange(e.Team == 0 ? e.X : scenario.Size - e.X, 16, 240));
    }
}
