using Parallax.Core.Operations;

namespace Parallax.Tests;

public sealed class OperationSortieTests
{
    private static Scenario Patrol(bool transmit = true, bool receive = true)
    {
        var s = Formation.StandardV3();
        Entry Scout(int side) => s.Roster.First(e => e.Team == side && e.Kind == Kind.Sweep && Formation.IsScout(e));
        var jet = s.Roster.First(e => e.Kind == Kind.Jet);
        static Entry Silent(Entry entry) => entry with
        {
            Gear = entry.Gear.Where(m => Catalog.Get(m.Part).Family != "radio").ToArray()
        };
        return s with { Roster = [transmit ? Scout(0) : Silent(Scout(0)), receive ? jet : Silent(jet), Scout(1)] };
    }

    [Fact]
    public void OnlyDeliveredScoutMessagesCanOpenTheFlightLine()
    {
        var g = new Operation(Patrol());
        var offline = new Operation(Patrol(transmit:false));
        var deaf = new Operation(Patrol(receive:false));
        Assert.All(g.View().Units, u => Assert.Equal(Duty.Standby, u.Service.Duty));
        Assert.Equal(6, g.View().Bases.Length);
        g.RunTo(1);
        Assert.Equal(1, g.Costs(0).Airborne);
        Assert.Equal(Duty.Standby, g.View().Units[1].Service.Duty);
        while (g.Costs(0).Reports == 0 && g.Tick < 600) g.Step();
        int received = g.Tick;
        Assert.InRange(received, 10, 599);
        var scout = g.View().Units[0];
        Assert.Equal(received, scout.Service.ReportTick);
        Assert.Equal(received - g.Profiles[0].Delay, scout.Components.Single(c => c.MountId == "scan").Received);
        Assert.DoesNotContain(g.Events, e => e.Kind == "sortie" && e.Actor == 1 && e.Tick < received);
        g.RunTo(received + 15);
        Assert.Equal(Duty.Outbound, g.View().Units[1].Service.Duty);
        Assert.Empty(g.View(individual:1).Teams);
        Assert.Equal(0, Assert.Single(g.View(0).Teams).Team);
        Assert.All(g.View(0).Units, u => Assert.Equal(0,u.Entry.Team));
        offline.RunTo(900);
        deaf.RunTo(900);
        Assert.Equal(0, offline.Costs(0).Reports);
        Assert.True(deaf.Costs(0).Reports > 0);
        foreach (var game in new[] { offline, deaf })
            Assert.Equal(0, game.View().Units[1].Service.Sorties);
        g.Seek(received - 1);
        Assert.Equal(0, g.Costs(0).Reports);
        g.Step();
        Assert.Equal(received, g.Costs(0).LastReport);
    }

    [Fact]
    public void RefillingRequiresLandingAndATimedStopThenTheSameAirframeCanFlyAgain()
    {
        var g = new Operation(Patrol());
        int max = g.Units[1].Ammo;
        g.RunTo(3500);
        var schedule = g.Events.Where(e => e.Actor == 1).ToArray();
        int recall = schedule.First(e => e.Kind == "rtb").Tick;
        int touchdown = schedule.First(e => e.Kind == "landed").Tick;
        int service = schedule.First(e => e.Kind == "refuel").Tick;
        Assert.True(touchdown > recall);
        Assert.Equal(300, service - touchdown);
        Assert.Contains(schedule, e => e.Kind == "sortie" && e.Tick >= service);
        var final = g.Digest();
        var budget = g.Costs(0);
        g.Seek(recall);
        Assert.Equal(Duty.Inbound,g.View().Units[1].Service.Duty);
        g.RunTo(touchdown);
        var parked = g.View().Units[1];
        Assert.Equal(Duty.Servicing,parked.Service.Duty);
        Assert.Equal(0, parked.State.Pose.Speed);
        Assert.Equal(parked.Entry.X,parked.State.Pose.X);
        Assert.Equal(parked.Entry.Z,parked.State.Pose.Z);
        Assert.True(parked.State.Ammo < max);
        g.RunTo(service - 1);
        Assert.Equal(parked.State.Ammo,g.Units[1].Ammo);
        g.Step();
        Assert.Equal(max,g.Units[1].Ammo);
        g.RunTo(3500);
        Assert.Equal(final, g.Digest());
        Assert.Equal(budget, g.Costs(0));
        Assert.Equal(final, g.Fork().Digest());
    }

    [Fact]
    public void UpkeepIsMeteredPerOwnerAndIsCheaperForScoutsAndParkedUnits()
    {
        var g = new Operation(Formation.StandardV3());
        var start = g.View(0);
        var roster = start.Units;
        int rate = roster.Sum(u => Operation.Upkeep(u.Entry,true));
        Assert.Equal(rate, g.Costs(0).Rate);
        Assert.All(roster,u =>
        {
            int active = Operation.Upkeep(u.Entry,false);
            Assert.InRange(Operation.Upkeep(u.Entry,true),1,active/10);
        });
        int Rate(Kind k,bool scout = false) => Operation.Upkeep(roster.First(x => x.Entry.Kind == k &&
            x.Service.Scout == scout).Entry,false);
        Assert.True(Rate(Kind.Sweep,true) * 5 < Rate(Kind.Jet));
        Assert.True(Rate(Kind.Infantry,true) < Rate(Kind.Infantry));
        g.RunTo(10);
        Assert.Equal(g.Costs(0).Rate,g.Costs(0).Spent);
        g.RunTo(640);
        foreach (int team in new[]{0,1})
        {
            var balance = g.Costs(team);
            Assert.Equal(250_000_000, balance.Budget);
            Assert.InRange(balance.Airborne,2,12);
            Assert.Equal(balance.Spent,g.View(team).Units.Sum(x => x.Service.Spent));
            Assert.Equal(balance.Rate,g.View(team).Units.Sum(x => x.Service.Rate));
        }
        g.Seek(0);
        Assert.Equal(0,g.Costs(0).Spent);
    }

    [Fact]
    public void EmptyPoolRecallsDeployedUnitsAndPreventsATakeoffOnCredit()
    {
        var g = new Operation(new Scenario([
            new("A",0,Kind.Infantry,200,2048,[]), new("B",1,Kind.Infantry,3896,2048,[])
        ], Budget:20, Seconds:1600, HoldSeconds:1600, Ruleset:"operation-v3"));
        g.RunTo(7500);
        var balance = g.Costs(0);
        Assert.Equal(balance.Budget,balance.Spent);
        Assert.Equal(0,balance.Rate);
        Assert.Equal(Duty.Inbound, g.View().Units[0].Service.Duty);
        g.RunTo(15000);
        Assert.All(g.View().Units,u =>
        {
            Assert.Equal(Duty.Standby,u.Service.Duty);
            Assert.Equal(1,u.Service.Sorties);
            Assert.Equal(balance.Budget,u.Service.Spent);
        });
    }

    [Fact]
    public void AFootScoutCanCallTheWaitingJetWithoutAnAirborneRelay()
    {
        var s = Formation.StandardV3();
        var scout = s.Roster.First(e => e.Kind == Kind.Infantry && Formation.IsScout(e));
        var jet = s.Roster.First(e => e.Kind == Kind.Jet);
        var opponent = new Entry("Other",1,Kind.Infantry,3900,2048,[]);
        var g = new Operation(s with { Roster = [scout, jet, opponent] });
        g.RunTo(2400);
        Assert.Equal(0, g.Costs(0).Airborne);
        Assert.Equal(0, g.Costs(0).Reports);
        g.RunTo(4650);
        var first = g.Events.First(e => e.Kind == "recon");
        Assert.Equal(0, first.Actor);
        Assert.Contains(g.Events,e => e.Kind == "sortie" && e.Actor == 1 && e.Tick >= first.Tick);
    }

    [Fact]
    public void ReturningCarrierStillAcceptsADelayedRescueAndBringsTheCrewHome()
    {
        var s = new Scenario([
            new("Scout",0,Kind.Infantry,200,2048,[]),
            new("Bus",0,Kind.Transport,190,2210,Catalog.Default(Kind.Transport)),
            new("Other",1,Kind.Infantry,3910,2048,[])
        ], Ruleset:"operation-v3");
        var g = new Operation(s);
        g.RunTo(420);
        // Fixture for an emergency after the driver has received the withdrawal order.
        g.Units[1].Withdrawal = true;
        g.Step();
        Assert.Equal(Duty.Inbound, g.View(0).Units[1].Service.Duty);
        ref var rider = ref g.Units[0];
        rider.Mode = Activity.Disabled;
        rider.Hp = 0;
        rider.DisabledAt = g.Tick;
        g.RunTo(430);
        Assert.Equal(-1, g.Units[1].Task);
        g.RunTo(1300);
        Assert.Equal(1, Assert.Single(g.Events, e => e.Kind == "pickup").Count);
        Assert.Equal(g.Alive, g.Home);
        Assert.Equal(Activity.Home, g.Units[1].Mode);
    }
}
