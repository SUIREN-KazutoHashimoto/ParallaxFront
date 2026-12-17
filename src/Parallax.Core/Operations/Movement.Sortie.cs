namespace Parallax.Core.Operations;

public static partial class Movement
{
    // Game profiles, in metres per second. Leave the older replay profiles intact.
    public static float TopSpeed(Kind kind, bool scout = false) => kind switch
    {
        Kind.Infantry => scout ? 4.8f : 4.3f,
        Kind.LightTank => 17, Kind.Tank => 15, Kind.HeavyTank => 12,
        Kind.Four => 25, Kind.Six => 22, Kind.Eight => 19,
        Kind.Truck => 21, Kind.Transport => 18, Kind.Recovery => 14,
        Kind.Jet or Kind.Twin or Kind.Delta or Kind.Sweep when scout => 153,
        Kind.Jet => 216, Kind.Twin => 204, Kind.Delta => 230, Kind.Sweep => 195,
        Kind.Cargo => 108, Kind.Helicopter => 68, Kind.Tilt => 91,
        Kind.Warship => 16, Kind.Boat => 23, Kind.Support => 12, Kind.Sub => 11,
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    /// <summary>Returns true once the returning aircraft has come to rest at its own stand.
    /// Uses a briefed route, the local motion state and at most one delivered altitude.</summary>
    public static bool AdvanceV3(ref Motion pose, Body body, float goalX, float goalZ, float factor,
        int index, int tick, Entry origin, bool scout, Duty duty, int elapsed, float? observedHeight = null)
    {
        if (duty is Duty.Standby or Duty.Servicing) return false;
        bool inbound = duty == Duty.Inbound;
        float limit = TopSpeed(body.Kind, scout);
        if (Wing(body.Kind))
            return Circuit(ref pose, origin, index, limit * Math.Clamp(factor, .75f, 1), inbound, scout ? null : observedHeight);

        if (inbound) (goalX, goalZ) = (origin.X, origin.Z);
        bool rotor = body.Domain == Domain.Air;
        if (!rotor || duty != Duty.Outbound || elapsed >= 20)
            Advance(ref pose, body, goalX, goalZ, factor, index, tick, limit, true);
        if (!rotor) return false;

        float dx = goalX - pose.X, dz = goalZ - pose.Z;
        float distance = MathF.Sqrt(dx * dx + dz * dz);
        float hover = inbound ? 0 : 7;
        float height = Math.Min(70 + index % 8 * 5, hover + .2f * distance);
        pose.Y = Towards(pose.Y, height, pose.Y < height ? .68f : .45f);
        return inbound && distance < .25f && pose.Speed == 0 && pose.Y < .05f;
    }

    // A 4 km theatre cannot support a fast jet circling an individual contact. The briefing
    // instead assigns a banked patrol circuit crossing the objective. Distance is its local
    // sortie odometer. Rewinding requires neither a route cache nor a query for other aircraft.
    private static bool Circuit(ref Motion m, Entry home, int index, float limit, bool inbound, float? observedHeight)
    {
        bool east = home.Team == 1;
        float along = east ? Edge - m.X : m.X;
        float start = east ? Edge - home.X : home.X;
        float remaining = along - start;
        bool cargo = home.Kind == Kind.Cargo;

        // On recall, complete the current turn and intercept the inbound straight. If too fast
        // or high to join final, make one more circuit at approach speed.
        if (inbound && m.Z == home.Z && remaining < 1850 &&
            (remaining < .02f && m.Speed == 0 ||
             (east ? m.Yaw == 0 : Math.Abs(m.Yaw) == MathF.PI) &&
             m.Speed * m.Speed <= 11 * remaining + 1 && m.Y <= Formation.RunwayHeight + 120))
            return Land(ref m, home, remaining, east);

        float radius = Math.Clamp((2120 - home.Z) * .5f + (index % 7 - 3) * 24, 625, 835);
        // Bound speed before the tightest turn. A transport has a lower load limit.
        float corner = MathF.Sqrt((cargo ? 2.1f : 8.25f) * 9.81f * radius / Turn.Peak);
        float target = Math.Min(inbound ? Math.Min(124, limit) : limit, corner);
        float old = m.Speed;
        m.Speed = Towards(old, target, Dt * (old > target ? 7 : cargo ? 4.5f : 7.6f));
        float step = (old + m.Speed) * .5f * Dt;
        m.Distance += step;
        var point = Patrol(m.Distance, start, radius, index);
        m.X = east ? Edge - point.X : point.X;
        m.Z = home.Z + point.Z;
        m.Yaw = east ? Wrap(MathF.PI - point.Yaw) : point.Yaw;
        float bank = Bearing(m.Speed * m.Speed * point.Curvature, 9.81f);
        m.Bank = Towards(m.Bank, east ? -bank : bank, cargo ? .075f : .16f);

        float cruise = inbound ? 98 : 185 + index % 11 * 12 + 21 * Sin(m.Distance / 480 + index);
        // Make a vertical pass toward the last delivered level, with enough
        // separation for the return sweep. Lost contact restores the patrol level.
        if (!inbound && !cargo && observedHeight is float height && m.Distance > 2450)
            cruise = Math.Clamp(height - Formation.RunwayHeight + ((index & 1) == 0 ? 40 : -40), 145, 350);
        float lift = Ease((m.Distance - (cargo ? 335 : 400)) / 2050);
        Elevate(ref m, Formation.RunwayHeight + lift * cruise, step);
        return false;
    }

    private static float Ease(float t)
    {
        t = Math.Clamp(t, 0, 1);
        return t * t * (3 - 2 * t);
    }

    private static void Elevate(ref Motion m, float altitude, float step)
    {
        float gain = Math.Clamp(altitude - m.Y, -Math.Min(2.6f, step * .21f), Math.Min(3.8f, step * .27f));
        m.Pitch = Towards(m.Pitch, Bearing(gain, step), .024f);
        m.Y += gain;
    }

    private static bool Land(ref Motion m, Entry home, float remaining, bool east)
    {
        if (remaining < .02f && m.Speed < .6f)
        {
            // Ground handling turns the stopped aircraft back towards the departure lane.
            m.X = home.X;
            m.Y = Formation.RunwayHeight;
            m.Speed = m.Bank = m.Pitch = 0;
            m.Yaw = Towards(m.Yaw, east ? MathF.PI : 0, .055f);
            if (m.Yaw != (east ? MathF.PI : 0)) return false;
            m.Distance = 0;
            return true;
        }
        float old = m.Speed;
        float brake = old * old / (2 * remaining);
        m.Speed = Math.Max(0, old - Dt * brake);
        float step = Math.Min(remaining, Dt * .5f * (old + m.Speed));
        m.Distance += step;
        m.X += east ? step : -step;
        // The last 540 m are the rollout. Descend gently and flare before the wheels touch.
        float glide = Ease((remaining - step - 540) / 1250);
        Elevate(ref m, Formation.RunwayHeight + 98 * glide, step);
        m.Bank = Towards(m.Bank, 0, .08f);
        return false;
    }

    private readonly record struct Track(float X, float Z, float Yaw, float Curvature);

    // The outbound S bend meets the patrol straight tangentially. Opposing sides mirror
    // their slots across the map, with different circuit widths and altitude assignments.
    private static Track Patrol(float distance, float start, float radius, int index)
    {
        const float runwayEnd = 730;
        float near = 1280 + index % 5 * 30;
        float far = 2710 + index % 6 * 29;
        float s = distance - (runwayEnd - start);
        if (s < 0) return new(start + distance, 0, 0, 0);
        float bend = Turn.Quarter.Length * radius;
        if (s < bend * 2)
        {
            bool second = s >= bend;
            var p = Turn.Quarter.At(second ? s - bend : s, radius);
            return second ? new(runwayEnd + radius + p.Z, radius + p.X, HalfPi - p.Yaw, -p.Curvature)
                : p with { X = runwayEnd + p.X };
        }

        float straight = far - near;
        float end = Turn.Half.Length * radius;
        s = (s - 2 * bend + runwayEnd + 2 * radius - near) % (2 * (straight + end));
        if (s < straight) return new(near + s, 2 * radius, 0, 0);
        s -= straight;
        if (s < end)
        {
            var p = Turn.Half.At(s, radius);
            return new(far + p.X, 2 * radius - p.Z, -p.Yaw, -p.Curvature);
        }
        s -= end;
        if (s < straight) return new(far - s, 0, -MathF.PI, 0);
        var q = Turn.Half.At(s - straight, radius);
        return new(near - q.X, q.Z, MathF.PI - q.Yaw, -q.Curvature);
    }

    // Integrate unit-radius arc-length tables once. Cubic curvature ramps let the wings
    // roll into and out of a turn rather than snapping to maximum bank at the tangent.
    private sealed class Turn
    {
        internal static readonly Turn Quarter = new(HalfPi, .18f);
        internal static readonly Turn Half = new(MathF.PI, .09f);
        internal static readonly float Peak = Math.Max(Quarter.peak, Half.peak);
        private const int Count = 512;
        private readonly Track[] points = new Track[Count + 1];
        private readonly float peak;
        internal readonly float Length;

        private Turn(float angle, float ramp)
        {
            float x = 0, z = 0;
            float rate = angle / (1 - 1.5f * ramp);
            for (int i = 1; i <= Count; i++)
            {
                float t = i / (float)Count;
                float u = Math.Min(t, 1 - t);
                float k = Math.Min(1, u / ramp);
                float curve = rate * k * k * k;
                float yaw = u < ramp ? u * curve * .25f : rate * (u - .75f * ramp);
                if (t > .5f) yaw = angle - yaw;
                float middle = (points[i - 1].Yaw + yaw) * .5f;
                x += Cos(middle);
                z += Sin(middle);
                points[i] = new(x, z, yaw, curve);
            }
            Length = Count * (angle == HalfPi ? 1 : 2) / z;
            peak = rate / Length;
        }

        internal Track At(float distance, float radius)
        {
            float scale = radius * Length / Count;
            float u = distance / scale;
            int i = Math.Clamp((int)u, 0, Count - 1);
            float t = Math.Clamp(u - i, 0, 1);
            var a = points[i];
            var b = points[i + 1];
            return new((a.X + (b.X - a.X) * t) * scale, (a.Z + (b.Z - a.Z) * t) * scale,
                a.Yaw + (b.Yaw - a.Yaw) * t, (a.Curvature + (b.Curvature - a.Curvature) * t) / (Length * radius));
        }
    }
}
