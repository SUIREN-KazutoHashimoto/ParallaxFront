using System.Collections.Immutable;
using Parallax.Adapters;
using Parallax.App;

namespace Parallax.Tests;

public sealed class ModLimitTests : IDisposable
{
    // Keep the SDK's published limits independent of the production constants.
    private const int MiB = 1024 * 1024;
    private const string Base = "pf.base";
    private const string Version = "1.0.0";
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("pf-limits-");

    public void Dispose() => root.Delete(recursive: true);

    private MatchContent Resolve(params string[] ids)
    {
        if (ids.Length == 0) ids = [Base];
        var enabled = ids.Select(id => new PackRef(id, Version)).ToImmutableArray();
        return new PackResolver(root.FullName).Resolve(new Profile(1, enabled, "pf.base:boundary", "pf.base:p0"));
    }

    private void Reject(params string[] ids) =>
        Assert.Equal("SIZE", Assert.Throws<ValidationError>(() => Resolve(ids)).Code);

    // The base pack declares the scenario plus the requested palettes.
    private string WritePack(string id = Base, int palettes = 1)
    {
        string dir = Path.Combine(root.FullName, id);
        Directory.CreateDirectory(Path.Combine(dir, "palettes"));
        var entries = ImmutableArray.CreateBuilder<Entry>();
        if (id == Base)
        {
            const string scenario = "scenarios/boundary.json";
            Directory.CreateDirectory(Path.Combine(dir, "scenarios"));
            File.Copy(Path.Combine(AppContext.BaseDirectory, "content/mods/pf.base", scenario),
                Path.Combine(dir, scenario), overwrite: true);
            entries.Add(new("scenario", "boundary", scenario));
        }
        for (int i = 0; i < palettes; i++)
        {
            string path = $"palettes/p{i}.json";
            File.WriteAllBytes(Path.Combine(dir, path), JsonData.Write(new Palette("#001122", "#334455", "#667788")));
            entries.Add(new("palette", $"p{i}", path));
        }
        var manifest = new Manifest(1, id, Version, id, id == Base ? [] : [new(Base, Version)], entries.ToImmutable());
        File.WriteAllBytes(Path.Combine(dir, "manifest.json"), JsonData.Write(manifest));
        return dir;
    }

    // Trailing whitespace is valid JSON. Stream it in small chunks without large fixture buffers.
    private static void PadTo(string path, int length)
    {
        using var file = File.Open(path, FileMode.Append, FileAccess.Write);
        Span<byte> spaces = stackalloc byte[8192];
        spaces.Fill((byte)' ');
        while (file.Length < length)
            file.Write(spaces[..(int)Math.Min(spaces.Length, length - file.Length)]);
        Assert.Equal(length, file.Length);
    }

    [Theory]
    [InlineData("manifest.json", 64 * 1024)]
    [InlineData("palettes/p0.json", 4 * MiB)]
    public void FileLimitIncludesLastByte(string file, int limit)
    {
        var path = Path.Combine(WritePack(), file);
        PadTo(path, limit);
        Assert.Equal(limit, Resolve().Files[$"{Base}/{file}"].Length);
        PadTo(path, limit + 1);
        Reject();
    }

    [Fact]
    public void DeclarationLimitCountsEveryKind()
    {
        WritePack(palettes: 127);
        Assert.Equal(129, Resolve().Files.Count); // 128 declarations plus the manifest.
        WritePack(palettes: 128);
        Reject();
    }

    [Fact]
    public void PackLimitIncludesTransitiveDependencies()
    {
        WritePack();
        string[] ids = Enumerable.Range(1, 64).Select(i => $"test.pack{i}").ToArray();
        foreach (string id in ids) WritePack(id);
        Assert.Equal(64, Resolve(ids[..63]).Lock.Packs.Length);
        Reject(ids); // 64 enabled plus the required base.
    }

    private string WriteSizedPack(string id, int bytes)
    {
        var dir = WritePack(id, palettes: 8);
        var files = Directory.GetFiles(dir, "*", SearchOption.AllDirectories);
        int remaining = bytes - files.Sum(f => (int)new FileInfo(f).Length);
        for (int i = 0; i < 8; i++)
        {
            string path = Path.Combine(dir, $"palettes/p{i}.json");
            int extra = remaining / (8 - i);
            PadTo(path, (int)new FileInfo(path).Length + extra);
            remaining -= extra;
        }
        return Path.Combine(dir, "palettes/p7.json");
    }

    [LargeModFact]
    public void PackBytesIncludeManifest()
    {
        var last = WriteSizedPack(Base, 32 * MiB);
        Assert.Equal(32 * MiB, Resolve().Files.Values.Sum(file => file.Length));
        File.AppendAllText(last, " ");
        Reject();
    }

    [LargeModFact]
    public void CollectionLimitIsIndependentOfPackLimit()
    {
        // Each pack stays below 32 MiB even after the extra byte.
        string[] ids = [Base, "test.a", "test.b", "test.c", "test.d"];
        foreach (string id in ids[..4]) WriteSizedPack(id, 30 * MiB);
        string last = WriteSizedPack(ids[4], 8 * MiB);
        Assert.Equal(128 * MiB, Resolve(ids).Files.Values.Sum(file => file.Length));
        File.AppendAllText(last, " ");
        Reject(ids);
    }

    public sealed class LargeModFactAttribute : FactAttribute
    {
        public LargeModFactAttribute()
        {
            if (Environment.GetEnvironmentVariable("PF_LARGE_MOD_TESTS") != "1")
                Skip = "Set PF_LARGE_MOD_TESTS=1 to exercise the aggregate byte limits.";
        }
    }
}
