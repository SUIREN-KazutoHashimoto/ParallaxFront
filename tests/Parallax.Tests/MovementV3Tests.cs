using Parallax.Core.Operations;

namespace Parallax.Tests;

public sealed class MovementV3Tests
{
    private static readonly Scenario Standard = Formation.StandardV3();

    [Theory]
    [InlineData(1)]
    [InlineData(110)]
    [InlineData(750)]
    [InlineData(1200)]
    public void EitherAirfieldCanRecoverEveryAircraftEvenOnAnEarlyRecall(int recall)
    {
        for (int i = 0; i < Standard.Roster.Length; ++i)
        {
            var home = Standard.Roster[i];
            var body = Catalog.Bodies[(int)home.Kind];
            if (body.Domain != Domain.Air) continue;
            bool rotor = home.Kind is Kind.Helicopter or Kind.Tilt;
            bool scout = Formation.IsScout(home);
            var motion = new Motion
            {
                X = home.X, Z = home.Z, Yaw = home.Team == 0 ? 0 : MathF.PI,
                Y = rotor ? 0 : Formation.RunwayHeight
            };
            float speed = 0, altitude = 0;
            bool landed = false;
            for (int tick = 0; tick < recall + 1650; ++tick)
            {
                var old = motion;
                var duty = tick >= recall ? Duty.Inbound : tick < 100 ? Duty.Outbound : Duty.Field;
                landed = Movement.AdvanceV3(ref motion, body, 2048, 2048, 1, i, tick, home, scout,
                    duty, tick >= recall ? tick - recall : tick);
                speed = Math.Max(speed, motion.Speed);
                altitude = Math.Max(altitude, motion.Y);
                Assert.InRange(motion.X, 1, Formation.MapSize - 1);
                Assert.InRange(motion.Z, 1, Formation.MapSize - 1);
                Assert.InRange(motion.Y, rotor ? 0 : Formation.RunwayHeight, 500);
                Assert.InRange(Math.Abs(motion.Speed - old.Speed), 0, .83f);
                Assert.InRange(Math.Abs(motion.Bank - old.Bank), 0, .161f);
                float yaw = Math.Abs(MathF.IEEERemainder(motion.Yaw - old.Yaw, MathF.Tau));
                float lateral = yaw * motion.Speed / .1f;
                Assert.InRange(lateral, 0, body.Kind == Kind.Cargo ? 21 : rotor ? 9 : 82);
                float step = float.Hypot(motion.X - old.X, motion.Z - old.Z);
                Assert.InRange(Math.Abs(step - (old.Speed + motion.Speed) * .05f), 0, .02f);
                if (!landed) continue;
                Assert.Equal(Duty.Inbound, duty);
                break;
            }

            Assert.True(landed, $"{home.Id} did not land");
            Assert.InRange(float.Hypot(motion.X - home.X, motion.Z - home.Z), 0, .25f);
            Assert.Equal(0, motion.Speed);
            Assert.InRange(motion.Y, rotor ? 0 : Formation.RunwayHeight, rotor ? .05f : Formation.RunwayHeight);
            if (recall >= 750 && !rotor && home.Kind != Kind.Cargo)
            {
                Assert.InRange(speed, scout ? 150 : 190, Movement.TopSpeed(home.Kind, scout));
                Assert.True(altitude > 240);
            }
        }
    }

    [Fact]
    public void ANewLaunchStartsAtRestAndCanReplayFromTheMiddleOfABank()
    {
        var home = Standard.Roster.First(e => e.Kind == Kind.Delta);
        var body = Catalog.Bodies[(int)home.Kind];
        var parked = new Motion { X = home.X, Z = home.Z, Y = Formation.RunwayHeight };
        var m = parked;
        foreach (var duty in new[] { Duty.Standby, Duty.Servicing })
        {
            Assert.False(Movement.AdvanceV3(ref m, body, 2048, 2048, 1, 123, 10, home, false, duty, 0));
            Assert.Equal(parked, m);
        }
        void Step(ref Motion pose, int tick) => Movement.AdvanceV3(ref pose, body, 2048, 2048,
            .95f, 123, tick, home, false, tick < 100 ? Duty.Outbound : Duty.Field, tick);
        int t = 0;
        while (Math.Abs(m.Bank) < .8f && t < 400) Step(ref m, t++);
        Assert.True(Math.Abs(m.Bank) >= .8f);
        var resume = m;
        for (int i = t; i < t + 500; i++) Step(ref m, i);
        for (int i = t; i < t + 500; i++) Step(ref resume, i);
        Assert.Equal(m, resume);
    }

    [Theory]
    [InlineData(Kind.Warship, 16, .083f)]
    [InlineData(Kind.Support, 12, .065f)]
    [InlineData(Kind.Boat, 23, .35f)]
    [InlineData(Kind.HeavyTank, 12, .43f)]
    [InlineData(Kind.Four, 25, .69f)]
    [InlineData(Kind.Infantry, 4.3f, 3.2f)]
    public void HullAndChassisTypesHaveDifferentCruiseAndTurnLimits(Kind kind, float speed, float yawRate)
    {
        var home = Standard.Roster.First(e => e.Kind == kind);
        var body = Catalog.Bodies[(int)kind];
        var m = new Motion { X = home.X, Z = home.Z };
        float peak = 0;
        for (int i = 0; i < 700; i++)
        {
            var old = m;
            var duty = i < 500 ? Duty.Field : Duty.Inbound;
            Movement.AdvanceV3(ref m, body, 2048, home.Z, 1, 0, i, home, false, duty, i);
            peak = Math.Max(peak, m.Speed);
            float yaw = Math.Abs(MathF.IEEERemainder(m.Yaw - old.Yaw, MathF.Tau));
            Assert.InRange(yaw, 0, yawRate * .1f + .00001f);
            if (body.Domain == Domain.Sea)
                Assert.InRange(yaw * .5f * (old.Speed + m.Speed) / .1f, 0, kind == Kind.Boat ? 2.91f : .83f);
        }
        Assert.Equal(speed, peak);
        Assert.True(Math.Abs(m.Yaw) > .5f);
    }
}
