using Godot;
using Parallax.Adapters;
using Parallax.App;

namespace Parallax.Client;

internal sealed record ProfileChoice(string Title, string Path, PackResolver Source)
{
    public Profile Read() => PackResolver.LoadProfile(Path);
    public MatchContent Resolve() => Source.Resolve(Read());
}

internal sealed class Library
{
    private readonly string shipped;
    public Parallax.Adapters.Fields.FieldLibrary Fields =>
        new(Path.Combine(shipped, "content"), UserRoot);
    public string UserRoot { get; }
    public string Mods => Path.Combine(UserRoot, "mods");
    public string Profiles => Path.Combine(UserRoot, "profiles");
    public string Matches => Path.Combine(UserRoot, "matches");
    public string Record(Guid id) => Path.Combine(Matches, id.ToString("N"));
    public PackResolver Installed => new(Mods, Path.Combine(shipped, "content/mods"));
    public ProfileChoice Standard => new("標準", Path.Combine(shipped, "content/profiles/boundary.json"), Installed);
    public ProfileChoice LateBell => new("Late Bell", Path.Combine(shipped, "examples/profiles/late-bell.json"),
        new PackResolver(Path.Combine(shipped, "examples/mods"), Path.Combine(shipped, "content/mods")));

    public Library(string? userRoot)
    {
        UserRoot = userRoot ?? Product.UserDirectory;
        shipped = OS.HasFeature("editor")
            ? ProjectSettings.GlobalizePath("res://.godot/mono/temp/bin/Debug")
            : Path.Combine(Path.GetDirectoryName(OS.GetExecutablePath())!,
                OS.HasFeature("windows") ? "data_Parallax.Godot_windows_x86_64" : "data_Parallax.Godot_linuxbsd_x86_64");
    }

    public void EnsureFolders()
    {
        Directory.CreateDirectory(Mods);
        Directory.CreateDirectory(Profiles);
        Directory.CreateDirectory(Matches);
    }

    public IEnumerable<ProfileChoice> ProfilesAvailable()
    {
        yield return Standard;
        yield return LateBell;
        if (!Directory.Exists(Profiles)) yield break;
        BoundedFiles.NoLinks(Profiles);
        foreach (var path in Directory.EnumerateFiles(Profiles, "*.json").Order(StringComparer.Ordinal))
            yield return new(Ui.Short(Path.GetFileNameWithoutExtension(path), 36), path, Installed);
    }

    public IEnumerable<string> Records()
    {
        if (!Directory.Exists(Matches)) return [];
        BoundedFiles.NoLinks(Matches);
        return Directory.EnumerateDirectories(Matches)
            .Where(d => !Path.GetFileName(d).Contains(".partial-", StringComparison.Ordinal) && File.Exists(Path.Combine(d, "match.json")))
            .OrderByDescending(Directory.GetLastWriteTimeUtc);
    }
}
