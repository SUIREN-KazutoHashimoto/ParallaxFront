using System.Text.Json;
using Parallax.Core.Operations;

namespace Parallax.Tests;

public sealed class OperationGearTests
{
    [Fact]
    public void CatalogHasUniqueReachableAlternativesForEverySlot()
    {
        Assert.Equal(Enum.GetValues<Kind>(), Catalog.Bodies.Select(b => b.Kind));
        Assert.True(Catalog.Bodies.Length >= 21);
        var parts = Catalog.Parts;
        Assert.Equal(parts.Length, parts.DistinctBy(p => p.Id).Count());
        Assert.Equal(parts.Length, parts.DistinctBy(p => p.Name).Count());
        var families = parts.GroupBy(p => p.Family).ToArray();
        Assert.True(families.Length >= 50);
        Assert.Equal(families.Select(f => f.Key).Order(),
            Enum.GetValues<Kind>().SelectMany(Catalog.Families).Distinct().Order());
        foreach (var family in families)
        {
            Assert.True(family.Count() >= 5);
            Assert.Equal(family.Count(), family.Select(p => p.Price).Distinct().Count());
            Assert.Equal(family.Count(), family.Select(p => (p.Weight, p.Power, p.Capacity)).Distinct().Count());
            Assert.All(family, p =>
            {
                Assert.Equal(p, Catalog.Get(p.Id));
                Assert.StartsWith(Catalog.FamilyName(p.Family), p.Name);
                Assert.True(p.Price > 0 && p.Weight > 0 && p.Power > 0 && p.Capacity > 0);
            });
        }
    }

    [Fact]
    public void EverySinglePartCanBeMountedOnAtLeastOneCompletePath()
    {
        // Exercise the public menu choices against validation, including nested alternatives.
        HashSet<string> fitted = [];
        foreach (Kind kind in Enum.GetValues<Kind>())
        {
            void Check(string? parent, int depth, Func<Mount, Mount> path)
            {
                foreach (string family in Catalog.Choices(kind, parent))
                {
                    Assert.InRange(depth, 1, 4);
                    HashSet<Profile> effects = [];
                    foreach (var p in Catalog.Parts.Where(p => p.Family == family))
                    {
                        Mount mount = new($"s{depth}", p.Id, 1, []);
                        // Passive modifiers require a compatible active part to have a visible effect.
                        var root = path(mount);
                        string host = kind == Kind.Infantry ? "pistol" : Catalog.Bodies[(int)kind].Domain switch
                        {
                            Domain.Ground => "vehicle",
                            Domain.Air => "airgun",
                            _ => "torpedo"
                        };
                        var profile = Catalog.Evaluate(kind, family is "optics" or "rack"
                            ? [root, new("host", host + "-2", 1, [])] : [root]);
                        Assert.True(effects.Add(profile with { Cost = 0, Weight = 0 }), p.Id);
                        Assert.True(profile.Cost >= Catalog.Bodies[(int)kind].Price + p.Price);
                        Assert.InRange(profile.Weight, 1, profile.Capacity);
                        fitted.Add(p.Id);
                    }
                    // The fit of child families is independent of the parent's variant.
                    string standard = family + "-2";
                    Check(standard, depth + 1, child => path(new($"s{depth}", standard, 1, [child])));
                }
            }
            Check(null, 1, m => m);
        }
        Assert.Equal(Catalog.Parts.Length, fitted.Count);
    }

    [Fact]
    public void DefaultsIncludeCrewAndCargoAndFitWithoutSharedTrees()
    {
        foreach (Body body in Catalog.Bodies)
        {
            var preset = Catalog.Default(body.Kind);
            var profile = Catalog.Evaluate(body.Kind, preset);
            Assert.NotSame(preset, Catalog.Default(body.Kind));
            Assert.InRange(profile.Weight, 1, profile.Capacity);
            Assert.InRange(profile.Strength, 0, 20);
            Assert.InRange(profile.Armor, 0, 20);
            Assert.InRange(profile.Delay, 1, 25);
            Assert.Equal(body.Price, Catalog.Evaluate(body.Kind, []).Cost);
            static int Add(Mount root) => Catalog.Get(root.Part).Price * root.Count + root.Children.Sum(Add);
            Assert.Equal(body.Price + preset.Sum(Add), profile.Cost);
            if (body.Kind == Kind.Infantry)
            {
                Assert.Equal(1, body.Crew);
                Assert.True(profile.Ammo >= 20 && profile.Medicine > 0);
            }
            if (body.Kind is Kind.Cargo or Kind.Transport or Kind.Support)
                Assert.True(profile.Reserve > 0 && profile.Seats > 0);
        }
    }

    [Fact]
    public void DuplicatePodsCanBeRefittedIndependentlyAndRoundTripped()
    {
        Mount Pod(string id) => new(id, "rack-2", 1,
            [new(id + "-inner", "aam-2", 1, [new(id + "-part", "radar-2", 1, [])])]);
        var left = Pod("L");
        var right = Pod("R");
        var before = Catalog.Evaluate(Kind.Jet, [left, right]);
        var socket = left.Children[0];
        var next = socket.Children[0] with { Part = "radar-5" };
        Mount[] after = [left with { Children = [socket with { Children = [next] }] }, right];
        var loaded = JsonSerializer.Deserialize<Mount[]>(JsonSerializer.Serialize(after))!;
        var refit = Catalog.Evaluate(Kind.Jet, loaded);
        Assert.Equal(before.Cost + Catalog.Get("radar-5").Price - Catalog.Get("radar-2").Price, refit.Cost);
        Assert.True(refit.Delay < before.Delay);
        Assert.Equal("radar-2", loaded[1].Children[0].Children[0].Part);
        Assert.Equal("radar-2", left.Children[0].Children[0].Part);
        Assert.Equal(Catalog.Evaluate(Kind.Jet, [right]), Catalog.Evaluate(Kind.Jet, [loaded[1]]));
    }

    [Fact]
    public void IndependentChildChangeStillMattersOnTheStandardAircraft()
    {
        var preset = Catalog.Default(Kind.Jet);
        var before = Catalog.Evaluate(Kind.Jet, preset);
        var pod = preset.First(m => Catalog.Get(m.Part).Family == "rack");
        var item = pod.Children.Single();
        item.Children[0] = item.Children[0] with { Part = "radar-4" };
        var after = Catalog.Evaluate(Kind.Jet, preset);
        Assert.True(after.Delay < before.Delay);
        Assert.True(after.Cost > before.Cost);
        Assert.Equal(before, Catalog.Evaluate(Kind.Jet, Catalog.Default(Kind.Jet)));
    }

    [Fact]
    public void StacksAreBilledByQuantityAndCapacityIsEnforced()
    {
        Mount Box(int count) => new("bay", "bay-2", 1, [new("bundle", "supply-3", count, [])]);
        var one = Catalog.Evaluate(Kind.Transport, [Box(1)]);
        var more = Catalog.Evaluate(Kind.Transport, [Box(5)]);
        var supply = Catalog.Get("supply-3");
        Assert.Equal(one.Cost + 4 * supply.Price, more.Cost);
        Assert.Equal(one.Weight + 4 * supply.Weight, more.Weight);
        Assert.Equal(one.Reserve + 4 * supply.Capacity, more.Reserve);
        Assert.Throws<ArgumentException>(() => Catalog.Evaluate(Kind.Transport, [Box(99)]));
        Assert.Throws<ArgumentException>(() => Catalog.Evaluate(Kind.Transport, [Box(int.MaxValue)]));
    }

    [Fact]
    public void RejectsUntrustedTreesIncludingCrossBranchDuplicateIds()
    {
        Mount pack = new("pack", "pack-1", 1, [new("shared", "pouch-1", 1, [])]);
        Mount radio = new("radio", "radio-2", 1, [new("shared", "relay-1", 1, [])]);
        void Reject(params Mount[] mounts) =>
            Assert.Throws<ArgumentException>(() => Catalog.Evaluate(Kind.Infantry, mounts));
        Reject(null!);
        Reject([null!]);
        Reject(pack with { Children = null! });
        Reject(pack with { Id = "invalid/id" });
        Reject(pack with { Part = null! });
        Reject(pack with { Count = 0 });
        Reject(pack with { Count = 2 });
        Reject(pack, radio);
        Reject(pack, pack);
        Reject(pack with { Part = "unknown-1" });
        Reject(pack with { Part = "bay-2", Children = [] });
        Reject(pack with { Children = [radio] });
        Reject(pack with { Children = [new("p", "radio-1", 1, [])] });
        Assert.Throws<ArgumentException>(() => Catalog.Evaluate((Kind)100, []));
    }
}
