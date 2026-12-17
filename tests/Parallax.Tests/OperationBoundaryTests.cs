using Parallax.Core.Operations;
using System.Runtime.CompilerServices;

namespace Parallax.Tests;

public sealed class OperationBoundaryTests
{
    private static Operation Pair(float x) => new(new([
        new Entry("A", 0, Kind.Tank, 500, 1000, Catalog.Default(Kind.Tank)),
        new Entry("B", 1, Kind.Tank, x, 1000, Catalog.Default(Kind.Tank))
    ]));

    [Fact]
    public void AReceiptCannotReachTheControllerOrSpectatorBeforeDelivery()
    {
        var close = Pair(540);
        var remote = Pair(3800);
        Assert.False(RuntimeHelpers.IsReferenceOrContainsReferences<LocalReport>());
        Assert.False(RuntimeHelpers.IsReferenceOrContainsReferences<Motion>());
        var at = 10 + close.Profiles[0].Delay;
        close.RunTo(at - 1); remote.RunTo(at - 1);
        Assert.Equal(1, close.Units[0].Dispatch);
        Assert.Equal(-1, remote.Units[0].Dispatch);
        var before = close.View(individual: 0);
        Assert.Equal(remote.View(individual: 0).Units.Single().State, before.Units.Single().State);
        Assert.Equal(-1, before.Units.Single().State.Contact);
        close.Step(); remote.Step();
        var received = close.View(individual: 0).Units.Single().State;
        Assert.Equal(Activity.Engage, received.Mode);
        Assert.Equal(10, received.Notice);
        Assert.Equal(at, received.Received);
        Assert.Equal(-1, received.Contact);
        Assert.Equal(Activity.Move, remote.Units[0].Mode);
        Assert.Equal(Activity.Move, before.Units.Single().State.Mode);
    }

    [Fact]
    public void HiddenIncidentsAndViewSwitchesAreNotSimulationInputs()
    {
        var game = Pair(540);
        var plain = Pair(540);
        game.RunTo(36);
        Assert.Contains(game.View().Events, e => e.Kind == "impact");
        Assert.DoesNotContain(game.View(0).Events, e => e.Kind == "impact");
        Assert.Equal(-1, game.View(1).Alive);
        Assert.Throws<ArgumentException>(() => game.View(1, 0));
        for (int i = 0; i < 600; i++)
        {
            _ = game.View(i%2); _ = game.View(individual: i%2); _ = game.View();
            game.Step();
        }
        plain.RunTo(game.Tick);
        Assert.Equal(plain.Digest(), game.Digest());
        Assert.Equal(plain.Events, game.Events);
        Assert.Equal(Activity.Move, LocalDecision.Select(new(false,false,true,10,1,0,2), 46));
    }

    [Fact]
    public void InventoryProjectionTracksOnlyTheOwnersStocks()
    {
        var g = Pair(540);
        g.RunTo(85);
        var unit = g.View(individual:0).Units.Single();
        var stock = Catalog.Stock(unit);
        Assert.NotEmpty(stock);
        Assert.Equal(unit.State.Ammo, stock.Values.Sum(v=>v.Remaining));
        Assert.True(stock.Values.Sum(v=>v.Total) > unit.State.Ammo);
        g.Seek(0);
        Assert.All(Catalog.Stock(g.View(individual:0).Units.Single()).Values,v=>Assert.Equal(v.Total,v.Remaining));
    }

    [Fact]
    public void ARewindRetainsPolicyUntilTheTimelineIsBranched()
    {
        var game = new Operation(Formation.Stress(12));
        game.RunTo(345);
        game.SetPolicy(1, true);
        game.RunTo(660);
        var before = game.Digest();
        game.Seek(300);
        var fork = game.Fork();
        fork.SetPolicy(0, true);
        game.RunTo(660); fork.RunTo(660);
        Assert.Equal(before,game.Digest());
        Assert.NotEqual(game.Digest(),fork.Digest());
        Assert.Equal(1,game.Directives.Single().Team);
        Assert.Equal(0,fork.Directives.Single().Team);
    }
}
