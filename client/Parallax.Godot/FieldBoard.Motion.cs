using Godot;
using Parallax.App.Fields;
using Parallax.Core.Fields;

namespace Parallax.Client;

internal partial class FieldBoard
{
    // Several visitors can be credited at one stop. Separate just the displayed models, never the
    // logical locations, and never use unseen actors to determine who else occupies a cell.
    private Dictionary<string, Vector3> SharedCells(SurveyView next)
    {
        Dictionary<string, Vector3> offsets = new(StringComparer.Ordinal);
        if (Editing != null || next.Units.Length < 2) return offsets;
        foreach (var cell in next.Units.GroupBy(u => (u.Layer, u.Position)))
        {
            int count = cell.Count();
            if (count <= 1) continue;
            var point = terrain.At(cell.Key.Position);
            int index = 0;
            foreach (var unit in cell.OrderBy(u => u.Id, StringComparer.Ordinal))
            {
                if (cell.Key.Layer == "air")
                {
                    // A little separation in height keeps crossing wings clear even as the models turn.
                    float spacing = Mathf.Min(3.9f, 15.6f / (count - 1));
                    offsets[unit.Id] = Vector3.Up * (index++ * spacing);
                    continue;
                }
                float radius = cell.Key.Layer switch { "surface" => 4.52f, "underwater" => 2.21f, _ => 2.72f };
                float angle = Mathf.Tau * index++ / count;
                float distance = Mathf.Min(6f, radius / Mathf.Sin(Mathf.Pi / count));
                var shift = new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle)) * distance;
                float y = terrain.Height(point.X + shift.X, point.Z + shift.Z);
                if ((cell.Key.Layer == "ground") == (y <= terrain.Sea)) shift *= .48f;
                offsets[unit.Id] = shift;
            }
        }
        return offsets;
    }

    // The display follows only already observed positions. Evaluate each segment from the clock,
    // without integrating wheel travel or angular velocity over renderer frames.
    private void Pose(Actor actor)
    {
        PoseBody(actor);
        if (actor.Cargo != null) VehicleModels.PoseCargoKit(actor.Cargo);
        if (actor.Kit == null) return;
        float phase = (float)(elapsed % (ArenaReferee.Period / (double)FieldScenario.TickHz));
        var receipt = actor.Receipt;
        float hp = receipt == null ? 1 : (float)receipt.Hp / actor.Profile!.MaxHp;
        VehicleModels.PoseArenaKit(actor.Kit, phase, hp, receipt?.LastCard ?? 0, hp <= 0);
    }

    private void PoseBody(Actor actor)
    {
        if (actor.Fraction < 1)
            actor.Fraction = Mathf.Clamp((float)(elapsed - actor.Departed) / actor.Seconds, 0, 1);
        float t = actor.Fraction;
        float angle = Mathf.AngleDifference(actor.StartYaw, actor.TargetYaw);
        bool large = actor.Shape is "ship" or "jet";
        bool armor = actor.Shape is "tank" or "carrier";
        float turning = large ? .94f : armor ? .66f : actor.Layer == "air" ? .73f : .47f;
        float turn = Mathf.SmoothStep(0, turning, t);
        float yaw = actor.StartYaw + angle * turn;
        float swing = turn >= 1 ? 0 : Mathf.Sin(Mathf.Pi * turn) * Mathf.Clamp(angle * .64f, -1, 1);
        var orientation = new Basis(Vector3.Up, yaw);
        var position = actor.Start.Lerp(actor.Target, t);
        float Activity(float fade) => actor.TravelStart is double start
            ? Mathf.SmoothStep(0, .31f, (float)(elapsed - start)) *
                (1 - Mathf.SmoothStep(0, fade, (float)(elapsed - actor.Departed - actor.Seconds)))
            : 0;
        float drive = Mathf.SmoothStep(0, .12f, t) * (1 - Mathf.SmoothStep(.83f, 1, t));
        // Round a change of direction using only the previous and current visible segment.
        if (actor.Shape == "jet" && actor.BankStart is double bankStart)
        {
            // Spread the roll across up to three already-observed intervals. An analytic
            // offset carries the entry velocity through the corner, with zero drift at exit.
            float duration = Mathf.Min(1.18f, actor.Seconds * 3);
            float phase = Mathf.Clamp((float)(elapsed - bankStart) / duration, 0, 1);
            float delta = Mathf.AngleDifference(actor.EntryYaw, actor.TargetYaw);
            float roll = Mathf.SmoothStep(0, .84f, phase);
            orientation = new Basis(Vector3.Up, actor.EntryYaw + delta * roll);
            swing = Mathf.Sin(Mathf.Pi * phase) * Mathf.Clamp(delta * .68f, -1, 1);
            var from = new Basis(Vector3.Up, actor.EntryYaw).X;
            var to = new Basis(Vector3.Up, actor.TargetYaw).X;
            float decay = 1 - phase;
            float arc = phase * decay * decay * decay * Archipelago.Spacing * duration / actor.Seconds;
            position += (from - to) * arc;
            if (from.Dot(to) < -.97f)
                position -= from.Cross(Vector3.Up) * (Mathf.Sign(delta) * arc * phase * 3);
            if (phase >= 1) actor.BankStart = null;
        }
        else if (t < 1 && Mathf.Abs(angle) > .01f)
        {
            var prior = new Basis(Vector3.Up, actor.StartYaw).X;
            var forward = new Basis(Vector3.Up, actor.TargetYaw).X;
            var lateral = prior - forward * prior.Dot(forward);
            if ((large || armor || actor.Shape == "infantry") && actor.Start.DistanceTo(actor.Target) > 10)
            {
                // Hermite correction: depart along the previous heading and meet the next
                // displayed cell along the new heading. No future waypoint is sampled.
                float k = large ? 1.32f : armor ? 1f : .56f;
                float reach = t * (1 - t) * (1 - t);
                var curve = lateral * k - forward;
                if (prior.Dot(forward) < -.98f)
                {
                    // Opposite headings need a side arc to avoid reversing through the body.
                    var right = new Basis(Vector3.Up, actor.StartYaw).Z;
                    curve = -forward * 1.65f - right * Mathf.Sign(angle) * (3.7f * t);
                }
                position += curve * (Archipelago.Spacing * reach);
            }
            else position += lateral * (8 * t * (1 - t) * (1 - t) * (1 - t));
        }
        var model = actor.Model;
        if (actor.Shape == "infantry")
        {
            position.Y = terrain.Height(position.X, position.Z, out var slope);
            model.Transform = new(orientation, position);
            float along = slope.X * orientation.X.X + slope.Y * orientation.X.Z;
            float gait = Activity(.24f);
            VehicleModels.March(model, t * Archipelago.Spacing, gait, elapsed, along);
            return;
        }
        if (actor.Layer == "ground")
        {
            FitTruck(actor, position, orientation, swing);
            if (armor && actor.Effect != null)
            {
                actor.Effect.SetShaderParameter("clock", (float)elapsed);
                actor.Effect.SetShaderParameter("bend", swing);
                actor.Effect.SetShaderParameter("activity", Activity(.78f));
            }
            return;
        }
        float climb = Mathf.Atan2(actor.Target.Y - actor.Start.Y, Archipelago.Spacing);
        if (actor.Layer == "air")
        {
            bool jet = actor.Shape == "jet";
            float bank = (jet ? -.65f : -.32f) * swing;
            float pitch = drive * Mathf.Clamp(climb * .56f, -.21f, .21f);
            if (jet && t < 1)
            {
                pitch += .017f * swing * swing + .008f * Mathf.Sin((float)elapsed * 2.18f);
                bank += .019f * Mathf.Sin((float)elapsed * 1.84f);
            }
            orientation *= new Basis(Vector3.Back, pitch) * new Basis(Vector3.Right, bank);
            position.Y = Mathf.Max(position.Y, terrain.Height(position.X, position.Z) + (jet ? 1.6f : .9f));
            foreach (int sign in WingSides)
            {
                var tip = orientation.Z * ((jet ? 5.44f : 4.15f) * sign);
                position.Y = Mathf.Max(position.Y, terrain.Height(position.X + tip.X, position.Z + tip.Z) - tip.Y + .15f);
                if (!jet) continue;
                var end = orientation.X * (6.75f * sign);
                position.Y = Mathf.Max(position.Y, terrain.Height(position.X + end.X, position.Z + end.Z) - end.Y + 1.1f);
            }
            model.Transform = new(orientation, position);
            if (jet) VehicleModels.FlyJet(model, bank, pitch, t < 1 ? 1 : .27f, elapsed);
            else VehicleModels.Animate(model, true, 0, elapsed);
            return;
        }
        bool submerged = actor.Layer == "underwater";
        if (!submerged) drive = Activity(1.1f);
        if (submerged)
        {
            float lower = terrain.Height(position.X, position.Z) + 1.02f;
            float upper = terrain.Sea - .97f;
            position.Y = Mathf.Clamp(position.Y, Mathf.Min(lower, upper), upper);
            orientation *= new Basis(Vector3.Back, drive * Mathf.Clamp(climb * .52f, -.19f, .19f));
        }
        model.Transform = new(orientation, position);
        if (actor.Shape == "ship") VehicleModels.SailShip(model, swing, drive, elapsed);
        else VehicleModels.AnimateMarine(model, submerged, elapsed, t < 1, drive, swing);
        if (actor.Effect != null)
        {
            actor.Effect.SetShaderParameter("simulation_time", (float)elapsed);
            actor.Effect.SetShaderParameter("drive", drive);
            actor.Effect.SetShaderParameter("bend", swing);
        }
    }

    // Only the nearest two projected vehicles need local lights. Their position and beam
    // follow the displayed chassis, including pitch on slopes. Unshown vehicles emit no light.
    private readonly List<SpotLight3D> headlights = [];
    private void NightLighting()
    {
        int used = 0;
        if (terrain.Night && Quality != Detail.Light && !Underwater)
        {
            foreach (var unit in actors.Values.Where(a => a.Model.Visible && a.Layer == "ground" && a.Shape != "infantry" &&
                a.Model.Position.DistanceSquaredTo(camera.Position) < 100 * 100)
                .OrderBy(a => a.Model.Position.DistanceSquaredTo(camera.Position)).Take(2))
            {
                foreach (int side in WingSides)
                {
                    if (used == headlights.Count)
                    {
                        var spot = new SpotLight3D
                        {
                            LightColor = new("ffe0b5"), LightEnergy = 2.5f, LightSpecular = .12f,
                            SpotRange = 21, SpotAngle = 21, SpotAngleAttenuation = .60f, SpotAttenuation = 1.38f
                        };
                        headlights.Add(spot);
                        scene.AddChild(spot);
                    }
                    var lamp = headlights[used++];
                    lamp.Transform = unit.Model.Transform * new Transform3D(
                        Basis.LookingAt(new Vector3(1, -.15f, side * .105f), Vector3.Up),
                        unit.Shape switch
                        {
                            "tank" => new(3.32f, 1.23f, side * 1.17f),
                            "carrier" => new(3.22f, 1.39f, side * 1.02f),
                            _ => new(2.225f, 1.054f, side * .674f)
                        });
                    lamp.Visible = true;
                }
            }
        }
        for (int i = used; i < headlights.Count; i++) headlights[i].Visible = false;
    }

    private static readonly int[] WingSides = [-1, 1];

    private void FitTruck(Actor actor, Vector3 position, Basis heading, float swing)
    {
        var (a, b) = actor.Shape switch
        {
            "tank" => (VehicleModels.TankHalfWheelbase, VehicleModels.TankHalfTrack),
            "carrier" => (VehicleModels.CarrierHalfWheelbase, VehicleModels.CarrierHalfTrack),
            _ => (VehicleModels.HalfWheelbase, VehicleModels.HalfTrack)
        };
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
        if (actor.Shape is "tank" or "carrier")
        {
            VehicleModels.RollArmor(actor.Model, actor.Shape == "tank", actor.Fraction * Archipelago.Spacing, swing, stroke);
            return;
        }
        // Whole revolutions per observed step leave the same tread pose after pause or seek.
        float spin = actor.Fraction == 1 ? 0 :
            Mathf.Tau * Mathf.Round(actor.Start.DistanceTo(actor.Target) / (Mathf.Tau * .427f)) * actor.Fraction;
        VehicleModels.Suspension(actor.Model, stroke - Vector4.One * .008f, spin, swing * .29f);
        var contact = actor.Effect!;
        contact.SetShaderParameter("stroke", stroke);
        contact.SetShaderParameter("centre", Stroke(Vector3.Zero));
    }
}
