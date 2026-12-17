namespace Parallax.Core.Operations;

/// <summary>Fixed-step locomotion. Inputs are the mover's own state, chassis and a delivered waypoint.
/// Nothing here consults another unit, a map service, a renderer, or a wall clock.</summary>
public static partial class Movement
{
    private const float Dt = .1f;
    private const float HalfPi = MathF.PI / 2;
    private const float Coast = Formation.Coast;
    private const float Edge = Formation.MapSize;

    private static bool Wing(Kind kind) => kind is Kind.Jet or Kind.Twin or Kind.Delta or Kind.Sweep or Kind.Cargo;

    public static Motion Initialize(Body body, float x, float z, float yaw, int index)
    {
        bool wing = Wing(body.Kind);
        // A custom placement by the edge must start with room for the first turn.
        if (wing && (x < 360 || x > Edge - 360 || z < 360 || z > Edge - 360))
            yaw = Bearing(Edge * .5f - z, Edge * .5f - x);
        return new()
        {
            X = x, Y = Altitude(body, index), Z = z, Yaw = yaw,
            Speed = wing ? body.Speed * .8f : 0
        };
    }

    private static float Altitude(Body body, int index) => body.Domain switch
    {
        Domain.Sub => -9,
        Domain.Air when Wing(body.Kind) => 180 + (index % 13) * 9,
        Domain.Air => 43 + (index % 11) * 3,
        _ => 0
    };

    // The same arrival envelope is used for flight and for the mission's return check.
    public static (float X, float Z) Waypoint(Body body, float x, float z)
    {
        float margin = Wing(body.Kind) ? 480 : 1;
        return (Math.Clamp(x, margin, Edge - margin),
            Math.Clamp(z, body.Domain is Domain.Sea or Domain.Sub ? Coast + 1 : margin,
                body.Domain == Domain.Ground ? Coast - 1 : Edge - margin));
    }

    public static void Advance(ref Motion pose, Body body, float goalX, float goalZ, float factor, int index, int tick)
        => Advance(ref pose, body, goalX, goalZ, factor, index, tick, body.Speed, false);

    private static void Advance(ref Motion pose, Body body, float goalX, float goalZ, float factor, int index, int tick,
        float speedLimit, bool modern)
    {
        bool wing = Wing(body.Kind);
        bool marine = body.Domain is Domain.Sea or Domain.Sub;
        (goalX, goalZ) = Waypoint(body, goalX, goalZ);
        float dx = goalX - pose.X, dz = goalZ - pose.Z;
        float range = MathF.Sqrt(dx * dx + dz * dz);
        float limit = speedLimit * Math.Clamp(factor, .1f, 1f);

        if (wing)
        {
            Fly(ref pose, body, range, Bearing(dz, dx), limit, index, tick);
            return;
        }

        bool rotor = body.Domain == Domain.Air;
        if (range < .25f && pose.Speed < .05f)
        {
            pose.Speed = 0;
            pose.Bank = Towards(pose.Bank, 0, .018f);
            pose.Pitch = Towards(pose.Pitch, 0, .014f);
            if (rotor && !modern) pose.Y = Towards(pose.Y, 5, .28f);
            return;
        }
        bool foot = body.Kind == Kind.Infantry;
        bool tracked = body.Kind is Kind.Tank or Kind.HeavyTank or Kind.LightTank;
        bool wheels = body.Domain == Domain.Ground && !tracked && !foot;
        bool smallBoat = body.Kind == Kind.Boat;
        float acceleration = foot ? 2.6f : tracked ? 1.8f : rotor ? 4.5f : marine ? smallBoat ? 1.35f : .6f : 2.9f;
        if (modern && marine) acceleration = smallBoat ? 1.25f : body.Kind == Kind.Warship ? .46f : .35f;
        if (modern && rotor) acceleration = body.Kind == Kind.Tilt ? 5.5f : 4.6f;
        float brake = acceleration * (marine ? 1.2f : 1.5f);
        float offset = Wrap(Bearing(dz, dx) - pose.Yaw);
        float error = MathF.Abs(offset);
        float cruise = limit / (1 + 5 * error * error);
        // Wheel steering cannot pivot. If the waypoint lies inside the turning circle, allow
        // a little straight run-up before turning back, instead of orbiting it indefinitely.
        float radius = body.Kind switch { Kind.Four => 4.2f, Kind.Six => 5.5f, Kind.Truck => 5, _ => 6.5f };
        if (wheels)
        {
            cruise = Math.Max(Math.Min(2.9f, limit), cruise);
            if (range < 3 * radius && error > .04f) cruise = Math.Min(cruise, 2.9f);
            if (range < 2.15f * radius * MathF.Abs(Sin(offset))) offset = 0;
        }
        else if (error > 1.15f) cruise = 0;

        // Braking envelope includes the next step to prevent creeping past the stop.
        float stopSpeed = MathF.Sqrt(2 * brake * Math.Max(0, range - .12f));
        float target = Math.Min(cruise, Math.Max(0, stopSpeed - brake * Dt));
        float old = pose.Speed;
        pose.Speed = Towards(old, target, Dt * (old < target ? acceleration : brake));
        float speed = (old + pose.Speed) * .5f;
        float turnLimit = foot ? 3.2f : rotor ? .64f : marine ? smallBoat ? .36f : .17f
            : tracked ? .53f : Math.Min(.69f, speed / radius);
        float lateral = rotor ? 5.5f : marine ? 1.5f : foot ? 7.5f : 3.9f;
        if (modern)
        {
            // Low-speed harbour manoeuvres use thrusters. At speed, both the rudder and
            // lateral acceleration limit the turn. Tracked vehicles can turn on the spot.
            if (marine)
            {
                turnLimit = smallBoat ? .35f : body.Kind == Kind.Warship ? .083f : .065f;
                lateral = smallBoat ? 2.9f : .82f;
            }
            else if (rotor) lateral = 8.5f;
            else if (tracked) turnLimit = body.Kind == Kind.HeavyTank ? .43f : .58f;
        }
        float turn = Math.Min(turnLimit, lateral / Math.Max(.1f, speed)) * Dt;
        float yawStep = Math.Clamp(offset * .33f, -turn, turn);
        float roll = yawStep * speed * (rotor ? .9f : marine ? -.45f : foot ? 0 : -.15f);
        float pitch = (pose.Speed - old) * (rotor ? -.5f : marine ? .15f : foot ? 0 : .06f);
        if (modern && rotor) roll = Bearing(yawStep * speed, Dt * 9.81f);
        pose.Bank = Towards(pose.Bank, roll, .038f);
        pose.Pitch = Towards(pose.Pitch, pitch, .021f);

        if (rotor && !modern)
            pose.Y = Towards(pose.Y, Math.Min(Altitude(body, index), 5 + range * .28f), .55f);
        Move(ref pose, yawStep, speed * Dt, marine ? Coast + .01f : 0, body.Domain == Domain.Ground ? Coast : Edge - .01f);
    }

    // Follow a continuously rotating tangent at the waypoint. A speed-dependent bank produces
    // the yaw rate, so the aircraft cannot slide through a corner ahead of its nose.
    private static void Fly(ref Motion pose, Body body, float range, float bearing, float limit, int index, int tick)
    {
        bool cargo = body.Kind == Kind.Cargo;
        float direction = (index & 1) == 0 ? 1 : -1;
        float radius = 95 + (index % 5) * 5;
        float orbit = HalfPi - Bearing(range - radius, radius * .65f);
        float error = Wrap(bearing - direction * orbit - pose.Yaw);
        float cruise = Math.Clamp((range - radius) / 410, 0, 1);
        // Leave enough turning room even after a sudden change of waypoint near a map edge.
        float roomX = Cos(pose.Yaw) >= 0 ? Edge - pose.X : pose.X;
        float roomZ = Sin(pose.Yaw) >= 0 ? Edge - pose.Z : pose.Z;
        float edgeCap = Math.Clamp(Math.Min(roomX, roomZ) / 900, .46f, 1);
        float target = Math.Max(body.Speed * .40f, limit * Math.Min(.46f + .54f * cruise, edgeCap));
        float old = pose.Speed > 0 ? pose.Speed : body.Speed * .8f;
        pose.Speed = Towards(old, target, cargo ? .39f : .72f);
        float speed = (old + pose.Speed) * .5f;
        float rate = .82f * error + direction * speed * Sin(orbit) / Math.Max(radius, range);
        float maxBank = cargo ? .83f : 1.10f;
        float desired = Math.Clamp(Bearing(rate * speed, 9.81f), -maxBank, maxBank);
        pose.Bank = Towards(pose.Bank, desired, cargo ? .047f : .092f);
        float yawStep = Dt * 9.81f * Sin(pose.Bank) / (Cos(pose.Bank) * speed);
        float level = Altitude(body, index);
        if (pose.Y <= 0) pose.Y = level;
        float altitude = level + 32 * Sin(Wrap(tick * .012f + index * .75f)) - 35 * (1 - cruise);
        float climb = Math.Clamp((altitude - pose.Y) / 4, -7, 7);
        pose.Pitch = Towards(pose.Pitch, Bearing(climb, speed), .012f);
        pose.Y += speed * Sin(pose.Pitch) * Dt;
        Move(ref pose, yawStep, speed * Cos(pose.Pitch) * Dt, 0, Edge);
    }

    private static void Move(ref Motion pose, float turn, float distance, float minZ, float maxZ)
    {
        float middle = pose.Yaw + .5f * turn;
        pose.Yaw = Wrap(pose.Yaw + turn);
        float x = Math.Clamp(pose.X + distance * Cos(middle), 0, Edge - .01f);
        float z = Math.Clamp(pose.Z + distance * Sin(middle), minZ, maxZ);
        float dx = x - pose.X, dz = z - pose.Z;
        pose.Distance += MathF.Sqrt(dx * dx + dz * dz);
        pose.X = x;
        pose.Z = z;
    }

    private static float Towards(float value, float target, float step) =>
        MathF.Abs(target - value) <= step ? target : value + MathF.CopySign(step, target - value);

    private static float Wrap(float angle)
    {
        if (angle > MathF.PI || angle < -MathF.PI) angle -= MathF.Tau * MathF.Round(angle / MathF.Tau);
        return angle;
    }

    // Keep core angles independent of platform libm. Reduce the Taylor intervals to
    // ±pi/2 for sine and ±tan(pi/8) for arctangent. No heap work in the update loop.
    internal static (float X, float Z) Direction(float yaw) => (Cos(yaw), Sin(yaw));
    private static float Cos(float angle) => Sin(angle + HalfPi);

    private static float Sin(float angle)
    {
        float x = Wrap(angle);
        if (x > HalfPi) x = MathF.PI - x;
        if (x < -HalfPi) x = -MathF.PI - x;
        float q = x * x;
        return x * (1 + q * (-1f / 6 + q * (1f / 120 + q * (-1f / 5040 + q * (1f / 362880 - q / 39916800)))));
    }

    private static float Bearing(float z, float x)
    {
        float a = MathF.Abs(x), b = MathF.Abs(z);
        if (a == 0 && b == 0) return 0;
        float r = Math.Min(a, b) / Math.Max(a, b);
        bool rotate = r > .41421356f;
        if (rotate) r = (r - 1) / (r + 1);
        float q = r * r;
        float arc = r * (1 + q * (-1f / 3 + q * (1f / 5 + q * (-1f / 7 + q * (1f / 9 - q / 11)))));
        if (rotate) arc += HalfPi * .5f;
        if (a < b) arc = HalfPi - arc;
        if (x < 0) arc = MathF.PI - arc;
        return z < 0 ? -arc : arc;
    }
}
