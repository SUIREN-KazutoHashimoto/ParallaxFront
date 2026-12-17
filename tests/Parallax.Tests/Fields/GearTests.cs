using Parallax.Adapters;
using Parallax.App;
using Parallax.App.Fields;
using Parallax.App.Planning;
using Parallax.Core;
using Parallax.Core.Fields;
using Parallax.Tests.Planning;

namespace Parallax.Tests.Fields;

public sealed class GearTests
{
    private static GearNode Part(string id, params GearNode[] children) => new(id, [.. children]);

    // On the first tick B1 completes the task while A1 is still far away.
    private static FieldScenario Course(GearNode? gear = null, int delay = 0)
    {
        var field = FieldGenerator.Empty(12, 12);
        return field with
        {
            UnitCatalog = [field.UnitCatalog.Single(t => t.Id == "rover") with { StepTicks = 1 }],
            Roster = [new("A1", "A", "rover", new(1, 1, 1), false, delay, Equipment: gear),
                      new("B1", "B", "rover", new(10, 1, 1), true, 0)],
            Tasks = [new("Ridge", "collect", "ground", 9, 1, 0)],
            TimeLimitSeconds = 3
        };
    }

    private static FieldSession Play(Sandbox box, FieldScenario field)
    {
        var game = new FieldSession(PlacementTests.Automatic(box).Edit(field));
        game.Play();
        return game;
    }

    private static SurveyView[] OwnViews(FieldSession game) =>
        [game.Observe(new(Perspective.Unit, "A1")), game.Observe(new(Perspective.Team, "A"))];

    private static void CheckUninformed(SurveyView view)
    {
        Assert.Empty(view.OpenTasks);
        Assert.Equal("A", Assert.Single(view.Teams).Id);
        var self = Assert.Single(view.Units);
        Assert.Equal("A1", self.Id);
        Assert.Empty(self.Known);
        Assert.Null(self.TargetId);
        Assert.Null(self.NoticeId);
        Assert.Equal(new Cell(1, 1, 1), self.Position);
        Assert.DoesNotContain(view.History, e => e.TaskId != null || e.NoticeId != null || e.TeamId == "B");
        Assert.DoesNotContain("Ridge", JsonData.Text(view));
    }

    [Fact]
    public void ReplacingADescendantPreservesSiblingsAndRemovingAParentDropsItsWholeCost()
    {
        var original = FieldGear.Default;
        var trimmed = FieldGear.Replace(original, "trim", Part("pennant", Part("sun")));
        var updated = FieldGear.Replace(trimmed, "trim/badge", Part("wave"));
        var changed = FieldGear.Replace(updated, "link", Part("courier", Part("bonus")));
        var detached = FieldGear.Replace(changed, "link", null);
        Assert.Equal("sun", trimmed.At("trim")?.At("badge")?.Part);
        Assert.Equal("wave", changed.At("trim")?.At("badge")?.Part);
        Assert.Equal("all", original.At("link")?.At("channel")?.Part);
        Assert.Equal("bonus", changed.At("link")?.At("channel")?.Part);
        Assert.Equal("chart", detached.At("map")?.Part);
        Assert.Null(detached.At("link"));
        Assert.Null(original.At("trim"));
        Assert.Equal(15, FieldGear.Cost(original));
        Assert.Equal(20, FieldGear.Cost(updated));
        Assert.Equal(14, FieldGear.Cost(changed));
        Assert.Equal(9, FieldGear.Cost(detached));
        Assert.True(FieldGear.Valid(detached));
        Assert.Throws<ArgumentException>(() => FieldGear.Replace(detached, "link/channel", Part("all")));
        Assert.Throws<ArgumentException>(() => FieldGear.Replace(updated, "link/channel", Part("wave")));
        Assert.Throws<ArgumentException>(() => FieldGear.Replace(updated, "map/badge", null));
        var restored = FieldGear.Replace(detached, "link", changed.At("link"));
        Assert.Equal(JsonData.Text(changed), JsonData.Text(restored));
    }

    [Fact]
    public void SwappingKeepsCompatibleChildrenButDetachingDoesNotReinstallThem()
    {
        var tuned = FieldGear.Swap(FieldGear.Default, "link/channel", "regular");
        var swapped = FieldGear.Swap(tuned, "link", "courier");
        var unit = Course(swapped, delay: 2).Roster[0];
        Assert.Equal("regular", swapped.At("link")?.At("channel")?.Part);
        Assert.Equal(14, FieldGear.DeliveryDelay(unit, "collect"));
        Assert.Null(FieldGear.DeliveryDelay(unit, "bonus"));
        Assert.Null(FieldGear.DeliveryDelay(unit, "unknown"));
        var detached = FieldGear.Swap(swapped, "link", "none");
        var added = FieldGear.Swap(detached, "link", "radio");
        Assert.Null(added.At("link")?.At("channel"));
        Assert.Null(FieldGear.DeliveryDelay(unit with { Equipment = added }, "collect"));
        var badge = FieldGear.Replace(added, "trim", Part("pennant", Part("sun")));
        var stripe = FieldGear.Swap(badge, "trim", "stripe");
        Assert.Null(stripe.At("trim")?.At("badge"));
        Assert.Equal(11, FieldGear.Cost(stripe));
        Assert.Throws<ArgumentException>(() => FieldGear.Swap(stripe, "trim/badge", "wave"));
        Assert.Throws<ArgumentException>(() => FieldGear.Swap(stripe, "link", "unknown"));
        Assert.Throws<ArgumentException>(() => FieldGear.Swap(stripe, "link", "sun"));
    }

    [Fact]
    public void InvalidTreesAreRejectedBeforeTheyCanBePricedOrCommitted()
    {
        GearNode[] invalid =
        [
            Part("radio"), Part("rig", Part("unknown")), Part("rig", Part("regular")),
            Part("rig", Part("radio"), Part("courier")), Part("rig", Part("chart", Part("all"))),
            Part("rig", Part("radio", Part("wave"))), Part("rig", Part("pennant", Part("bonus"))),
            Part("rig", Part("radio", Part("all", Part("rig")))), new("rig", default),
            new("rig", [null!]), new(null!, [])
        ];
        var field = Course();
        var editor = new FieldEditor(field);
        foreach (var gear in invalid)
        {
            Assert.False(FieldGear.Valid(gear));
            var bad = field.Roster[0] with { Equipment = gear };
            var draft = field with { Roster = field.Roster.SetItem(0, bad) };
            Assert.Equal("EQUIPMENT", Assert.Throws<ValidationError>(() => editor.PutUnit(bad)).Code);
            Assert.Equal("EQUIPMENT", Assert.Throws<ValidationError>(() => PlacementRules.Requests(draft)).Code);
            Assert.Throws<ArgumentException>(() => SurveyBoard.Initial(draft));
            Assert.Same(field, editor.Draft);
            Assert.False(editor.CanUndo);
        }
    }

    [Fact]
    public void OmittingEquipmentAndBudgetPreservesLegacyJsonAndEveryFrame()
    {
        var field = Course(delay: 3);
        var legacy = field with { Teams = [.. field.Teams.Select(t => t with { Budget = null })] };
        var bytes = JsonData.Write(legacy);
        var loaded = FieldValidator.Validate(JsonData.Read<FieldScenario>(bytes));
        Assert.DoesNotContain("\"equipment\"", JsonData.Text(loaded));
        Assert.DoesNotContain("\"budget\"", JsonData.Text(loaded));
        Assert.Equal(bytes, JsonData.Write(loaded));
        Assert.All(loaded.Teams, t => Assert.Equal(FieldGear.LegacyBudget, FieldGear.Budget(t)));
        Assert.All(loaded.Roster, u => Assert.Null(u.Equipment));
        Assert.Equal(45, FieldGear.Spent(loaded, "A"));
        var explicitGear = loaded with
        {
            Teams = [.. loaded.Teams.Select(t => t with { Budget = FieldGear.LegacyBudget })],
            Roster = [.. loaded.Roster.Select(u => u with { Equipment = FieldGear.Default })]
        };
        var a = SurveyBoard.Initial(loaded);
        var b = SurveyBoard.Initial(explicitGear);
        Assert.Equal(JsonData.Text(a), JsonData.Text(b));
        for (int tick = 1; tick <= loaded.TimeLimitSeconds * FieldScenario.TickHz; tick++)
        {
            a = SurveyBoard.Step(loaded, a.State);
            b = SurveyBoard.Step(explicitGear, b.State);
            Assert.Equal(JsonData.Text(a), JsonData.Text(b));
        }
        Assert.NotNull(a.State.Result);
    }

    [Theory]
    [InlineData("", "no-chart")]
    [InlineData("link", "no-task")]
    [InlineData("link/channel", "no-task")]
    public void EmptyOrIncompleteLoadoutReceivesNeitherOpenNorClose(string path, string reason)
    {
        using var box = new Sandbox();
        var gear = path.Length == 0 ? Part("rig") : FieldGear.Replace(FieldGear.Default, path, null);
        var field = Course(gear, delay: 2);
        var game = Play(box, field with
        {
            Teams = [field.Teams[0] with { Phase = "manual" }, field.Teams[1]], PhaseTimesSeconds = [1]
        });
        Assert.Empty(game.State.Pending);
        Assert.All(OwnViews(game), CheckUninformed);
        game.Advance(TimeSpan.FromSeconds(1));
        Assert.Contains("Ridge", game.State.Collected);
        Assert.Empty(game.State.Pending);
        Assert.Empty(Assert.IsType<PhaseQuestion>(game.Question).View.PublicTasks);
        Assert.All(OwnViews(game), view =>
        {
            CheckUninformed(view);
            var self = Assert.Single(view.Units);
            Assert.Equal("hold", self.Mode);
            Assert.Equal(reason, self.Reason);
        });
    }

    [Fact]
    public void ATeammatesDeliveryDoesNotAuthorizeTheUnequippedUnitToAct()
    {
        using var box = new Sandbox();
        var field = Course(Part("rig", Part("chart")));
        var ally = field.Roster[0] with { Id = "A2", Position = new(3, 1, 1), Equipment = FieldGear.Default };
        var game = Play(box, field with { Roster = field.Roster.Add(ally) });
        Assert.Equal("Ridge", Assert.Single(game.Observe(new(Perspective.Team, "A")).OpenTasks).Id);
        CheckUninformed(game.Observe(new(Perspective.Unit, "A1")));
        game.Advance(TimeSpan.FromMilliseconds(100));
        var self = game.Observe(new(Perspective.Unit, "A1"));
        CheckUninformed(self);
        Assert.Equal("no-task", Assert.Single(self.Units).Reason);
        var teammate = Assert.Single(game.Observe(new(Perspective.Unit, "A2")).Units);
        Assert.Equal("toward-known", teammate.Reason);
        Assert.Equal("closed", Assert.Single(teammate.Known).Kind);
    }

    [Fact]
    public void CourierAddsToUnitDelayAndAStaleOpenRemainsActionableUntilCloseArrives()
    {
        using var box = new Sandbox();
        var game = Play(box, Course(Part("rig", Part("courier", Part("all")), Part("chart")), delay: 2));
        game.Advance(TimeSpan.FromMilliseconds(1300));
        Assert.Contains("Ridge", game.State.Collected);
        Assert.Equal([14L, 15L], game.State.Pending.Select(n => n.Due));
        Assert.All(OwnViews(game), CheckUninformed);
        game.Advance(TimeSpan.FromMilliseconds(100));
        Assert.All(OwnViews(game), view =>
        {
            Assert.Equal("Ridge", Assert.Single(view.OpenTasks).Id);
            var self = Assert.Single(view.Units);
            Assert.Equal("open:Ridge", self.NoticeId);
            Assert.Equal(new Cell(2, 1, 1), self.Position);
            Assert.Equal("open", Assert.Single(self.Known).Kind);
            Assert.DoesNotContain("closed", JsonData.Text(view));
        });
        game.Advance(TimeSpan.FromMilliseconds(100));
        Assert.All(OwnViews(game), view =>
        {
            Assert.Empty(view.OpenTasks);
            var self = Assert.Single(view.Units);
            Assert.Equal("closed", Assert.Single(self.Known).Kind);
            Assert.Equal(new Cell(2, 1, 1), self.Position);
            Assert.Equal("no-task", self.Reason);
            Assert.Equal(["open", "closed"], view.History.Where(e => e.Reason == "received").Select(e => e.After));
        });
    }

    [Theory]
    [InlineData("regular", "collect", "bonus", "bonus")]
    [InlineData("bonus", "bonus", "regular", "collect")]
    public void ChannelFiltersBothKindsOfNoticeAndOnlyTheDeliveredDestinationCanGuideMovement(
        string channel, string allowed, string otherChannel, string blocked)
    {
        using var box = new Sandbox();
        static GearNode Tuned(string id) => FieldGear.Replace(FieldGear.Default, "link/channel", Part(id));
        var field = Course(Tuned(channel));
        var game = Play(box, field with
        {
            Roster = [field.Roster[0] with { Position = new(5, 1, 1) },
                      field.Roster[1] with { Position = new(3, 1, 1), Equipment = Tuned(otherChannel) }],
            Tasks = [new("East", allowed, "ground", 8, 1, 0), new("West", blocked, "ground", 2, 1, 0)]
        });
        game.Advance(TimeSpan.FromMilliseconds(100));
        Assert.Contains("West", game.State.Collected);
        Assert.All(OwnViews(game), view =>
        {
            Assert.Equal("East", Assert.Single(view.OpenTasks).Id);
            Assert.DoesNotContain("West", JsonData.Text(view));
            var self = Assert.Single(view.Units);
            Assert.Equal("East", self.TargetId);
            Assert.Equal(new Cell(6, 1, 1), self.Position);
        });
        game.Advance(TimeSpan.FromMilliseconds(200));
        Assert.All(OwnViews(game), view =>
        {
            Assert.Empty(view.OpenTasks);
            Assert.DoesNotContain("West", JsonData.Text(view));
            Assert.Equal("closed", Assert.Single(Assert.Single(view.Units).Known).Kind);
            Assert.Equal(["open:East", "closed:East"],
                view.History.Where(e => e.Reason == "received").Select(e => e.NoticeId));
        });
    }

    [Fact]
    public void WithoutAChartNoticesArriveButNoRouteOrReachabilityIsRevealed()
    {
        using var box = new Sandbox();
        var field = Course(FieldGear.Replace(FieldGear.Default, "map", null));
        field = field with { Roster = [field.Roster[0], field.Roster[1] with { ReadyTick = 20 }] };
        var blocked = field with
        {
            Regions = field.Regions with { Ground = [.. field.Map.Land.Select((_, i) => i % field.Map.Width != 4)] }
        };
        var open = Play(box, field);
        var cut = Play(box, blocked);
        open.Advance(TimeSpan.FromSeconds(1));
        cut.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(JsonData.Text(OwnViews(open)), JsonData.Text(OwnViews(cut)));
        Assert.All(OwnViews(cut), view =>
        {
            Assert.Equal("Ridge", Assert.Single(view.OpenTasks).Id);
            Assert.DoesNotContain(view.History, e => e.Reason == "unreachable");
            var self = Assert.Single(view.Units);
            Assert.Equal("no-chart", self.Reason);
            Assert.Equal("hold", self.Mode);
            Assert.Null(self.TargetId);
            Assert.Null(self.NoticeId);
            Assert.Equal(new Cell(1, 1, 1), self.Position);
        });
        var equipped = Play(box, blocked with { Roster = [field.Roster[0] with { Equipment = FieldGear.Default }, field.Roster[1]] });
        Assert.Contains(equipped.Observe(new(Perspective.Unit, "A1")).History, e => e.Reason == "unreachable");
    }

    [Theory]
    [InlineData("truck", 30)]
    [InlineData("boat", 45)]
    [InlineData("sub", 50)]
    [InlineData("vtol", 65)]
    [InlineData("infantry", 20)]
    [InlineData("tank", 120)]
    [InlineData("carrier", 75)]
    [InlineData("jet", 155)]
    [InlineData("ship", 180)]
    public void AUnitsCostIncludesItsShapeAndEveryInstalledDescendant(string shape, int price)
    {
        var field = Course(Part("rig"));
        var unit = field.Roster[0];
        var type = field.UnitCatalog[0] with { ShapeId = shape };
        var gear = FieldGear.Replace(FieldGear.Default, "trim", Part("pennant", Part("wave")));
        Assert.Equal(price, FieldGear.Cost(unit, type));
        Assert.Equal(price + 20, FieldGear.Cost(unit with { Equipment = gear }, type));
    }

    [Fact]
    public void DuplicateReassignDeleteAndUndoRespectEachTeamsOwnBudget()
    {
        var field = Course(FieldGear.Replace(FieldGear.Default, "trim", Part("pennant", Part("sun"))));
        var editor = new FieldEditor(field with
        {
            Teams = [field.Teams[0] with { Budget = 100 }, field.Teams[1] with { Budget = 94 }]
        });
        void Check(int a, int b)
        {
            Assert.True(editor.CanPlay);
            Assert.Equal(a, FieldGear.Spent(editor.Draft, "A"));
            Assert.Equal(b, FieldGear.Spent(editor.Draft, "B"));
        }

        Check(50, 45);
        editor.DuplicateUnit("A1", "A2", new(4, 1, 2));
        Check(100, 45);
        var atLimit = editor.Draft;
        var transfer = atLimit.Roster.Single(u => u.Id == "A2") with { Team = "B" };
        Assert.Equal("BUDGET", Assert.Throws<ValidationError>(() => editor.DuplicateUnit("A1", "A3", new(4, 1, 3))).Code);
        Assert.Equal("BUDGET", Assert.Throws<ValidationError>(() => editor.PutUnit(transfer)).Code);
        Assert.Equal("DUP_ID", Assert.Throws<ValidationError>(() => editor.DuplicateUnit("A1", "B1", new(2, 1, 1))).Code);
        Assert.Same(atLimit, editor.Draft);
        Assert.Equal(1, editor.Revision);
        editor.PutTeam(atLimit.Teams[1] with { Budget = 95 });
        editor.PutUnit(transfer);
        Check(50, 95);
        editor.Delete("unit", "A2");
        Check(50, 45);
        editor.Undo();
        Check(50, 95);
        editor.Undo();
        Check(100, 45);
        editor.Undo();
        Assert.Same(atLimit, editor.Draft);
        Assert.Equal("BUDGET", Assert.Throws<ValidationError>(() => editor.PutUnit(transfer)).Code);
        Assert.True(editor.CanRedo);
        editor.Redo();
        editor.Redo();
        Check(50, 95);
    }

    [Fact]
    public void ReducingTheLimitAllowsPartialRepairsAndBlocksPriceIncreases()
    {
        var field = Course(FieldGear.Default);
        var editor = new FieldEditor(field);
        editor.PutTeam(field.Teams[0] with { Budget = 30 });
        Assert.False(editor.CanPlay);
        Assert.Equal("BUDGET", Assert.Single(editor.Issues).Code);
        var unit = field.Roster[0];
        editor.PutUnit(unit with { Equipment = Part("rig", Part("chart")) });
        Assert.Equal(34, FieldGear.Spent(editor.Draft, "A"));
        Assert.False(editor.CanPlay);
        Assert.Equal("BUDGET", Assert.Throws<ValidationError>(() => editor.PutUnit(unit)).Code);
        editor.PutUnit(unit with { Equipment = Part("rig") });
        Assert.True(editor.CanPlay);
        Assert.Equal(30, FieldGear.Spent(editor.Draft, "A"));
        editor.Undo();
        Assert.False(editor.CanPlay);
        editor.Redo();
        Assert.True(editor.CanPlay);
        Assert.Equal(30, FieldGear.Spent(editor.Draft, "A"));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(FieldGear.MaxBudget + 1)]
    public void InvalidBudgetBoundsFailEvenForAnEmptyDraft(int invalid)
    {
        var field = FieldGenerator.Empty(12, 12);
        Assert.All(field.Teams, t => Assert.Equal(FieldGear.StandardBudget, FieldGear.Budget(t)));
        var editor = new FieldEditor(field);
        editor.PutTeam(field.Teams[0] with { Budget = 0 });
        editor.PutTeam(field.Teams[1] with { Budget = FieldGear.MaxBudget });
        var before = editor.Draft;
        Assert.Equal("BUDGET", Assert.Throws<ValidationError>(() => editor.PutTeam(field.Teams[0] with { Budget = invalid })).Code);
        Assert.Same(before, editor.Draft);
        Assert.Equal("BUDGET", Assert.Throws<ValidationError>(() => editor.PutUnit(Course().Roster[0])).Code);
        Assert.Same(before, editor.Draft);
    }

    private sealed class PlacementSpy : IPlacementModel
    {
        public int Calls { get; private set; }

        public Task<ModelReply<PlacementReply>> PlaceAsync(RequestKey key, PlacementInput input, CancellationToken token)
        {
            Calls++;
            var unit = Assert.Single(input.Units);
            var slot = Assert.Single(unit.AllowedSlots);
            Assert.Equal("A1", unit.UnitId);
            Assert.Equal("SlotA", slot);
            return Task.FromResult(new ModelReply<PlacementReply>(key, new([new(unit.UnitId, slot)])));
        }
    }

    [Fact]
    public async Task OneExtraPointBlocksPlacementBeforeTheModelAndRejectsAllStartPaths()
    {
        using var box = new Sandbox();
        var field = Course(FieldGear.Default);
        var exact = PlacementTests.Automatic(box).Edit(field with
        {
            Teams = [field.Teams[0] with { Placement = "localLlm", Budget = 45 }, field.Teams[1]],
            Slots = [new("SlotA", "A", "ground", new(2, 1, 2))]
        });
        var extra = exact.Draft.Roster[0] with { Equipment = FieldGear.Replace(FieldGear.Default, "trim", Part("stripe")) };
        var over = exact.Draft with { Roster = exact.Draft.Roster.SetItem(0, extra) };
        var editor = new FieldEditor(exact.Draft);
        Assert.Equal("BUDGET", Assert.Throws<ValidationError>(() => editor.PutUnit(extra)).Code);
        Assert.False(editor.CanUndo);
        Assert.Equal("BUDGET", Assert.Single(FieldValidator.Inspect(over)).Code);
        Assert.Equal("BUDGET", Assert.Throws<ValidationError>(() => exact.Edit(over)).Code);
        Assert.Equal("BUDGET", Assert.Throws<ValidationError>(() => new FieldSession(exact with { Draft = over })).Code);
        Assert.Throws<ArgumentException>(() => SurveyBoard.Initial(over));

        var model = new PlacementSpy();
        var plan = new PlacementCoordinator();
        var timeout = TimeSpan.FromSeconds(10);
        var error = await Assert.ThrowsAsync<ValidationError>(() => plan.ProposeAsync(exact with { Draft = over }, model, timeout));
        Assert.Equal("BUDGET", error.Code);
        Assert.Equal(0, model.Calls);
        var placed = await plan.ProposeAsync(exact, model, timeout);
        Assert.Equal(1, model.Calls);
        Assert.Equal(45, FieldGear.Spent(placed.Draft, "A"));
        Assert.Equal(exact.Draft.Roster[0] with { Position = new(2, 1, 2) }, placed.Draft.Roster[0]);
        Assert.Equal(0, new FieldSession(placed).Tick);
    }
}
