using Parallax.Core.Operations;

namespace Parallax.Tests;

public sealed class OperationMissionTests
{
    private static Entry Default(string id, int team, Kind kind, float x, float z) =>
        new(id, team, kind, x, z, Catalog.Default(kind));

    [Fact]
    public void EverySurvivorMustReturnEvenAfterDemolition()
    {
        // One participant starts at the objective. The other is still travelling when it falls.
        var mission = new Scenario([
            Default("A1", 0, Kind.Infantry, 2042, 1950),
            new("A2", 0, Kind.Infantry, 1800, 1950, []),
            Default("B1", 1, Kind.Boat, 3300, 2850)
        ], HoldSeconds: 1);
        var shortGame = new Operation(mission with { Seconds = 5 });
        shortGame.RunTo(shortGame.Scenario.Seconds * 10);
        Assert.True(shortGame.DemolitionTick > 0);
        Assert.Equal(1, shortGame.Home);
        Assert.Equal(2, shortGame.Alive);
        Assert.Equal(1, shortGame.Winner);

        var game = new Operation(mission);
        game.RunTo(shortGame.Tick);
        Assert.Equal(Phase.Return, game.Phase);
        Assert.Equal(-1, game.Winner);
        Assert.Equal(shortGame.Home, game.Home);
        game.RunTo(mission.Seconds * 10);
        Assert.Equal(0, game.Winner);
        Assert.Equal(game.Alive, game.Home);
        Assert.Equal(game.Tick, game.Events.Last(e => e.Kind == "home").Tick);
    }

    [Fact]
    public void ADisabledIndividualIsCollectedOnceAndCannotAlsoWalkHome()
    {
        var scenario = new Scenario([
            new("A1", 0, Kind.Infantry, 2042, 1950, []),
            Default("A2", 0, Kind.Transport, 2028, 1918),
            Default("B1", 1, Kind.Tank, 2068, 1898)
        ], Seconds: 120);
        int rescues = 0;
        // Exercise both survivor outcomes without assuming a specific casualty roll or tick.
        foreach (int seed in Enumerable.Range(0, 4))
        {
            var game = new Operation(scenario with { Seed = seed });
            int people = game.Alive;
            game.RunTo(scenario.Seconds * 10);
            var subject = game.Units[0];
            var carrier = game.Units[1];
            var pickups = game.Events.Where(e => e.Kind == "pickup" && e.Other == 0);
            Assert.Equal(0, subject.Hp);
            Assert.Equal(0, subject.Returned);
            Assert.Equal(people - subject.Dead, game.Alive);
            if (subject.Mode == Activity.Lost)
            {
                Assert.Empty(pickups);
                Assert.Equal(0, carrier.Passengers);
                continue;
            }
            var pickup = Assert.Single(pickups);
            Assert.True(pickup.Tick > subject.DisabledAt);
            Assert.Equal(1, pickup.Count);
            Assert.Equal(1, pickup.Actor);
            Assert.Equal(pickup.Actor, subject.Carrier);
            Assert.Equal(0, subject.Crew);
            Assert.Equal(1, carrier.Passengers);
            rescues++;
        }
        Assert.True(rescues > 0);
    }

    [Fact]
    public void ReciprocalFinalImpactsAreAppliedAsOneBatch()
    {
        // Place two matching participants on the same action cadence. Unlinked surface
        // entries fill the intervening roster slots without participating in their encounter.
        var scenario = new Scenario([
            Default("A", 0, Kind.Tank, 2028, 1898),
            .. Enumerable.Range(1, 67).Select(i => new Entry($"S{i}", 0, Kind.Boat, 200 + i * 40, 3000, [])),
            Default("B", 1, Kind.Tank, 2068, 1898)
        ], Seconds: 90);
        var game = new Operation(scenario);
        game.RunTo(scenario.Seconds * 10);
        int last = game.Units.Length - 1;
        var a = game.Units[0];
        var b = game.Units[last];
        Assert.Equal(0, a.Hp);
        Assert.Equal(0, b.Hp);
        Assert.Equal(a.DisabledAt, b.DisabledAt);
        var final = game.Events.Where(e => e.Kind == "impact" && e.Tick == a.DisabledAt);
        Assert.Contains(final, e => e.Actor == 0 && e.Other == last);
        Assert.Contains(final, e => e.Actor == last && e.Other == 0);
        var digest = game.Digest();
        game.Seek(a.DisabledAt - 1);
        Assert.True(game.Units[0].Hp > 0 && game.Units[last].Hp > 0);
        game.RunTo(scenario.Seconds * 10);
        Assert.Equal(digest, game.Digest());
    }

    [Fact]
    public void StandardMissionConservesEachTeamAndEveryInventory()
    {
        var scenario = Formation.Standard();
        var game = new Operation(scenario);
        var roster = scenario.Roster;
        int[] initial = new int[2];
        foreach (var entry in roster) initial[entry.Team] += Catalog.Bodies[(int)entry.Kind].Crew;
        Assert.Equal(initial[0], game.Alive);
        var ammo = game.Profiles.Select(p => p.Ammo).ToArray();
        var stock = game.Profiles.Select(p => p.Reserve).ToArray();
        var medicine = game.Profiles.Select(p => p.Medicine).ToArray();
        int returned = 0;
        int cursor = 0;
        while (game.Winner == -1 && game.Tick < scenario.Seconds * 10)
        {
            game.Step();
            bool recount = false;
            for (; cursor < game.Events.Count; cursor++)
            {
                var e = game.Events[cursor];
                int i = e.Actor;
                switch (e.Kind)
                {
                    case "impact":
                        Assert.True(--ammo[i] >= 0);
                        break;
                    case "aid":
                        medicine[i] -= e.Count;
                        Assert.True(medicine[i] >= 0);
                        break;
                    case "supply":
                        Assert.Equal(roster[i].Team, roster[e.Other].Team);
                        Assert.InRange(e.Count, 1, stock[i]);
                        stock[i] -= e.Count;
                        ammo[e.Other] += e.Count;
                        Assert.True(ammo[e.Other] <= game.Profiles[e.Other].Ammo);
                        break;
                    case "pickup":
                        Assert.Equal(roster[i].Team, roster[e.Other].Team);
                        Assert.True(e.Count > 0);
                        Assert.True(game.Units[i].Passengers <= game.Profiles[i].Seats);
                        recount = true;
                        break;
                    case "disable" or "lost":
                        recount = true;
                        break;
                    case "home":
                        Assert.True(game.DemolitionTick > 0 && e.Tick > game.DemolitionTick);
                        Assert.Equal(0, roster[i].Team);
                        Assert.Equal(game.Units[i].Crew + game.Units[i].Passengers, e.Count);
                        returned += e.Count;
                        recount = true;
                        break;
                }
            }
            if (recount) CheckPeople(game, initial);
            Assert.Equal(returned, game.Home);
            if (game.Home < game.Alive) Assert.NotEqual(0, game.Winner);
        }

        Assert.Contains(game.Events, e => e.Kind == "pickup");
        Assert.Contains(game.Events, e => e.Kind == "supply");
        Assert.Contains(game.Events, e => e.Kind == "aid");
        Assert.Equal(ammo, game.Units.Select(u => u.Ammo));
        Assert.Equal(stock, game.Units.Select(u => u.Reserve));
        Assert.Equal(medicine, game.Units.Select(u => u.Medicine));
        Assert.Equal(Phase.End, game.Phase);
        Assert.Equal(0, game.Winner);
        Assert.True(game.Home > 0);
        Assert.Equal(game.Alive, game.Home);
    }

    private static void CheckPeople(Operation game, int[] initial)
    {
        int[] accounted = [0, 0];
        int alive = 0, home = 0;
        for (int i = 0; i < game.Units.Length; i++)
        {
            ref readonly var u = ref game.Units[i];
            int team = game.Scenario.Roster[i].Team;
            int people = u.Crew + u.Passengers;
            accounted[team] += people + u.Dead;
            if (team != 0) continue;
            alive += people;
            if (u.Mode == Activity.Home) home += people;
        }
        Assert.Equal(initial, accounted);
        Assert.Equal(game.Alive, alive);
        Assert.Equal(game.Home, home);
    }
}
