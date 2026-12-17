using Godot;
using Parallax.Core.Operations;

namespace Parallax.Client;

internal sealed partial class OpEffects
{
    private readonly List<(float Cost, ObjectEvent Event)> releases = [];
    private readonly List<(float Cost, int Row)> streaks = [];
    private int releasedThrough = -1;

    // Positions, flight directions and timestamps come exclusively from this view.
    // This keeps a replay seek deterministic and lets a round outlive its launcher.
    private void DrawReleased(OpView view, OpObjectVisual objects, int followed, float t, int first)
    {
        streaks.Clear();
        releases.Clear();
        // The interpolation clock trails the latest snapshot by up to one tick. Wait
        // for the visible point of contact before starting the burst and its sound.
        int through = t < 1 ? view.Tick - 1 : view.Tick;
        foreach (var e in view.ObjectEvents)
        {
            if (e.Tick > through || view.Tick - e.Tick > 30) continue;
            var shape = OpObjectVisual.Shape(e.Family);
            int clip = e.Kind switch
            {
                "shoot" => shape switch { PropShape.Round => 0, PropShape.Rocket => 4, _ => 1 },
                "blast" => shape switch
                {
                    PropShape.Round => 0,
                    PropShape.Grenade => 1,
                    _ => 2
                },
                "launch" => 4, "plant" => 5, "throw" => 6,
                "bounce" => 7, "smoke" => 8, "light" => 9,
                _ => -1
            };
            if (clip < 0) continue;
            Vector3 p = OpObjectVisual.Point(e);
            if (e.Tick >= first) sound.Cue(listener, p, clip, e.Tick + e.ObjectId + 31 * e.Actor);
            if (e.Kind is "throw" or "smoke" or "light") continue;
            float age = Math.Max(0, now - .1f * e.Tick);
            float life = e.Kind == "blast" ? (shape == PropShape.Round ? .68f : 2.8f) : .55f;
            float d2 = Eye.DistanceSquaredTo(p);
            if (age < life && d2 < 3200f * 3200f)
                releases.Add((followed >= 0 && e.ObjectId == followed ? -1 : (d2 + 50) * (1 + age * 4), e));
        }

        releasedThrough = through;
        for (int i = 0; i < objects.Frame.Count; i++)
        {
            var o = objects.Frame[i];
            if (o.State is "rest" or "armed" || o.Family == "mine") continue;
            var shape = OpObjectVisual.Shape(o.Family);
            if (o.State is not ("smoke" or "light") &&
                shape is not (PropShape.Missile or PropShape.Rocket or PropShape.Round or PropShape.Shell)) continue;
            float d2 = Eye.DistanceSquaredTo(objects.Point(o, t));
            if (d2 < 3200f * 3200f)
                streaks.Add((o.Id == followed ? -1 : d2 * (shape == PropShape.Round ? 4 : 1), i));
        }

        // Give the tracked row first choice of smoke and light instances.
        streaks.Sort(static (a, b) => a.Cost.CompareTo(b.Cost));
        releases.Sort(static (a, b) => a.Cost.CompareTo(b.Cost));
        int events = Math.Min(96, releases.Count), flights = Math.Min(96, streaks.Count);
        for (int i = 0; i < Math.Max(events, flights); i++)
        {
            if (i < events) Release(releases[i].Event);
            if (i >= flights) continue;
            var o = objects.Frame[streaks[i].Row];
            Flight(o, objects.Point(o, t));
        }
    }

    private void Release(in ObjectEvent e)
    {
        float age = Math.Max(0, now - .1f * e.Tick);
        Vector3 p = OpObjectVisual.Point(e);
        var shape = OpObjectVisual.Shape(e.Family);
        int seed = e.ObjectId + 31 * e.Tick;
        switch (e.Kind)
        {
            case "blast":
                float radius = shape switch
                {
                    PropShape.Round => .31f, PropShape.Grenade => 1.45f,
                    PropShape.Missile => 3.8f, PropShape.Mine => 2.1f, _ => 2.6f
                };
                Blast(p, radius, age, seed);
                break;
            case "shoot":
            case "launch":
                float scale = e.Kind == "launch" ? 1.25f : shape == PropShape.Round ? .37f : 1.05f;
                if (age < .16f) Flash(p, scale, 1 - age / .16f);
                Puff(p + Vector3.Up * age, scale * (1 + age * 4),
                    new(.79f, .77f, .74f, .33f * (1 - age / .55f)), seed + age);
                break;
            case "bounce":
            case "plant":
                Puff(p + Vector3.Up * (.06f + age * .32f), .19f + age * .86f,
                    new(.68f, .58f, .42f, .44f * (1 - age / .55f)), seed + age * .33f);
                break;
        }
    }

    private void Flight(in WorldObject o, Vector3 p)
    {
        if (o.State == "light")
        {
            Flash(p, 3.2f + .36f * MathF.Sin(now * 19 + o.Id), .92f);
            return;
        }
        if (o.State == "smoke")
        {
            for (int i = 0; i < 14; ++i)
            {
                float f = Mathf.PosMod(now * .22f + o.Id * .29f + i / 14f, 1);
                float angle = i * 2.39f + o.Id + f;
                Vector3 offset = new(MathF.Cos(angle) * 3 + f * 4, 3.8f, MathF.Sin(angle) * 3);
                Puff(p + offset * f, 1.2f + f * 9,
                    new(.76f, .78f, .8f, .84f * (1 - f * f)), angle);
            }
            return;
        }

        var shape = OpObjectVisual.Shape(o.Family);
        float age = Math.Max(0, now - o.SpawnTick * .1f);
        var v = OpObjectVisual.Velocity(o);
        if (v.LengthSquared() < .01f) return;
        if (shape is PropShape.Round or PropShape.Shell)
        {
            Trace(p - v * Math.Min(age, .036f), p, .94f);
            return;
        }

        float scale = shape == PropShape.Missile ? 1 : .47f;
        Vector3 axis = v.Normalized();
        var exhaust = p - axis * (1.35f * scale);
        float intensity = .84f + .12f * MathF.Sin(now * 48 + o.Id);
        Flash(exhaust, .56f * scale, intensity);
        Line(exhaust, exhaust - axis * (2.7f * scale), .61f * scale, new(1, .29f, .05f, intensity));
        Line(exhaust, exhaust - axis * (1.4f * scale), .27f * scale, new(1, .92f, .63f, intensity));

        // Anchor exhaust to the observed velocity; never infer a destination.
        for (int i = 0; i < 14; i++)
        {
            float elapsed = (i + 1) * .023f;
            if (elapsed > age) break;
            float f = elapsed / .34f;
            float size = (.95f + 4.7f * f) * scale;
            var drift = Vector3.Up * f * f + Vector3.Back * (.23f * f * MathF.Cos(o.Id + now * 4 - f));
            Puff(exhaust - v * elapsed + drift, size, new(.88f, .89f, .93f, .47f * (1 - f)), i + now);
        }
    }

    private void Trace(Vector3 tail, Vector3 head, float alpha)
    {
        float width = Math.Max(.054f, Eye.DistanceTo(head) * .0018f);
        Line(tail, head, width * 3, new(1, .32f, .06f, .4f * alpha));
        Line(tail, head, width, new(1, .91f, .56f, alpha));
    }
}
