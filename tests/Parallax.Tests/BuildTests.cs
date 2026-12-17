namespace Parallax.Tests;

public class BuildTests
{
    [Fact]
    public void ProductPacksRemainSeparateFromReferenceData()
    {
        var root = AppContext.BaseDirectory;
        var shipped = Path.Combine(root, "content/mods/pf.base/scenarios/boundary.json");
        var fixture = Path.Combine(root, "fixtures/p0/boundary.json");
        Assert.Equal(File.ReadAllBytes(fixture), File.ReadAllBytes(shipped));
        Assert.True(File.Exists(Path.Combine(root, "examples/mods/example.latebell/manifest.json")));
        Assert.False(Directory.Exists(Path.Combine(root, "content/fixtures")));
    }
}
