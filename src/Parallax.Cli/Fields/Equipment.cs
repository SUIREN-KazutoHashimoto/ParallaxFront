using Parallax.Adapters;
using Parallax.Adapters.Fields;
using Parallax.App;
using Parallax.App.Fields;
using Parallax.Core.Fields;

namespace Parallax.Cli;

internal static partial class Program
{
    private static object Charges(FieldScenario draft)
    {
        var types = draft.UnitCatalog.ToDictionary(t => t.Id, StringComparer.Ordinal);
        var teams = draft.Teams.Select(t =>
        {
            int budget = FieldGear.Budget(t), spent = FieldGear.Spent(draft, t.Id);
            return new { t.Id, budget, spent, remaining = budget - spent };
        }).ToArray();
        var units = draft.Roster.Select(u => new
        {
            u.Id, u.Team, u.Type, body = FieldGear.BaseCost(types[u.Type].ShapeId),
            parts = FieldGear.Cost(FieldGear.Loadout(u)), total = FieldGear.Cost(u, types[u.Type]),
            equipment = FieldGear.Loadout(u), chart = FieldGear.HasChart(u),
            regularDelay = FieldGear.DeliveryDelay(u, "collect"), bonusDelay = FieldGear.DeliveryDelay(u, "bonus")
        }).ToArray();
        return new { draft.ScenarioId, teams, units, catalog = FieldGear.Parts };
    }

    private static object Refit(Dictionary<string,string> opts, bool budget)
    {
        var draft = ReadInput(() => FieldLibrary.Read(Required(opts, "--scenario")));
        string output = Required(opts, "--out");
        var editor = new FieldEditor(draft);
        if (budget)
        {
            string id = Required(opts, "--team");
            var team = draft.Teams.SingleOrDefault(t => t.Id == id)
                ?? throw new ValidationError("TEAM", "Unknown team.");
            editor.PutTeam(team with { Budget = Number(opts, "--limit", -1) });
        }
        else
        {
            string id = Required(opts, "--unit"), path = Required(opts, "--socket"), part = Required(opts, "--part");
            var unit = draft.Roster.SingleOrDefault(u => u.Id == id)
                ?? throw new ValidationError("UNIT_UNKNOWN", "Unknown unit.");
            try
            {
                editor.PutUnit(unit with { Equipment = FieldGear.Swap(FieldGear.Loadout(unit), path, part) });
            }
            catch (ArgumentException) { throw new ValidationError("EQUIPMENT", "Unknown or incompatible part or socket."); }
        }
        FieldLibrary.WriteNew(output, FieldValidator.Validate(editor.Draft));
        return Charges(editor.Draft);
    }
}
