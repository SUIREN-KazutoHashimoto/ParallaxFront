using System.Collections.Immutable;

namespace Parallax.App;

public sealed record PackRef(string Id, string Version);
public sealed record Entry(string Kind, string Id, string File);
public sealed record Manifest(int ModApi, string Id, string Version, string Name,
    ImmutableArray<PackRef> Requires, ImmutableArray<Entry> Content);
public sealed record Profile(int ProfileVersion, ImmutableArray<PackRef> Enabled, string Scenario, string Palette);
public sealed record Palette(string TeamA, string TeamB, string Marker);
public sealed record LockedPack(string Id, string Version, string Sha256);
public sealed record ContentLock(int LockVersion, ImmutableArray<LockedPack> Packs, string Scenario, string Palette);

/// <summary>All bytes needed for a recording come from the same validated read as the selected definitions.</summary>
public sealed record MatchContent(ContentLock Lock, ImmutableDictionary<string, ImmutableArray<byte>> Files,
    ScenarioDraft Draft, Palette Palette);

public interface IContentSource
{
    MatchContent Resolve(Profile profile);
}

public sealed class Preparation(MatchContent initial)
{
    public MatchContent Content { get; private set; } = initial;
    public ScenarioDraft Draft { get; private set; } = initial.Draft;

    public void Select(IContentSource source, Profile profile)
    {
        var candidate = source.Resolve(profile);
        Content = candidate;
        Draft = candidate.Draft;
    }

    public void Place(string unitId, int x) => Draft = Draft.Place(unitId, x);
    public void Reset() => Draft = Content.Draft;
}
