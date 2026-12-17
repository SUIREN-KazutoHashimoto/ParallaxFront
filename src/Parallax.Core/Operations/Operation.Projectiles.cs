using System.Numerics;

namespace Parallax.Core.Operations;

public sealed partial class Operation
{
    // Fictional encounter distances for the 4 km board. A payload's receiver is never
    // a substitute for the separate, top-level sight on the owner.
    private static int Sight(Body body, string? sensor, bool missiles) => body.Domain switch
    {
        Domain.Air when sensor == "radar" && missiles => 1500,
        Domain.Air => sensor == null ? 200 : 480,
        Domain.Sea or Domain.Sub when sensor == "radar" && missiles => 1350,
        Domain.Sea or Domain.Sub => sensor == null ? 420 : 780,
        _ when sensor == "radar" && missiles => 1100,
        _ when body.Kind == Kind.Infantry => sensor == null ? 96 : 160,
        _ => sensor == null ? 260 : 410
    };

    private static bool InEnvelope(Body body, in Motion pose, Form form, Vector3 delta)
    {
        if (body.Domain != Domain.Air) return true;
        if (form == Form.Shot && delta.LengthSquared() > Sq(480)) return false;
        if (body.Kind is Kind.Helicopter or Kind.Tilt) return true;
        var forward = Movement.Direction(pose.Yaw);
        float distance = MathF.Sqrt(Sq(delta.X) + Sq(delta.Z));
        return delta.X * forward.X + delta.Z * forward.Z > distance * (form == Form.Shot ? .90f : .32f);
    }

    // These are game animation speeds (metres/second). Duration is a maximum lifetime,
    // not a request to reach the latest marker on a prescribed frame.
    private static void LaunchProjectile(ref Piece piece, string family)
    {
        float speed = family switch
        {
            "aam" => 700, "sam" => 590, "agm" => 460, "ssm" => 410, "asm" => 340,
            "rocket" => 220, "torpedo" => 23, "pistol" or "smg" => 370,
            "main" => 1150, "airgun" or "cannon" => 960, "naval" => 760, _ => 810
        };
        Vector3 line = piece.Mark - piece.P;
        piece.V = line.LengthSquared() < .0001f ? Vector3.UnitY * speed : Vector3.Normalize(line) * speed;
        piece.Duration = family == "torpedo" ? 380 :
            piece.Form == Form.Missile ? 60 : (int)MathF.Ceiling(10 * (line.Length() + 48) / speed);
    }

    // Local animation only. A missed update never changes the flight speed, and even
    // a marker on the other side of the board cannot snap the heading to a new angle.
    private static void Bend(ref Piece piece)
    {
        if (piece.Mode != Stage.Tracking) return;
        var line = piece.Mark - piece.P;
        if (line.LengthSquared() < .0001f) return;
        float speed = piece.V.Length();
        var heading = piece.V / speed;
        var change = Vector3.Normalize(line) - heading;
        float limit = speed >= 550 ? .115f : .06f;
        if (change.LengthSquared() > limit * limit) change = Vector3.Normalize(change) * limit;
        piece.V = Vector3.Normalize(heading + change) * speed;
    }

    // One simulation frame of jet travel would otherwise exceed its entire hit volume.
    private float ContactRadius(Form form, Body body) =>
        v3 && form == Form.Missile && body.Domain == Domain.Air ? 20 : Radius(body.Kind);

    // Only the referee traverses the board. Contacts are swept over the whole frame
    // in short segments, with finer steps for the narrowest terrain props.
    private bool AdvanceFast(ref Flight flight, int age)
    {
        ref var b = ref flight.Body;
        Bend(ref b);
        bool underwater = sockets[flight.Socket].Part.Family == "torpedo";
        var stride = b.V * .025f;
        int steps = Math.Max(1, (int)MathF.Ceiling(stride.Length() / 2));
        for (int n = 0; n < 4; ++n)
        {
            var last = b.P;
            bool stopped = false;
            for (int s = 1; s <= steps; ++s)
            {
                var p = last + stride * ((float)s / steps);
                if (p.X is < 0 or >= Formation.MapSize || p.Z is < 0 or >= Formation.MapSize)
                {
                    Record(flight, "expire");
                    return false;
                }
                if ((!underwater || p.Z <= Formation.Coast) &&
                    (p.Y <= Terrain.Height(p.X, p.Z) || Terrain.Structure(p.X, p.Y, p.Z, DemolitionTick > 0)))
                {
                    stopped = true;
                    break;
                }
                b.P = p;
            }
            if (Touch(ref flight, last, false) || stopped) return Finish(flight);
        }
        if (age < b.Duration) return true;
        Record(flight, "expire");
        return false;
    }
}
