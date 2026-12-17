using Parallax.Core.Operations;

namespace Parallax.Tests;

public sealed class OperationTerrainTests
{
    [Fact]
    public void GroundMatchesBothMeshTrianglesAndStopsAtTheWaterSurface()
    {
        float a = Terrain.Sample(0, 0), b = Terrain.Sample(1, 0);
        float c = Terrain.Sample(0, 1), d = Terrain.Sample(1, 1);
        Assert.Equal(.25f * a + .5f * b + .25f * d, Terrain.Height(12, 4));
        Assert.Equal(.25f * a + .5f * c + .25f * d, Terrain.Height(4, 12));
        Assert.Equal(14, Terrain.Height(2048, 2048));
        Assert.True(Terrain.Sample(128, 190) < 0);
        Assert.Equal(0, Terrain.Height(2048, 3040));
        Assert.True(Terrain.Blocked(2048, -.1f, 3040));
        Assert.False(Terrain.Blocked(2048, .1f, 3040));
    }

    [Fact]
    public void TheGantryLeavesARoadOpenAndDemolitionRemovesOnlyItsUpperStructure()
    {
        Assert.True(Terrain.Blocked(2048, 13, 2048));
        Assert.False(Terrain.Blocked(2048, 15, 2048));
        Assert.True(Terrain.Structure(2048, 29, 2048));
        Assert.False(Terrain.Structure(2048, 29, 2048, demolished: true));
        foreach (var house in Terrain.Cottages)
        {
            float h = Terrain.Height(house.X, house.Z);
            Assert.True(Terrain.Structure(house.X, h + 1, house.Z, demolished: true));
            Assert.False(Terrain.Structure(house.X, h + house.Height + 3, house.Z));
        }
    }

    [Fact]
    public void GroundAndHarborContactsUseTheCorrectSideOfTheShore()
    {
        var game = new Operation(new Scenario([
            new("truck", 0, Kind.Truck, 1086, 1660, []),
            new("boat", 1, Kind.Boat, 1100, 2562, [])
        ], Ruleset: "operation-v2"));
        game.Step();
        var truck = game.Units[0].Pose;
        var boat = game.Units[1].Pose;
        Assert.False(Terrain.Structure(truck.X, Terrain.Height(truck.X, truck.Z) + 1, truck.Z));
        Assert.True(truck.Z <= Formation.Coast);
        Assert.True(boat.Z > Formation.Coast);
        Assert.False(Terrain.Blocked(boat.X, 1, boat.Z));
    }

    [Theory]
    [InlineData("operation-v1", .19f, .21f)]
    [InlineData("operation-v2", .71f, .73f)]
    public void ContactAcrossAdjacentGridCellsIsVersionedAndRepeatable(string ruleset, float low, float high)
    {
        var game = new Operation(new Scenario([
            new("first", 0, Kind.Infantry, 895.9f, 1800, []),
            new("second", 0, Kind.Infantry, 896.1f, 1800, []),
            new("other", 1, Kind.Boat, 3500, 3000, [])
        ], Ruleset: ruleset));
        game.Step();
        Assert.InRange(game.Units[1].Pose.X - game.Units[0].Pose.X, low, high);
        game.RunTo(360);
        var digest = game.Digest();
        game.Seek(0);
        game.RunTo(360);
        Assert.Equal(digest, game.Digest());
    }
}
