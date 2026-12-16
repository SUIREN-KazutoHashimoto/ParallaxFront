using Parallax.Adapters;
using Parallax.Adapters.Fields;
using Parallax.App.Fields;
using Parallax.Core;
using Parallax.Core.Fields;

namespace Parallax.Tests.Fields;

public sealed class EquipmentProjectionTests
{
    private static FieldScenario Course(bool changeTask = false, bool swapOthers = false)
    {
        var field = FieldGenerator.Empty(24, 24);
        var courier = FieldGear.Replace(FieldGear.Swap(FieldGear.Default, "link", "courier"),
            "trim", new("pennant", [new("wave", [])]));
        var regular = FieldGear.Replace(FieldGear.Swap(FieldGear.Default, "link/channel", "regular"),
            "trim", new("pennant", [new("sun", [])]));
        var silent = FieldGear.Swap(FieldGear.Swap(FieldGear.Default, "link", "none"), "trim", "stripe");
        return field with
        {
            TimeLimitSeconds = 5,
            UnitCatalog = [field.UnitCatalog.Single(t => t.Id == "rover") with { StepTicks = 1 }],
            // Neither draft order nor the first letter of the ID identifies a team.
            Roster =
            [
                new("Hill", "A", "rover", new(22, 1, 11), true, 0, Equipment: swapOthers ? silent : regular),
                new("Birch", "B", "rover", new(22, 1, 5), true, 0, Equipment: swapOthers ? regular : silent),
                new("Fern", "B", "rover", new(21, 1, 18), true, 0, ReadyTick: 40),
                new("Dune", "A", "rover", new(3, 1, 5), true, 2, Equipment: courier)
            ],
            Tasks =
            [
                new("Coast", "bonus", "ground", 11, 5, 0),
                new(changeTask ? "Brook" : "Grove", "collect", "ground", 7, changeTask ? 10 : 0, 4)
            ]
        };
    }

    // These two renderer arrays are intentionally excluded from the normal SurveyView JSON.
    private static string Visible(SurveyView view) => JsonData.Text(new { view, view.Equipment, view.Headings });

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void OnlyOwnDeliveryCanRevealTheChangedAssignmentOrAlterTheStep(bool changeTask, bool swapOthers)
    {
        using var box = new Sandbox();
        var content = new FieldLibrary(Sandbox.Input("content"), box.At("home")).BuiltIn("integrated");
        var baseline = new FieldSession(content.Edit(Course()));
        var variant = new FieldSession(content.Edit(Course(changeTask, swapOthers)));
        var own = new Audience(Perspective.Unit, "Dune");
        string task = changeTask ? "Brook" : "Grove";
        baseline.Play();
        variant.Play();

        // Public at tick 4. Dune's courier adds 12 ticks to its own 2-tick delay.
        for (int tick = 0; tick < 18; tick++)
        {
            var all = variant.Observe(new(Perspective.All));
            var team = variant.Observe(new(Perspective.Team, "A"));
            var view = variant.Observe(own);
            string visible = Visible(view);
            Assert.Equal(tick, view.Tick);
            Assert.Equal(Visible(baseline.Observe(own)), visible);
            Assert.DoesNotContain(task, visible);
            Assert.Equal(tick < 14 ? null : "Coast", Assert.Single(view.Units).TargetId);
            if (tick < 4) Assert.DoesNotContain(task, Visible(all));
            Assert.Equal(tick >= 4, all.OpenTasks.Any(t => t.Id == task));
            Assert.Equal(tick >= 4 && !swapOthers, team.OpenTasks.Any(t => t.Id == task));
            baseline.Advance(TimeSpan.FromMilliseconds(100));
            variant.Advance(TimeSpan.FromMilliseconds(100));
        }

        var self = Assert.Single(variant.Observe(own).Units);
        Assert.Equal("open:" + task, self.NoticeId);
        Assert.Equal(new Cell(7, 1, changeTask ? 6 : 4), self.Position);
        Assert.Equal(new Cell(7, 1, 4), Assert.Single(baseline.Observe(own).Units).Position);
        if (!changeTask) Assert.Equal(Visible(baseline.Observe(own)), Visible(variant.Observe(own)));
    }

    private static string[] SwitchAudiences(FieldSession match, FieldScenario source)
    {
        string Check(Audience audience, params string[] ids)
        {
            var view = match.Observe(audience);
            Assert.Equal(ids, view.Units.Select(u => u.Id));
            var expected = ids.Select(id => source.Roster.Single(u => u.Id == id).Equipment ?? FieldGear.Default);
            Assert.Equal(JsonData.Text(expected), JsonData.Text(view.Equipment));
            Assert.Equal(ids.Length, view.Headings.Length);
            Assert.All(view.Units, unit => Assert.All(unit.Known, n =>
            {
                Assert.Equal(unit.Id, n.Recipient);
                Assert.True(n.Due <= view.Tick);
            }));
            Assert.All(view.History, e =>
            {
                Assert.True(e.Tick <= view.Tick);
                if (e.UnitId != null) Assert.Contains(e.UnitId, ids);
            });
            return Visible(view);
        }

        return
        [
            Check(new(Perspective.All), "Birch", "Dune", "Fern", "Hill"),
            Check(new(Perspective.Unit, "Hill"), "Hill"),
            Check(new(Perspective.Team, "B"), "Birch", "Fern"),
            Check(new(Perspective.Unit, "Dune"), "Dune"),
            Check(new(Perspective.Team, "A"), "Dune", "Hill"),
            Check(new(Perspective.Unit, "Birch"), "Birch"),
            Check(new(Perspective.Unit, "Fern"), "Fern")
        ];
    }

    [Fact]
    public void ShuffledRecordingKeepsEachScopesEquipmentAndMailboxAcrossSeeks()
    {
        using var box = new Sandbox();
        var content = new FieldLibrary(Sandbox.Input("content"), box.At("home")).BuiltIn("integrated");
        var shuffled = Course();
        var ordered = shuffled with
        {
            Roster = [.. shuffled.Roster.OrderBy(u => u.Id, StringComparer.Ordinal)],
            Tasks = [.. shuffled.Tasks.Reverse()]
        };
        var live = new FieldSession(content.Edit(ordered));
        var forward = new Dictionary<long, string[]> { [0] = SwitchAudiences(live, ordered) };
        live.Committed += _ => forward.Add(live.Tick, SwitchAudiences(live, ordered));
        live.Finish();

        var match = new FieldSession(content.Edit(shuffled));
        var recording = new FieldRecording(box.At("course"), match);
        match.Finish();
        recording.Commit();
        var replay = FieldRecording.Verify(recording.Target).Replay();
        // Cross the tick-30 checkpoint in both directions. The closure at 22 reaches Dune at 36.
        foreach (int tick in new[] { 50, 3, 4, 30, 17, 18, 36, 35, 22, 0, 14, 13, 31, 18 })
        {
            replay.Seek(tick);
            Assert.Equal(forward[tick], SwitchAudiences(replay, ordered));
            var self = replay.Observe(new(Perspective.Unit, "Dune"));
            var team = replay.Observe(new(Perspective.Team, "A"));
            Assert.Equal(tick is >= 18 and < 36, self.OpenTasks.Any(t => t.Id == "Grove"));
            Assert.Equal(tick is >= 4 and < 22, team.OpenTasks.Any(t => t.Id == "Grove"));
            Assert.Empty(replay.Observe(new(Perspective.Unit, "Birch")).OpenTasks);
        }
    }
}
