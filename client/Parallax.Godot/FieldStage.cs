using System.Collections.Immutable;
using Parallax.Core.Fields;

namespace Parallax.Client;

// The renderer gets static geography and public art only. The match directory, roster,
// policies, assignments, pending deliveries and equipment trees do not belong to the landscape.
internal sealed record FieldTerrain(FieldMap Map, Lighting Environment, int Seed, ImmutableArray<bool> Ground,
    bool Temperate)
{
    internal static FieldTerrain From(FieldScenario s) => new(s.Map, s.Environment, s.Generation.Seed, s.Regions.Ground,
        s.UnitCatalog.Any(t => t.ShapeId is "infantry" or "carrier" or "tank" or "jet" or "ship"));
}
internal sealed record FieldStage(FieldTerrain Land, ImmutableArray<UnitType> Types,
    (string Id, string Color)[] Paint)
{
    internal static FieldStage From(FieldScenario s) => new(FieldTerrain.From(s), s.UnitCatalog,
        [.. s.Teams.Select(t => (t.Id, t.Color))]);
}
internal sealed record EditOverlay(Regions Regions, ImmutableArray<FieldSlot> Slots);
