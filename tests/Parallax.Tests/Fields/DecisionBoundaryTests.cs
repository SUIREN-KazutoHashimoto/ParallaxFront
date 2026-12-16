using System.Reflection;
using System.Runtime.CompilerServices;
using Parallax.Adapters;
using Parallax.App.Fields;
using Parallax.Core.Fields;

namespace Parallax.Tests.Fields;

public sealed class DecisionBoundaryTests
{
    [Fact]
    public void DecisionAcceptsOnlyValueRepliesAndAPolicyBit()
    {
        const BindingFlags declared = BindingFlags.Static | BindingFlags.DeclaredOnly;
        var decide = Assert.Single(typeof(UnitDecision).GetMethods(declared | BindingFlags.Public));
        Assert.Equal(nameof(UnitDecision.Decide), decide.Name);
        Assert.Equal(typeof(RouteChoice?), decide.ReturnType);
        Assert.Collection(decide.GetParameters(),
            p => Assert.Equal(typeof(ReadOnlySpan<RouteChoice>), p.ParameterType),
            p => Assert.Equal(typeof(bool), p.ParameterType));
        Assert.False(RuntimeHelpers.IsReferenceOrContainsReferences<RouteChoice>());
        Assert.Empty(typeof(UnitDecision).GetFields(declared | BindingFlags.Public | BindingFlags.NonPublic));
    }

    [Fact]
    public void PolicyThenDistanceThenDeliveryOrderDetermineTheAnswer()
    {
        RouteChoice[] replies =
        [
            new(0, false, -1, new(3, 1, 2)),
            new(2, true, 0, new(3, 1, 2)),
            new(3, false, 8, new(3, 1, 1)),
            new(5, false, 2, new(4, 1, 2)),
            new(8, false, 2, new(2, 1, 2))
        ];
        Assert.Equal<RouteChoice?>(replies[3], UnitDecision.Decide(replies, false));
        Assert.Equal<RouteChoice?>(replies[1], UnitDecision.Decide(replies, true));
        Assert.Equal<RouteChoice?>(replies[1], UnitDecision.Decide(replies.AsSpan(0, 2), false));
        Assert.Equal<RouteChoice?>(replies[0], UnitDecision.Decide(replies.AsSpan(0, 1), true));
        Assert.Null(UnitDecision.Decide([], false));
    }

    private static FieldScenario Field(int otherX, int x, int z) =>
        FieldValidator.Validate(FieldGenerator.Empty(12, 12) with
        {
            UnitCatalog = [new("rover", "pf.survey:rover", "ground", "truck", "team", "collect-v1", 1)],
            Roster = [new("A1", "A", "rover", new(otherX, 1, 10), false, 0),
                      new("B1", "B", "rover", new(5, 1, 5), false, 3)],
            Tasks = [new("early", "bonus", "ground", 10, 5, 0),
                     new("late", "collect", "ground", x, z, 4)]
        });

    [Fact]
    public void OtherUnitsAndPendingDestinationsCannotChangeTheDecisionBeforeDelivery()
    {
        // A1 moves first and receives the second notice three ticks before B1.
        var left = Field(1, 4, 5);
        var north = Field(7, 9, 0);
        var a = SurveyBoard.Initial(left).State;
        var b = SurveyBoard.Initial(north).State;
        for (int t = 1; t <= 6; t++)
        {
            a = SurveyBoard.Step(left, a).State;
            b = SurveyBoard.Step(north, b).State;
            Assert.Equal(JsonData.Text(a.Units[1]), JsonData.Text(b.Units[1]));
            Assert.Equal(t < 3 ? "no-task" : "toward-known", a.Units[1].Reason);
        }
        Assert.NotEqual(a.Units[0].Position, b.Units[0].Position);
        Assert.NotEqual(Assert.Single(a.Pending).Task, Assert.Single(b.Pending).Task);
        Assert.Equal("early", Assert.Single(a.Units[1].Known).Task.Id);
        Assert.Equal(new Cell(9, 1, 5), a.Units[1].Position);

        var toLeft = SurveyBoard.Step(left, a).State.Units[1];
        var toNorth = SurveyBoard.Step(north, b).State.Units[1];
        Assert.Equal("open:late", toLeft.NoticeId);
        Assert.Equal(toLeft.NoticeId, toNorth.NoticeId);
        Assert.Equal(new Cell(8, 1, 5), toLeft.Position);
        Assert.Equal(new Cell(9, 1, 4), toNorth.Position);
    }

    [Fact]
    public void WrongRecipientAndPrematureEntriesCannotProduceRouteReplies()
    {
        var s = Field(1, 4, 5);
        var start = SurveyBoard.Initial(s).State;
        var foreign = Assert.Single(start.Units[0].Known);
        var future = Assert.Single(start.Pending);
        // Deliberately put the wrong entries in B1's mailbox to exercise the boundary independently.
        var recipient = start.Units[1] with { Known = [foreign, future] };
        var malformed = start with { Units = start.Units.SetItem(1, recipient) };
        var next = SurveyBoard.Step(s, malformed).State;
        Assert.Equal("toward-known", next.Units[0].Reason);
        Assert.Equal("no-task", next.Units[1].Reason);
        Assert.Equal(recipient.Position, next.Units[1].Position);
        Assert.Null(next.Units[1].TargetId);
        Assert.Null(next.Units[1].NoticeId);
    }
}
