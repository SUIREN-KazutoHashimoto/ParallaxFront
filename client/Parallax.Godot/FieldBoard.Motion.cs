using Godot;

namespace Parallax.Client;

internal partial class FieldBoard
{
    // The display follows only already observed positions. Evaluate each segment from the clock,
    // without integrating wheel travel or angular velocity over renderer frames.
    private void Pose(Actor actor)
    {
        if (actor.Fraction < 1)
            actor.Fraction = Mathf.Clamp((float)(elapsed - actor.Departed) / actor.Seconds, 0, 1);
        float t = actor.Fraction;
        float angle = Mathf.AngleDifference(actor.StartYaw, actor.TargetYaw);
        float turn = Mathf.SmoothStep(0, actor.Layer == "air" ? .73f : .47f, t);
        float yaw = actor.StartYaw + angle * turn;
        float swing = turn >= 1 ? 0 : Mathf.Sin(Mathf.Pi * turn) * Mathf.Clamp(angle * .64f, -1, 1);
        var orientation = new Basis(Vector3.Up, yaw);
        var position = actor.Start.Lerp(actor.Target, t);
        float drive = Mathf.SmoothStep(0, .12f, t) * (1 - Mathf.SmoothStep(.83f, 1, t));
        // Round the inside of the turn gently, remaining within a metre of the displayed lane.
        if (t < 1 && Mathf.Abs(angle) > .01f)
        {
            var prior = new Basis(Vector3.Up, actor.StartYaw).X;
            var forward = new Basis(Vector3.Up, actor.TargetYaw).X;
            position += (prior - forward * prior.Dot(forward)) * (8 * t * (1 - t) * (1 - t) * (1 - t));
        }
        var model = actor.Model;
        if (actor.Layer == "ground")
        {
            FitTruck(actor, position, orientation, swing);
            return;
        }
        float climb = Mathf.Atan2(actor.Target.Y - actor.Start.Y, Archipelago.Spacing);
        if (actor.Layer == "air")
        {
            float bank = -.32f * swing;
            float pitch = drive * Mathf.Clamp(climb * .56f, -.21f, .21f);
            orientation *= new Basis(Vector3.Back, pitch) * new Basis(Vector3.Right, bank);
            position.Y = Mathf.Max(position.Y, terrain.Height(position.X, position.Z) + .9f);
            foreach (int sign in WingSides)
            {
                var tip = orientation.Z * (4.15f * sign);
                position.Y = Mathf.Max(position.Y, terrain.Height(position.X + tip.X, position.Z + tip.Z) - tip.Y + .15f);
            }
            model.Transform = new(orientation, position);
            VehicleModels.Animate(model, true, 0, elapsed);
            return;
        }
        bool submerged = actor.Layer == "underwater";
        if (submerged)
        {
            float lower = terrain.Height(position.X, position.Z) + 1.02f;
            float upper = terrain.Sea - .97f;
            position.Y = Mathf.Clamp(position.Y, Mathf.Min(lower, upper), upper);
            orientation *= new Basis(Vector3.Back, drive * Mathf.Clamp(climb * .52f, -.19f, .19f));
        }
        model.Transform = new(orientation, position);
        VehicleModels.AnimateMarine(model, submerged, elapsed, t < 1, drive, swing);
        if (actor.Effect != null)
        {
            actor.Effect.SetShaderParameter("simulation_time", (float)elapsed);
            actor.Effect.SetShaderParameter("drive", drive);
            actor.Effect.SetShaderParameter("bend", swing);
        }
    }

    private static readonly int[] WingSides = [-1, 1];

    private void FitTruck(Actor actor, Vector3 position, Basis heading, float swing)
    {
        const float a = VehicleModels.HalfWheelbase, b = VehicleModels.HalfTrack;
        float Bed(Vector3 p) => terrain.Height(p.X, p.Z);
        var front = heading.X * a;
        var side = heading.Z * b;
        float rearL = Bed(position - front - side), frontL = Bed(position + front - side);
        float rearR = Bed(position - front + side), frontR = Bed(position + front + side);
        float along = (frontL + frontR - rearL - rearR) / (4 * a);
        float across = (rearR + frontR - rearL - frontL) / (4 * b);
        // Fit an orthogonal chassis to the four wheel contacts, keeping clearance over crests.
        var nose = (heading.X + Vector3.Up * along).Normalized();
        var up = (Vector3.Up - heading.X * along - heading.Z * across).Normalized();
        var body = new Basis(nose, up, nose.Cross(up).Normalized());
        position.Y = Mathf.Max(Bed(position) - .29f, (rearL + frontL + rearR + frontR) * .25f);

        // Intersect the suspension axis with the actual relief triangle, rather than placing
        // all four hubs on the chassis plane. The small tread preload hides polygonal contact gaps.
        float Stroke(Vector3 offset)
        {
            var p = position + offset;
            float ground = terrain.Height(p.X, p.Z, out var slope);
            float normalSpeed = up.Y - up.X * slope.X - up.Z * slope.Y;
            return Mathf.Clamp((ground - p.Y) / Mathf.Max(.35f, normalSpeed), -.23f, .038f);
        }
        front = body.X * a;
        side = body.Z * b;
        var stroke = new Vector4(Stroke(-front - side), Stroke(front - side),
            Stroke(-front + side), Stroke(front + side));
        actor.Model.Transform = new(body, position);
        // Whole revolutions per observed step leave the same tread pose after pause or seek.
        float spin = actor.Fraction == 1 ? 0 :
            Mathf.Tau * Mathf.Round(actor.Start.DistanceTo(actor.Target) / (Mathf.Tau * .427f)) * actor.Fraction;
        VehicleModels.Suspension(actor.Model, stroke - Vector4.One * .008f, spin, swing * .29f);
        var contact = actor.Effect!;
        contact.SetShaderParameter("stroke", stroke);
        contact.SetShaderParameter("centre", Stroke(Vector3.Zero));
    }
}
