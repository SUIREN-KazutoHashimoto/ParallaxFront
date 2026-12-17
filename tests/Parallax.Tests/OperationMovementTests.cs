using Parallax.Core.Operations;

namespace Parallax.Tests;

public sealed class OperationMovementTests
{
    private static float Distance(Motion pose, float x, float z) => float.Hypot(pose.X - x, pose.Z - z);

    [Fact]
    public void EveryChassisMovesAlongItsHeadingAndReachesTheWaypoint()
    {
        foreach (var body in Catalog.Bodies)
        {
            float z = body.Domain is Domain.Sea or Domain.Sub ? 2900 : 1850;
            foreach (var (dx, dz) in new[] { (450, 330), (-240, 0), (0, 4), (-2, -6) })
            {
                Motion pose = Movement.Initialize(body, 1200, z, 0, 1);
                float gx = pose.X + dx, gz = pose.Z + dz;
                float path = 0;
                for (int step = 1; step <= 2500; step++)
                {
                    var old = pose;
                    Movement.Advance(ref pose, body, gx, gz, .8f, 1, step);
                    float distance = Distance(pose, old.X, old.Z);
                    path += distance;
                    Assert.InRange(distance, 0, body.Speed * .1f + .001f);
                    Assert.InRange(MathF.Abs(pose.Speed - old.Speed), 0, .721f);
                    Assert.InRange(MathF.Abs(pose.Distance - path), 0, .025f);
                    if (distance < .04f) continue;
                    float course = MathF.Atan2(pose.Z - old.Z, pose.X - old.X);
                    float slip = MathF.Abs(MathF.IEEERemainder(course - pose.Yaw, MathF.Tau));
                    // Position is integrated at the mid-step heading. Half a tick of yaw is expected.
                    Assert.InRange(slip, 0, body.Kind == Kind.Infantry ? .17f : .05f);
                }

                if (body.Kind is Kind.Jet or Kind.Twin or Kind.Delta or Kind.Sweep or Kind.Cargo)
                    Assert.InRange(Distance(pose, gx, gz), 94, 116);
                else
                {
                    Assert.InRange(Distance(pose, gx, gz), 0, .26f);
                    Assert.Equal(0, pose.Speed);
                }
            }
        }
    }

    [Fact]
    public void EveryWingBanksIntoTurnsAndKeepsMovingAfterCourseChanges()
    {
        foreach (var kind in new[] { Kind.Jet, Kind.Twin, Kind.Delta, Kind.Sweep, Kind.Cargo })
        {
            int index = (int)kind;
            var body = Catalog.Bodies[index];
            var pose = Movement.Initialize(body, 540, 1910, 0, index);
            float maxBank = 0, low = pose.Y, high = pose.Y;
            for (int step = 1; step <= 9000; step++)
            {
                var old = pose;
                Movement.Advance(ref pose, body, step < 4500 ? 2048 : 1100, 2048, 1, index, step);
                float yaw = MathF.IEEERemainder(pose.Yaw - old.Yaw, MathF.Tau);
                Assert.True(pose.Bank * yaw >= 0);
                Assert.InRange(MathF.Abs(pose.Bank - old.Bank), 0, .093f);
                Assert.InRange(Distance(pose, old.X, old.Z), body.Speed * .037f, body.Speed * .101f);
                Assert.InRange(pose.Y, 100, 340);
                maxBank = Math.Max(maxBank, MathF.Abs(pose.Bank));
                low = Math.Min(low, pose.Y);
                high = Math.Max(high, pose.Y);
            }
            Assert.True(maxBank > .4f);
            Assert.True(high - low > 40);
            Assert.InRange(Distance(pose, 1100, 2048), 94, 116);
        }
    }

    [Fact]
    public void FixedWingsCanTurnBackFromACustomCornerPlacementWithoutHittingTheEdge()
    {
        var body = Catalog.Bodies[(int)Kind.Delta];
        Motion pose = Movement.Initialize(body, 2, 4, MathF.PI, 37);
        for (int step = 1; step <= 3000; step++)
        {
            var old = pose;
            Movement.Advance(ref pose, body, (step / 250 & 1) == 0 ? 0 : 3800,
                (step / 175 & 1) == 0 ? 3900 : 0, 1, 37, step);
            Assert.InRange(pose.X, 1, 4095);
            Assert.InRange(pose.Z, 1, 4095);
            Assert.InRange(Distance(pose, old.X, old.Z), 3, 8.01f);
        }
    }

    [Fact]
    public void ReplayingMotionNeedsOnlyTheLocalPoseAndTheDeliveredGoal()
    {
        foreach (var body in Catalog.Bodies)
        {
            Motion pose = Movement.Initialize(body, 1190, body.Domain is Domain.Sea or Domain.Sub ? 2770 : 2100, 0, 1);
            for (int step = 1; step <= 50; step++) Movement.Advance(ref pose, body, 2100, pose.Z, .9f, 1, step);
            Motion resumed = pose;
            for (int step = 51; step <= 250; step++) Movement.Advance(ref pose, body, 1010, 1800, .7f, 1, step);
            for (int step = 51; step <= 250; step++) Movement.Advance(ref resumed, body, 1010, 1800, .7f, 1, step);
            Assert.Equal(pose, resumed);
        }
    }

    [Fact]
    public void ShipsAndGroundTrafficStayOnTheirSideOfTheShoreline()
    {
        foreach (var body in Catalog.Bodies.Where(x => x.Domain != Domain.Air))
        {
            bool land = body.Domain == Domain.Ground;
            var pose = Movement.Initialize(body, 1800, land ? 2400 : 2770, 0, 0);
            for (int step = 1; step <= 1500; step++)
            {
                Movement.Advance(ref pose, body, 1820, land ? 3000 : 2200, 1, 0, step);
                Assert.True(land ? pose.Z < 2560 : pose.Z > 2560);
            }
        }
    }
}
