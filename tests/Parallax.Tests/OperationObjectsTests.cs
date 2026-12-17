using Parallax.Core.Operations;

namespace Parallax.Tests;

public sealed class OperationObjectsTests
{
    // Keep the two actors stationary so changing a pose or losing a sender is the only
    // difference between paired runs. Only the referee in this fixture can move an actor.
    private static void Place(ref Unit unit, float x, float z)
    {
        unit.Pose.X = unit.DestinationX = x;
        unit.Pose.Z = unit.DestinationZ = z;
        unit.Pose.Speed = 0;
    }

    private static void Remove(ref Unit unit)
    {
        unit.Hp = 0;
        unit.Mode = Activity.Lost;
    }

    private static Operation Stationary(params Entry[] roster)
    {
        var game = new Operation(new Scenario(roster, Ruleset: "operation-v2"));
        foreach (ref var unit in game.Units.AsSpan()) Place(ref unit, unit.Pose.X, unit.Pose.Z);
        return game;
    }

    private static Operation Pair(Kind kind, params Mount[] mounts) =>
        Stationary(new("sender", 0, kind, 1800, 2000, mounts), new("subject", 1, Kind.Infantry, 1850, 2000, []));

    private static Operation Foot(string family) =>
        Pair(Kind.Infantry, new Mount("slot", family + "-2", 1, []));

    private static Operation Rack(string? sensor) => Pair(Kind.Tank,
        new Mount("rack", "rack-2", 1,
            [new("payload", "ssm-2", 1, sensor == null ? [] : [new("child", sensor, 1, [])])]));

    private static WorldObject ActiveObject(Operation game) => Assert.Single(game.View().Objects);

    private static WorldObject Release(Operation game, string kind)
    {
        Assert.Equal(1, game.Units[0].Ammo);
        game.RunTo(26);
        Assert.Empty(game.ObjectEvents);
        game.Step();
        var item = ActiveObject(game);
        Assert.Equal((27, kind, item.Id), (game.Tick, game.ObjectEvents[0].Kind, game.ObjectEvents[0].ObjectId));
        Assert.Equal(0, game.Units[0].Ammo);
        var visible = Assert.Single(game.View(individual: 0).Units);
        Assert.Equal((0, 1), Catalog.Stock(visible)[item.MountId]);
        Assert.InRange(item.Received, 1, game.Tick);
        return item;
    }

    [Fact]
    public void MineSurvivesItsOwnerIgnoresEarlyContactAndIsSpentOnce()
    {
        var game = Foot("mine");
        var mine = Release(game, "plant");
        Remove(ref game.Units[0]);
        Place(ref game.Units[1], mine.X, mine.Z);
        game.RunTo(mine.SpawnTick + 19);
        Assert.Equal(mine, ActiveObject(game));
        Assert.Equal(100, game.Units[1].Hp);

        Place(ref game.Units[1], 1850, 2000);
        game.Step();
        Assert.Equal("armed", ActiveObject(game).State);
        game.RunTo(mine.SpawnTick + 50);
        Place(ref game.Units[1], mine.X, mine.Z);
        game.Step();
        Assert.Empty(game.View().Objects);
        Assert.True(game.Units[1].Hp < 100);
        game.RunTo(120);
        Assert.Equal(1, game.Units[1].Hits);
        Assert.Equal(["plant", "armed", "blast"], game.ObjectEvents.Select(e => e.Kind));
        Assert.All(game.ObjectEvents, e => Assert.Equal(mine.Id, e.ObjectId));
    }

    [Theory]
    [InlineData("grenade")]
    [InlineData("launcher")]
    public void ThrowRisesBouncesAndDetonatesAfterTheSenderIsGone(string family)
    {
        var game = Foot(family);
        var item = Release(game, "throw");
        Remove(ref game.Units[0]);
        game.RunTo(item.SpawnTick + 8);
        Assert.True(ActiveObject(game).Y > item.Y);
        game.RunTo(item.SpawnTick + 25);
        Assert.Contains(game.ObjectEvents, e => e.Kind == "bounce" && e.ObjectId == item.Id);
        Assert.Equal("rest", ActiveObject(game).State);
        Assert.Equal(100, game.Units[1].Hp);
        game.Step();
        Assert.Equal("blast", game.ObjectEvents.Last().Kind);
        Assert.Empty(game.View().Objects);
        Assert.Equal(1, game.Units[1].Hits);
    }

    [Theory]
    [InlineData("smoke", "smoke", 26, 128)]
    [InlineData("flare", "light", 8, 78)]
    public void ThrownEffectAppearsThenExpiresWithoutDamage(string family, string state, int onset, int expiry)
    {
        var game = Foot(family);
        var item = Release(game, "throw");
        game.RunTo(item.SpawnTick + onset);
        Assert.Equal(state, ActiveObject(game).State);
        game.RunTo(item.SpawnTick + expiry - 1);
        Assert.Equal(item.Id, ActiveObject(game).Id);
        game.Step();
        Assert.Empty(game.View().Objects);
        Assert.Equal("expire", game.ObjectEvents.Last().Kind);
        Assert.DoesNotContain(game.ObjectEvents, e => e.Kind == "blast");
        Assert.All(game.Units, u => Assert.Equal(100, u.Hp));
    }

    [Fact]
    public void RocketIsSingleUseAndCannotBeRefilledFromSmallArmsStock()
    {
        var game = Pair(Kind.Infantry, new("weapon", "rocket-2", 1, []), new("box", "ammo-2", 1, []));
        int reserve = game.Units[0].Ammo - 1;
        game.RunTo(28);
        Assert.Equal("rocket", ActiveObject(game).Family);
        game.RunTo(140);
        Assert.Equal(["shoot", "blast"], game.ObjectEvents.Select(e => e.Kind));
        Assert.Equal(1, game.Units[1].Hits);
        var owner = Assert.Single(game.View(0).Units);
        Assert.Equal((0, 1), Catalog.Stock(owner)["weapon"]);
        Assert.Equal((reserve, reserve), Catalog.Stock(owner)["box"]);
        Assert.Equal(reserve, owner.State.Ammo);
    }

    [Fact]
    public void SmokeInterruptsNewSightReportsUntilTheCloudClears()
    {
        var game = Pair(Kind.Infantry, new("hand", "smoke-2", 1, []), new("gun", "rifle-2", 1, []));
        game.RunTo(100);
        Assert.Equal("smoke", ActiveObject(game).State);
        Assert.Equal(-1, game.Units[0].Contact);
        int last = game.Units[0].LastShot;
        game.RunTo(155);
        Assert.Empty(game.View().Objects);
        Assert.Equal(last, game.Units[0].LastShot);
        game.RunTo(180);
        Assert.True(game.Units[0].LastShot > 155);
    }

    [Fact]
    public void SupplyRestoresTheMagazineButNeverReplacesAReleasedPayload()
    {
        var game = Stationary(
            new("sender", 0, Kind.Infantry, 1800, 2000, [new("hand", "grenade-2", 1, []), new("gun", "rifle-2", 1, [])]),
            new("subject", 1, Kind.Infantry, 1850, 2000, []),
            new("support", 0, Kind.Truck, 1810, 2000, [new("store", "supply-2", 1, [])]));
        int reserve = game.Units[2].Reserve;
        var sender = game.Scenario.Roster[0];
        Assert.Equal(Operation.EvaluateV2(sender.Kind, sender.Gear), game.Profiles[0]);
        game.RunTo(50);
        Assert.Equal(reserve, game.Units[2].Reserve);
        game.RunTo(60);
        var stock = Catalog.Stock(Assert.Single(game.View(individual: 0).Units));
        Assert.Equal((0, 1), stock["hand"]);
        Assert.Equal((3, 3), stock["gun"]);
        Assert.Equal(reserve - 1, game.Units[2].Reserve);
        Assert.Equal(game.Units[2].Reserve, Catalog.Stock(Assert.Single(game.View(individual: 2).Units))["store"].Remaining);
    }

    [Theory]
    [InlineData(1804, 0)]
    [InlineData(1850, 1)]
    public void DamageDisablesTheHitDeviceAndItsChildrenButNotItsParent(int x, int hit)
    {
        var game = Stationary(
            new("sender", 0, Kind.Infantry, 1800, 2000, [new("gun", "heavy-2", 1, [])]),
            new("subject", 1, Kind.Infantry, x, 2000, [new("radio", "radio-2", 1, [new("mod", "relay-2", 1, [])])]));
        int delay = game.Profiles[1].Delay;
        game.RunTo(90);
        Assert.Equal(3, game.Units[1].Hits);
        Assert.True(game.Units[1].Hp > 0);
        Assert.Contains(game.Events, e => e.Kind == "damage" && e.Actor == 1 && e.Count == hit);
        var components = Assert.Single(game.View(1).Units).Components;
        Assert.Equal(hit == 0, components[0].Damaged);
        Assert.True(components[1].Damaged);
        Assert.True(game.Profiles[1].Delay > delay);
    }

    [Theory]
    [InlineData("radar-1", 5)]
    [InlineData("radar-2", 4)]
    public void DetachedReceiverUsesOnlyTheMarkerDeliveredAfterItsOwnDelay(string sensor, int delay)
    {
        var original = Rack(sensor);
        var moved = Rack(sensor);
        var source = Release(original, "launch");
        Assert.Equal(source, Release(moved, "launch"));
        Assert.Equal("guided", source.State);
        Remove(ref original.Units[0]);
        Remove(ref moved.Units[0]);
        Place(ref moved.Units[1], 1850, 2020);

        for (int elapsed = 1; elapsed < delay; elapsed++)
        {
            original.Step();
            moved.Step();
            Assert.Equal(ActiveObject(original), ActiveObject(moved));
            Assert.DoesNotContain(moved.ObjectEvents, e => e.Kind == "update");
        }
        // A newer, unreported location on the other side cannot replace the queued sample.
        Place(ref moved.Units[1], 1850, 1980);
        original.Step();
        moved.Step();
        var changed = ActiveObject(moved);
        Assert.True(changed.Z > ActiveObject(original).Z);
        Assert.Equal(moved.Tick, changed.Received);
        Assert.Equal("update", moved.ObjectEvents.Last().Kind);

        Remove(ref moved.Units[1]);
        moved.RunTo(changed.Received + 6);
        Assert.Equal("guided", ActiveObject(moved).State);
        moved.Step();
        Assert.Equal("lost", ActiveObject(moved).State);
        Assert.Equal("lost", moved.ObjectEvents.Last().Kind);
        moved.RunTo(60);
        Assert.Empty(moved.View().Objects);
        Assert.Single(moved.ObjectEvents, e => e.Kind == "lost");
        Assert.Single(moved.ObjectEvents, e => e.Kind == "update");
    }

    [Fact]
    public void RemovingChildSensorLeavesParentDelayIntactAndPreventsLiveUpdates()
    {
        var game = Rack(null);
        Assert.Equal(Rack("radar-2").Profiles[0].Delay, game.Profiles[0].Delay);
        Assert.Equal("lost", Release(game, "launch").State);
        Place(ref game.Units[1], 1850, 2020);
        game.RunTo(60);
        Assert.Equal(["launch", "lost", "blast"], game.ObjectEvents.Select(e => e.Kind));
        Assert.Equal(100, game.Units[1].Hp);
    }

    [Fact]
    public void LimitedViewsSeeOnlyTheirOwnAnonymousReleaseAndNeverTheFlightOrUpdates()
    {
        var game = Rack("radar-2");
        game.RunTo(10);
        Assert.True(game.Units[0].DispatchAt > game.Tick);
        Assert.Equal(0, Assert.Single(game.View(0).Units).State.DispatchAt);
        var item = Release(game, "launch");
        game.RunTo(item.SpawnTick + 8);
        Assert.Contains(game.View().ObjectEvents, e => e.Kind == "update");
        Assert.True(ActiveObject(game).Received > item.Received);
        foreach (var view in new[] { game.View(0), game.View(individual: 0) })
        {
            Assert.Empty(view.Objects);
            Assert.Equal(-1, Assert.Single(view.Units).State.Contact);
            Assert.Equal(game.ObjectEvents[0] with { ObjectId = -1 }, Assert.Single(view.ObjectEvents));
        }
        foreach (var view in new[] { game.View(1), game.View(individual: 1) })
        {
            Assert.Empty(view.Objects);
            Assert.Empty(view.ObjectEvents);
        }
    }
}
