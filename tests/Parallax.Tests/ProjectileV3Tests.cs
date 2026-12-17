using System.Numerics;
using Parallax.Core.Operations;

namespace Parallax.Tests;

public sealed class ProjectileV3Tests
{
    // Only this referee fixture moves the actors. Both start in legal v3 base slots
    // and deploy before we isolate a sight line outside the town.
    private static void Place(ref Unit unit, float x, float z)
    {
        unit.Pose.X = unit.DestinationX = x;
        unit.Pose.Z = unit.DestinationZ = z;
        unit.Pose.Speed = 0;
    }

    private static Operation Match(string family, int gap, bool child = true, bool parent = true, int tick = 250)
    {
        Kind kind = family == "rocket" ? Kind.Infantry : Kind.Tank;
        Mount weapon = new("weapon",family+"-2",1,
            family == "ssm" && child ? [new("child","radar-2",1,[])] : []);
        List<Mount> gear = [new("link","radio-2",1,[])];
        if (parent && kind == Kind.Tank) gear.Add(new("dome","radar-2",1,[]));
        gear.Add(family == "ssm" ? new("rack","rack-2",1,[weapon]) : weapon);
        var game = new Operation(new Scenario([
            new("sender",0,kind,120,2080,[..gear]),
            new("subject",1,Kind.Tank,3976,2080,Catalog.Default(Kind.Tank))
        ], Ruleset:"operation-v3"));
        game.RunTo(tick);
        Place(ref game.Units[0],1152,2080);
        Place(ref game.Units[1],1152+gap,2080);
        return game;
    }

    private static WorldObject Projectile(Operation game) => Assert.Single(game.View().Objects, f => f.Actor == 0);

    private static WorldObject Release(Operation game)
    {
        while (game.Tick < 300 && game.Units[0].LastShot == 0) game.Step();
        var shot = Projectile(game);
        Assert.Equal(game.Tick, shot.SpawnTick);
        Assert.InRange(shot.Received, 1, game.Tick);
        return shot;
    }

    private static Vector3 Velocity(WorldObject obj) => new(obj.Vx, obj.Vy, obj.Vz);

    [Theory]
    [InlineData("main", 160, 1150)]
    [InlineData("main", 250, 1150)]
    [InlineData("rocket", 85, 220)]
    [InlineData("ssm", 640, 410)]
    public void SpeedIsPerFamilyAndSweptContactStopsTheProjectile(string family, int gap, int speed)
    {
        var game = Match(family,gap);
        var shot = Release(game);
        Assert.InRange(Velocity(shot).Length(),speed-.1f,speed+.1f);
        game.RunTo(shot.SpawnTick + 25);
        var hit = Assert.Single(game.Events, e => e.Kind == "impact" && e.Actor == 0 && e.Other == 1);
        int travel = (int)Math.Ceiling(gap * 10.0 / speed);
        Assert.InRange(hit.Tick-shot.SpawnTick,travel-1,travel+1);
        Assert.DoesNotContain(game.View().Objects, o => o.Id == shot.Id);
    }

    [Fact]
    public void ChildNeedsADeliveredMarkerAndCannotWarpOrTurnInstantly()
    {
        var first = Match("ssm",640);
        var second = Match("ssm",640);
        var start = Release(first);
        Assert.Equal(start,Release(second));
        Place(ref second.Units[1],1792,2370);
        first.Step();
        second.Step();
        Assert.Equal(Projectile(first),Projectile(second));
        Place(ref second.Units[1],1792,1750);
        second.Step();
        var updated = Projectile(second);
        Assert.Equal(second.Tick,updated.Received);
        Assert.InRange(Velocity(updated).Length(),409.9f,410.1f);
        Assert.InRange(updated.Vz,1,25);
        Assert.InRange(updated.X-start.X,81,82.01f);
        Assert.Equal("guided",updated.State);
    }

    [Fact]
    public void ParentRadarAndMissileReceiverAreNotInterchangeable()
    {
        var noParent = Match("ssm",640,parent:false);
        noParent.RunTo(320);
        Assert.DoesNotContain(noParent.ObjectEvents,e => e.Kind == "launch");
        var noChild = Match("ssm",640,child:false);
        var projectile = Release(noChild);
        Assert.Equal("lost",projectile.State);
        Place(ref noChild.Units[1],1792,2370);
        noChild.RunTo(projectile.SpawnTick + 10);
        Assert.Equal(Velocity(projectile),Velocity(Projectile(noChild)));
        Assert.DoesNotContain(noChild.ObjectEvents,e => e.Kind == "update");
    }

    [Fact]
    public void DetachedMissileCoastsAfterLosingChildUpdates()
    {
        var game = Match("ssm",640);
        var start = Release(game);
        game.Step(); // The first sample is already in transit.
        game.Units[1].Hp = 0;
        game.Units[1].Mode = Activity.Lost;
        game.RunTo(start.SpawnTick + 8);
        Assert.Equal("guided",Projectile(game).State);
        game.Step();
        var lost = Projectile(game);
        Assert.Equal("lost",lost.State);
        game.Step();
        Assert.Equal(Velocity(lost),Velocity(Projectile(game)));
        Assert.Single(game.ObjectEvents,e => e.Kind == "update");
    }

    [Fact]
    public void RewindingALiveMissilePreservesItsQueuedChildReceipt()
    {
        var game = Match("ssm",640,tick:270);
        game.RunTo(300);
        var before = Projectile(game);
        Assert.Equal("guided",before.State);
        game.RunTo(320);
        var digest = game.Digest();
        var events = game.ObjectEvents.ToArray();
        Assert.Contains(events,e => e.Kind == "update" && e.Tick == 301);
        game.Seek(300);
        Assert.Equal(before,Projectile(game));
        game.RunTo(320);
        Assert.Equal(events,game.ObjectEvents);
        Assert.Equal(digest,game.Digest());
    }

    [Fact]
    public void ParkedFighterIsNotASensorContactEvenWithinRange()
    {
        var game = new Operation(new Scenario([
            new("sender",0,Kind.Tank,120,2080,[
                new("dome","radar-2",1,[]),
                new("rack","rack-2",1,[new("weapon","sam-2",1,[new("child","radar-2",1,[])])])
            ]),
            new("parked",1,Kind.Jet,3976,810,Catalog.Default(Kind.Jet))
        ], Ruleset:"operation-v3"));
        game.RunTo(250);
        Place(ref game.Units[0],3750,810);
        game.RunTo(330);
        Assert.Equal(Duty.Standby,game.View().Units[1].Service.Duty);
        Assert.Equal(-1,game.Units[0].Contact);
        Assert.Empty(game.ObjectEvents);
    }

    [Fact]
    public void FastJetsCanFightDuringAScoutTriggeredSortie()
    {
        var preset = Formation.StandardV3();
        var air = preset.Roster.GroupBy(e => e.Team).SelectMany(team =>
            team.Where(e => e.Kind == Kind.Jet).Take(4).Concat(
                team.Where(e => e.Kind == Kind.Sweep && Formation.IsScout(e)).Take(2))).ToArray();
        var game = new Operation(preset with { Roster = air });
        while (game.Tick < 1200 && game.ObjectEvents.Count == 0) game.Step();
        var missile = game.View().Objects.First();
        Assert.Equal("aam",missile.Family);
        Assert.InRange(Velocity(missile).Length(),699.9f,700.1f);
        Assert.Contains(game.Events,e => e.Kind == "recon" && air[e.Actor].Team == air[missile.Actor].Team);
        game.RunTo(1500);
        Assert.Contains(game.ObjectEvents,e => e.Kind == "update" && e.Family == "aam");
        Assert.Contains(game.Events,e => e.Kind == "impact" && air[e.Actor].Team != air[e.Other].Team);
    }
}
