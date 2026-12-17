using Parallax.Adapters;
using Parallax.Adapters.Fields;
using Parallax.App;
using Parallax.App.Fields;
using Parallax.Core;
using Parallax.Core.Fields;

namespace Parallax.Tests;

public sealed class ArenaIntegrationTests
{
    private static FieldLibrary Library(Sandbox box) => new(Sandbox.Input("content"), box.At("home"));
    private static bool Receipt(SurveyEvent e) => e.Reason.StartsWith("arena-", StringComparison.Ordinal);

    [Fact]
    public void TenKitsCoverAllSixtyPartsAndLeaveOtherSocketsAlone()
    {
        var rig = FieldGear.Swap(FieldGear.Swap(FieldGear.Default, "link", "courier"), "trim", "pennant");
        rig = FieldGear.Swap(rig, "trim/badge", "sun");
        Assert.Null(ArenaGear.Profile(rig));
        Assert.Equal(111, FieldGear.Parts.Length);
        Assert.Equal(10, ArenaGear.PresetCount);
        HashSet<string> used = [];
        for (int i = 0; i < ArenaGear.PresetCount; i++)
        {
            var fitted = ArenaGear.Preset(rig, i);
            Assert.True(FieldGear.Valid(fitted));
            Assert.NotNull(ArenaGear.Profile(fitted));
            var terminal = Assert.IsType<GearNode>(fitted.At("arena"));
            var deck = Assert.IsType<GearNode>(terminal.At("deck"));
            var charm = Assert.IsType<GearNode>(deck.At("charm"));
            var parts = terminal.Children.Add(terminal).Add(charm);
            Assert.Equal(6, parts.Length);
            Assert.Equal(FieldGear.Cost(rig) + parts.Sum(p => FieldGear.Spec(p.Part).Price), FieldGear.Cost(fitted));
            foreach (var part in parts)
            {
                Assert.True(used.Add(part.Part), part.Part);
                Assert.NotEmpty(ArenaGear.Name(part.Part));
                Assert.NotEmpty(ArenaGear.Description(part.Part));
            }
            Assert.Equal(JsonData.Text(rig), JsonData.Text(FieldGear.Swap(fitted, "arena", "none")));
        }
        Assert.Equal(ArenaGear.Parts.Select(p => p.Id).Order(), used.Order());
        Assert.Equal(6, ArenaGear.Parts.GroupBy(p => p.Slot).Count());
        Assert.All(ArenaGear.Parts.GroupBy(p => p.Slot), group => Assert.Equal(10, group.Count()));
    }

    [Fact]
    public void TheFourthLevelCountsTowardsTheBudgetAndSurvivesParentSwapsAndUndo()
    {
        var field = Course();
        var unit = field.Roster.Single(u => u.Id == "Aster");
        var kit = FieldGear.Loadout(unit);
        var swapped = FieldGear.Swap(FieldGear.Swap(kit, "arena", "arena-10"), "arena/deck", "deck-10");
        Assert.Equal(kit.At("arena")!.At("deck")!.At("charm"), swapped.At("arena")!.At("deck")!.At("charm"));
        var full = FieldGear.Swap(swapped, "arena/deck/charm", "charm-10");
        var bare = FieldGear.Swap(full, "arena/deck/charm", "none");
        var price = FieldGear.Spec("charm-10").Price;
        Assert.True(price > 0);
        Assert.Equal(price, FieldGear.Cost(full) - FieldGear.Cost(bare));
        Assert.Throws<ArgumentException>(() => FieldGear.Swap(full, "arena/deck/charm", "mind-10"));
        var editor = new FieldEditor(field);
        editor.PutUnit(unit with { Equipment = bare });
        int cost = FieldGear.Spent(editor.Draft, "A") + price;
        var team = field.Teams.Single(t => t.Id == "A");
        editor.PutTeam(team with { Budget = cost - 1 });
        var before = editor.Draft;
        var equipped = unit with { Equipment = full };
        Assert.Equal("BUDGET", Assert.Throws<ValidationError>(() => editor.PutUnit(equipped)).Code);
        Assert.Same(before, editor.Draft);
        var invalid = before with { Roster = [.. before.Roster.Select(u => u.Id == equipped.Id ? equipped : u)] };
        Assert.Equal("BUDGET", Assert.Throws<ValidationError>(() => FieldValidator.Validate(invalid)).Code);
        Assert.Throws<ArgumentException>(() => SurveyBoard.Initial(invalid));
        editor.PutTeam(team with { Budget = cost });
        editor.PutUnit(equipped);
        Assert.True(editor.CanPlay);
        Assert.Equal(cost, FieldGear.Spent(editor.Draft, "A"));
        editor.Undo();
        Assert.Equal(cost - price, FieldGear.Spent(editor.Draft, "A"));
        editor.Redo();
        Assert.Equal(cost, FieldGear.Spent(editor.Draft, "A"));
    }

    [Fact]
    public void BuiltInArenaPreservesOwnersAndBothKindsOfPointsBalance()
    {
        using var box = new Sandbox();
        var library = Library(box);
        var content = library.BuiltIn("arena");
        var s = content.Draft;
        Assert.Equal("arena", s.ScenarioId);
        Assert.Equal(2, s.Teams.Length);
        Assert.Equal(18, s.Roster.Length);
        Assert.All(s.Teams, t =>
        {
            Assert.Equal(9, s.Roster.Where(u => u.Team == t.Id).Select(u => u.Type).Distinct().Count());
            Assert.True(FieldGear.Spent(s, t.Id) <= FieldGear.Budget(t));
        });
        Assert.All(s.Roster, u => Assert.NotNull(ArenaGear.Profile(FieldGear.Loadout(u))));
        var path = box.At("arena.json");
        FieldLibrary.WriteNew(path, s);
        var restored = library.LoadSnapshot(FieldLibrary.Read(path));
        Assert.Equal(JsonData.Text(content.Lock), JsonData.Text(restored.Lock));
        Assert.Equal(JsonData.Text(s), JsonData.Text(restored.Draft));

        var match = new FieldSession(restored);
        match.Finish();
        Assert.NotNull(match.Result);
        Assert.Contains(match.Events, e => e.Reason == "point" && e.Points > 0);
        Assert.Contains(match.Events, e => Receipt(e) && e.Points > 0);
        foreach (var unit in match.State.Units)
        {
            var receipts = match.Events.Where(e => Receipt(e) && e.UnitId == unit.Id).ToArray();
            Assert.NotEmpty(receipts);
            Assert.All(receipts, e =>
            {
                Assert.Equal(unit.Team, e.TeamId);
                Assert.True(e.Tick > 0 && e.Tick % 30 == 0);
                Assert.Null(e.NoticeId);
                Assert.Null(e.TaskId);
            });
            Assert.Equal(receipts.Sum(e => e.Points), unit.Arena!.Points);
            Assert.Equal(unit.Arena.Knockouts * ArenaReferee.Award, unit.Arena.Points);
        }
        foreach (var team in match.State.Teams)
        {
            int regular = match.Events.Where(e => e.TeamId == team.Id && e.Reason == "point").Sum(e => e.Points);
            int arena = match.State.Units.Where(u => u.Team == team.Id).Sum(u => u.Arena!.Points);
            Assert.Equal(team.Score, regular + arena);
        }
    }

    // Aster has only a terminal. Its teammate has only the ordinary assignment equipment.
    private static FieldScenario Course(bool changeOther = false)
    {
        var field = FieldGenerator.Empty(12, 12);
        var terminal = ArenaGear.Preset(new("rig", []), 0);
        var other = ArenaGear.Preset(new("rig", []), changeOther ? 9 : 1);
        return field with
        {
            TimeLimitSeconds = 9, ScoreRule = new(1, 2, 100, "share"),
            Roster =
            [
                new("Opal", "B", "rover", new(changeOther ? 9 : 7, 1, 6), true, 0, Equipment: other),
                new("Fern", "A", "rover", new(2, 1, 2), true, 0),
                new("Aster", "A", "rover", new(4, 1, 1), true, 0, Equipment: terminal)
            ],
            Tasks = [new("Cliff", "collect", "ground", 11, 11, 5)]
        };
    }

    // Equipment and headings are sent to the renderer separately from the public JSON.
    private static string Visible(SurveyView view) => JsonData.Text(new { view, view.Equipment, view.Headings });

    [Fact]
    public void ACardUsesOnlyLocalInputsAndEachMailboxRemainsPrivate()
    {
        using var box = new Sandbox();
        var content = Library(box).BuiltIn("integrated");
        var first = new FieldSession(content.Edit(Course()));
        var second = new FieldSession(content.Edit(Course(true)));
        var self = new Audience(Perspective.Unit, "Aster");
        var ally = new Audience(Perspective.Unit, "Fern");
        var team = new Audience(Perspective.Team, "A");
        foreach (var game in new[] { first, second })
        {
            game.Play();
            game.Advance(TimeSpan.FromMilliseconds(2900));
            Assert.Equal(29, game.Tick);
            Assert.DoesNotContain(game.Events, Receipt);
            Assert.Empty(game.Observe(new(Perspective.All)).Opponents);
        }
        Assert.Equal(Visible(first.Observe(self)), Visible(second.Observe(self)));
        Assert.Equal(Visible(first.Observe(team)), Visible(second.Observe(team)));
        Assert.NotEqual(Visible(first.Observe(new(Perspective.All))), Visible(second.Observe(new(Perspective.All))));

        foreach (var game in new[] { first, second })
        {
            game.Advance(TimeSpan.FromMilliseconds(100));
            var all = game.Observe(new(Perspective.All));
            var side = game.Observe(team);
            var player = game.Observe(self);
            var friend = game.Observe(ally);
            Assert.Equal([2, -1, 0], all.Opponents.ToArray());
            Assert.DoesNotContain("opponents", JsonData.Text(all));
            Assert.Empty(side.Opponents);
            Assert.Empty(player.Opponents);
            Assert.Empty(friend.Opponents);
            Assert.Contains(all.History, e => Receipt(e) && e.UnitId == "Opal");
            Assert.Equal(["Aster", "Fern"], side.Units.Select(u => u.Id));
            Assert.DoesNotContain("Opal", Visible(side));
            Assert.DoesNotContain("Opal", Visible(player));
            Assert.DoesNotContain("Cliff", Visible(player));
            Assert.Equal("Cliff", Assert.Single(friend.OpenTasks).Id);
            Assert.DoesNotContain(friend.History, Receipt);
            Assert.Null(Assert.Single(friend.Units).Arena);
            Assert.Null(ArenaGear.Profile(Assert.Single(friend.Equipment)));
            var own = Assert.Single(player.Units);
            Assert.Empty(own.Known);
            Assert.Null(own.TargetId);
            Assert.Contains(player.History, Receipt);
            Assert.Equal(all.History.Where(e => Receipt(e) && e.UnitId == own.Id).Select(e => e with { Sequence = 0 }),
                player.History.Where(Receipt).Select(e => e with { Sequence = 0 }));
            Assert.Equal(own.Arena, all.Units.Single(u => u.Id == own.Id).Arena);
            Assert.NotNull(ArenaGear.Profile(Assert.Single(player.Equipment)));
        }
        var card = Assert.Single(first.Observe(self).Units).Arena!.LastCard;
        Assert.InRange(card, 1, 4);
        Assert.Equal(card, Assert.Single(second.Observe(self).Units).Arena!.LastCard);
    }

    [Fact]
    public void HiddenAssignmentsPositionsAndRosterOrderRemainPrivateAcrossLiveRounds()
    {
        using var box = new Sandbox();
        var content = Library(box).BuiltIn("integrated");
        var source = Course();
        var changed = source with
        {
            // Changing the opponent's ID also reverses the order of the two terminal receipts.
            Roster = [.. source.Roster.Select(u => u.Team == "A" ? u : u with
            {
                Id = "Acorn", Position = new(9, 1, 3),
                Equipment = FieldGear.Swap(FieldGear.Loadout(u), "trim", "stripe")
            })],
            Tasks = [new("Grove", "bonus", "ground", 8, 10, 9)]
        };
        var baseline = new FieldSession(content.Edit(source));
        var variant = new FieldSession(content.Edit(changed));
        var self = new Audience(Perspective.Unit, "Aster");
        baseline.Play();
        variant.Play();
        for (int tick = 1; tick <= 90; tick++)
        {
            baseline.Advance(TimeSpan.FromMilliseconds(100));
            variant.Advance(TimeSpan.FromMilliseconds(100));
            Assert.Equal(tick, baseline.Tick);
            Assert.Equal(Visible(baseline.Observe(self)), Visible(variant.Observe(self)));
        }
        Assert.NotNull(baseline.Result);
        Assert.Equal(3, variant.Observe(self).History.Count(Receipt));
        Assert.NotEqual(Visible(baseline.Observe(new(Perspective.All))), Visible(variant.Observe(new(Perspective.All))));
    }

    [Theory]
    [InlineData(29)]
    [InlineData(30)]
    [InlineData(31)]
    public void ReadinessIsInclusiveAndTeammatesNeverPlayEachOther(int ready)
    {
        using var box = new Sandbox();
        var source = Course();
        var roster = source.Roster.Select(u => u.Team == "B"
            ? u with { ReadyTick = ready }
            : u with { Equipment = ArenaGear.Preset(new("rig", []), 2) });
        var game = new FieldSession(Library(box).BuiltIn("integrated").Edit(source with { Roster = [.. roster] }));
        game.Play();
        game.Advance(TimeSpan.FromSeconds(3));
        if (ready > 30)
        {
            // Only the two teammates are ready. No action or cost is due for either one.
            var byes = game.Events.Where(Receipt).ToArray();
            Assert.Equal(["Aster", "Fern"], byes.Select(e => e.UnitId).Order());
            Assert.All(byes, e => Assert.Equal("arena-bye", e.Reason));
            Assert.All(game.State.Units, u =>
            {
                var start = game.InitialState.Units.Single(v => v.Id == u.Id).Arena!;
                var current = u.Arena!;
                Assert.Equal((start.Hp, start.Energy, 0, 0), (current.Hp, current.Energy, current.Points, current.LastCard));
                if (u.Team == "B") Assert.Equal(start, current);
            });
            game.Advance(TimeSpan.FromSeconds(3));
        }
        // With one opposing terminal exactly one teammate plays, including at the readiness boundary.
        Assert.Equal("A", Assert.Single(game.State.Units, u => u.Arena!.LastCard == 0).Team);
        Assert.Contains(game.Events, e => Receipt(e) && e.Tick == game.Tick && e.UnitId == "Opal" && e.Reason != "arena-bye");
    }

    [Fact]
    public void ReorderedRosterReplayAndBranchRestoreTheSameRoundAcrossCheckpoints()
    {
        using var box = new Sandbox();
        var content = Library(box).BuiltIn("integrated");
        var s = Course();
        var reference = new FieldSession(content.Edit(s));
        var states = new List<SurveyState> { reference.State };
        reference.Committed += frame => states.Add(frame.State);
        reference.Finish();
        var game = new FieldSession(content.Edit(s with { Roster = [.. s.Roster.Reverse()] }));
        var recording = new FieldRecording(box.At("match"), game);
        game.Finish();
        recording.Commit();
        var parent = FieldRecording.Verify(recording.Target);
        Assert.Equal(reference.Events, parent.Events);
        var replay = parent.Replay();
        foreach (int tick in new[] { 90, 29, 30, 31, 60, 59, 0, 61, 89, 59 })
        {
            replay.Seek(tick);
            Assert.True(FieldSession.SameState(states[tick], replay.State));
            var published = replay.Observe(new(Perspective.All)).Opponents;
            if (tick >= 30) Assert.Equal([2, -1, 0], published.ToArray());
            else Assert.Empty(published);
            var view = replay.Observe(new(Perspective.Unit, "Aster"));
            Assert.All(view.History, e => Assert.True(e.Tick <= tick));
            Assert.Equal(tick >= 30, view.History.Any(Receipt));
        }
        FieldRecording.Branch(replay, 59, "A", "bonus", box.At("child"));
        var child = FieldRecording.Verify(box.At("child"));
        Assert.Equal(parent.Id, child.Origin!.ParentId);
        Assert.InRange(child.Origin.RestoredTick, 30, 59);
        Assert.Equal(60, FieldRecording.Compare(parent, child).FirstDifferentTick);
        Assert.Equal(59, replay.Tick);
        var fork = child.Replay();
        fork.Seek(59);
        Assert.True(FieldSession.SameState(replay.State, fork.State));
        fork.SingleStep();
        Assert.Equal("bonus", fork.State.Teams.Single(t => t.Id == "A").Policy);
        Assert.Contains(fork.Observe(new(Perspective.Unit, "Aster")).History, e => e.Tick == 60 && Receipt(e));
        Assert.True(FieldSession.SameState(states[^1], FieldRecording.Verify(recording.Target).State));
    }

    [Fact]
    public void AnUnmodifiedExerciseRetainsTheP5StateAndLedgerBytes()
    {
        // SHA-256 from an unedited pf-0.3.0-p5.1 exercise. The checks cover ticks 0, 10, ... 560.
        using var box = new Sandbox();
        var game = new FieldSession(Library(box).BuiltIn("exercise"));
        var recording = new FieldRecording(box.At("exercise"), game);
        game.Finish();
        recording.Commit();
        string Hash(string file) => JsonData.Digest(File.ReadAllBytes(Path.Combine(recording.Target, file)));
        Assert.Equal("6b25a10b3dd607d7bfddb730b06e37eeab4b24be4f362251162950db17fabce9", Hash("initial.json"));
        Assert.Equal("8f0cd7341f87f5e3d3bd756a622272e5037e5b21c93b8c9945b63445ee7d040a", Hash("checks.ndjson"));
        Assert.Equal("016f6c36656c23c5615db6d8dcb2066ad63294b9f384fa7de0e76725126aa748", Hash("events.ndjson"));
        Assert.All(game.State.Units, u => Assert.Null(u.Arena));
        Assert.DoesNotContain(game.Events, Receipt);
    }
}
