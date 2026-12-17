using Parallax.Adapters.Fields;
using Parallax.App;
using Parallax.App.Fields;
using Parallax.Core;
using Parallax.Core.Fields;

namespace Parallax.Cli;

internal static partial class Program
{
    private static object ArenaKits() => new
    {
        periodTicks = ArenaReferee.Period, koPoints = ArenaReferee.Award,
        parts = ArenaGear.Parts.Select(p => new
        {
            p.Id, p.Slot, p.Price, p.Sockets, name = ArenaGear.Name(p.Id), effect = ArenaGear.Description(p.Id)
        }).Concat(CargoGear.Parts.Select(p => new
        {
            p.Id, p.Slot, p.Price, p.Sockets, name = CargoGear.Name(p.Id), effect = CargoGear.Description(p.Id)
        })),
        cargo = Enumerable.Range(0, CargoGear.PresetCount).Select(i =>
        {
            var kit = CargoGear.Preset(new GearNode("rig", []), i);
            return new
            {
                number = i + 1, name = CargoGear.PresetName(i), price = FieldGear.Cost(kit),
                equipment = kit.At("pack"), profile = CargoGear.Profile(kit)
            };
        }),
        kits = Enumerable.Range(0, ArenaGear.PresetCount).Select(i =>
        {
            var kit = ArenaGear.Preset(new GearNode("rig", []), i);
            return new
            {
                number = i + 1, name = ArenaGear.PresetName(i), price = FieldGear.Cost(kit),
                equipment = kit.At("arena"), profile = ArenaGear.Profile(kit)
            };
        })
    };

    private static object FitKit(Dictionary<string, string> opts)
    {
        var draft = ReadInput(() => FieldLibrary.Read(Required(opts, "--scenario")));
        string id = Required(opts, "--unit"), output = Required(opts, "--out");
        var unit = draft.Roster.SingleOrDefault(u => u.Id == id) ?? throw new ValidationError("UNIT_UNKNOWN", "Unknown unit.");
        var loadout = FieldGear.Loadout(unit);
        if (!opts.ContainsKey("--kit") && !opts.ContainsKey("--pack"))
            throw new ValidationError("USAGE", "Specify --kit and/or --pack.");
        void Mount(string key, string socket, int count, Func<GearNode, int, GearNode> apply)
        {
            if (!opts.TryGetValue(key, out var selection)) return;
            if (selection == "none") loadout = FieldGear.Replace(loadout, socket, null);
            else
            {
                int number = Number(opts, key, 0);
                if (number < 1 || number > count)
                    throw new ValidationError("EQUIPMENT", $"Choose {key} from 1 to {count} or none.");
                loadout = apply(loadout, number - 1);
            }
        }
        Mount("--kit", "arena", ArenaGear.PresetCount, ArenaGear.Preset);
        Mount("--pack", "pack", CargoGear.PresetCount, CargoGear.Preset);
        var editor = new FieldEditor(draft);
        editor.PutUnit(unit with { Equipment = loadout });
        FieldLibrary.WriteNew(output, FieldValidator.Validate(editor.Draft));
        return Charges(editor.Draft);
    }

    private static object ArenaReport(string folder, Dictionary<string, string> opts)
    {
        var game = FieldRecording.Verify(folder);
        int tick = Number(opts, "--tick", checked((int)game.Tick));
        if (tick > game.Tick) throw new ValidationError("TICK", "Requested tick exceeds the verified match.");
        var replay = game.Replay();
        replay.Seek(tick);
        var view = replay.Observe(new(Perspective.All, null), 0);
        var participants = view.Units.Select((u, i) => new
        {
            u.Id, u.Team, profile = ArenaGear.Profile(view.Equipment[i]), state = u.Arena
        }).Where(p => p.state != null).ToArray();
        return new
        {
            verified = true, game.Scenario.ScenarioId, tick, round = tick / ArenaReferee.Period,
            teams = view.Teams.Select(t =>
            {
                var score = participants.Where(p => p.Team == t.Id).Sum(p => p.state!.Points);
                return new { t.Id, t.Score, survey = t.Score - score, arena = score };
            }),
            units = participants
        };
    }
}
