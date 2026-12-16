using System.Text.Json;
using Parallax.App;
using Parallax.App.Fields;
using Parallax.Core.Fields;

namespace Parallax.Tests.Fields;

public class GeneratorTests
{
    [Theory]
    [InlineData("ground", 0, 12, 12, 100, 2)]
    [InlineData("ground", 99, 47, 31, 77, 20)]
    [InlineData("sea", 0, 12, 12, 0, 2)]
    [InlineData("sea", 41, 29, 51, 34, 10)]
    [InlineData("integrated", 0, 12, 12, 50, 2)]
    [InlineData("integrated", int.MaxValue, 128, 128, 51, 24)]
    public void VersionedTerrainIsIndependentOfMatchSetup(string mode, int seed, int width, int depth, int land, int relief)
    {
        var spec = new MapPreset(mode, width, depth, land, relief, seed, FieldScenario.Generator);
        var s = FieldGenerator.Generate(spec);
        Assert.Equal(JsonSerializer.Serialize(s), JsonSerializer.Serialize(FieldGenerator.Generate(spec)));
        var different = FieldGenerator.Generate(spec, 3, int.MaxValue);
        Assert.Equal(JsonSerializer.Serialize(s.Map), JsonSerializer.Serialize(different.Map));
        Assert.Equal(JsonSerializer.Serialize(s.Regions), JsonSerializer.Serialize(different.Regions));
        Assert.Equal(spec, s.Generation);
        Assert.Equal(0, s.Map.SeaLevel);
        Assert.Equal((width * depth * land + 50) / 100, s.Map.Land.Count(b => b));
        Assert.All(s.Regions.Air, value => Assert.True(value));
        Assert.Equal(mode != "ground", s.Regions.Surface);
        Assert.Equal(mode != "ground", s.Regions.Underwater);
        Assert.Equal(mode != "sea", s.Regions.Ground.Any(b => b));
        Assert.True(s.Regions.Ground.Count(b => b) < s.Regions.Air.Length);
        for (int i = 0; i < s.Map.Heights.Length; i++)
        {
            int h = s.Map.Heights[i], x = i % width, z = i / width;
            if (s.Map.Land[i]) Assert.InRange(h, 1, relief);
            else Assert.InRange(h, -relief, -2);
            bool Valid(string layer, int y) => FieldDomain.Contains(s.Map, s.Regions, layer, new(x, y, z));
            Assert.True(Valid("air", Math.Max(h, 0) + 1));
            Assert.False(Valid("air", Math.Max(h, 0)));
            Assert.False(Valid("air", s.Regions.AirCeiling + 1));
            Assert.Equal(s.Regions.Ground[i], Valid("ground", h));
            Assert.Equal(h < 0 && mode != "ground", Valid("surface", 0));
            Assert.Equal(h < 0 && mode != "ground", Valid("underwater", -1));
            Assert.False(Valid("underwater", h));
            Assert.False(Valid("underwater", 0));
        }
    }

    [Fact]
    public void IslandsV1BreaksShorelineTiesByCellIndex()
    {
        // After smoothing, cells 29 and 141 both have value 30803 at the 95-cell cutoff.
        var preset = new MapPreset("integrated", 12, 12, 66, 10, 26, "islands-v1");
        var grid = FieldGenerator.Generate(preset).Map;
        Assert.True(grid.Land[29]);
        Assert.False(grid.Land[141]);
        Assert.Equal("110000111110111001111111111001111111011100111111011111111111011111111111" +
                     "111111111111111111100111111111000001011111000000000000010000000000011000",
            string.Concat(grid.Land.Select(value => value ? '1' : '0')));
        Assert.False(grid.Land.SequenceEqual(FieldGenerator.Generate(preset with { Seed = 27 }).Map.Land));
    }

    [Theory]
    [InlineData("ground", "air,ground")]
    [InlineData("sea", "air,surface,underwater")]
    [InlineData("integrated", "air,ground,surface,underwater")]
    public void EverySlotCanReachItsLayersPublicTasks(string preset, string layers)
    {
        var s = FieldGenerator.Generate(FieldGenerator.Default(preset));
        Assert.Empty(FieldValidator.Inspect(s));
        Assert.Equal(8, s.Roster.Length);
        Assert.Equal(s.Slots.Length, s.Slots.Select(slot => slot.Position).Distinct().Count());
        Assert.Equal(s.Roster.Length, s.Roster.Select(u => u.Position).Distinct().Count());
        Assert.Contains(s.Tasks, t => t.Kind == "bonus" && t.OpensAt > 0);
        Assert.Contains(s.Tasks, t => t.Kind == "collect" && t.OpensAt == 0);
        Assert.True(s.Roster.Select(u => u.DelayTicks).Distinct().Count() > 1);
        foreach (var team in s.Teams)
        {
            var members = s.Roster.Where(u => u.Team == team.Id).ToArray();
            Assert.Equal(4, members.Length);
            string Layer(FieldUnit unit) => s.UnitCatalog.Single(t => t.Id == unit.Type).Layer;
            Assert.Equal(layers, string.Join(',', members.Select(Layer).Distinct().Order(StringComparer.Ordinal)));
            foreach (var group in members.GroupBy(Layer))
            {
                var slots = s.Slots.Where(p => p.Team == team.Id && p.Layer == group.Key).ToArray();
                Assert.True(slots.Length > group.Count());
                foreach (var unit in group)
                {
                    Assert.False(unit.Fixed);
                    Assert.Contains(slots, p => p.Position == unit.Position);
                }
            }
        }
        foreach (var task in s.Tasks)
        {
            var reachable = new HashSet<(int X, int Z)> { (task.X, task.Z) };
            var open = new Queue<(int X, int Z)>(reachable);
            while (open.TryDequeue(out var p))
            {
                void Visit(int x, int z)
                {
                    var cell = FieldDomain.At(s.Map, s.Regions, task.Layer, x, z);
                    if (FieldDomain.Contains(s.Map, s.Regions, task.Layer, cell) && reachable.Add((x, z)))
                        open.Enqueue((x, z));
                }
                Visit(p.X - 1, p.Z); Visit(p.X + 1, p.Z);
                Visit(p.X, p.Z - 1); Visit(p.X, p.Z + 1);
            }
            foreach (var slot in s.Slots.Where(p => p.Layer == task.Layer))
            {
                Assert.NotEqual((task.X, task.Z), (slot.Position.X, slot.Position.Z));
                Assert.Contains((slot.Position.X, slot.Position.Z), reachable);
            }
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(256)]
    public void TeamSizeBoundsProduceValidRosters(int count)
    {
        var preset = FieldGenerator.Default("integrated") with { Width = 128, Depth = 128 };
        var scenario = FieldGenerator.Generate(preset, count);
        Assert.Empty(FieldValidator.Inspect(scenario));
        Assert.Equal(2 * count, scenario.Roster.Length);
    }

    [Fact]
    public void EmptyGridIsAnEditableDraft()
    {
        var empty = FieldGenerator.Empty(19, 13);
        FieldValidator.ValidateShape(empty);
        Assert.Equal(19 * 13, empty.Map.Heights.Length);
        Assert.Equal(2, empty.Teams.Length);
        Assert.Equal(4, empty.UnitCatalog.Length);
        Assert.Empty(empty.Roster);
        Assert.Empty(empty.Tasks);
        Assert.Empty(empty.Slots);
        Assert.Contains(FieldValidator.Inspect(empty), issue => issue.Code == "EMPTY");
    }

    [Fact]
    public void InvalidInputsAndInsufficientConnectedAreaFailBeforePlay()
    {
        var spec = FieldGenerator.Default("integrated");
        foreach (var invalid in new[]
        {
            spec with { Width = 11 }, spec with { Depth = 129 }, spec with { Seed = -1 },
            spec with { LandPercent = -1 }, spec with { LandPercent = 101 },
            spec with { Relief = 1 }, spec with { Relief = 25 }, spec with { GeneratorVersion = "future" },
            spec with { Preset = "unknown" }, spec with { LandPercent = 0 }, spec with { LandPercent = 100 },
            spec with { Preset = "sea", LandPercent = 100 }, spec with { Preset = "ground", LandPercent = 0 }
        })
            Assert.Throws<ValidationError>(() => FieldGenerator.Generate(invalid));
        Assert.Throws<ValidationError>(() => FieldGenerator.Generate(spec, 0));
        Assert.Throws<ValidationError>(() => FieldGenerator.Generate(spec, 257));
        Assert.Throws<ValidationError>(() => FieldGenerator.Generate(spec, matchSeed: -1));
        Assert.Throws<ValidationError>(() => FieldGenerator.Empty(128, 11));
        var crowded = spec with { Width = 12, Depth = 12 };
        Assert.Equal("CAPACITY", Assert.Throws<ValidationError>(() => FieldGenerator.Generate(crowded, 256)).Code);
    }
}
