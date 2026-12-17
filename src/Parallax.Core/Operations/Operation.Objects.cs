using System.Numerics;

namespace Parallax.Core.Operations;

public sealed partial class Operation
{
    private enum Stage { Flying, Tracking, Lost, Arming, Armed, Resting, Cloud, Light }
    private enum Form { Shot, Mine, Toss, Rocket, Missile, Smoke, Flare }
    // Only value types cross into this object's animation/decision step. The game marker is
    // a past, time-stamped observation. No unit, address book or world reference is passed in.
    private struct Piece
    {
        public int Id, Born, Duration, Receiver, Last, Bounces;
        public Form Form;
        public Stage Mode;
        public Vector3 P, Start, Mark, V;
    }
    private struct Flight
    {
        public Piece Body;
        public Courier Queue;
        public int Actor, Socket;
    }
    private int serial;
    private readonly List<Flight> flights = [];
    private readonly List<ObjectEvent> objectHistory = [];
    public IReadOnlyList<ObjectEvent> ObjectEvents => objectHistory;
    private static Form Shape(string family) => family switch
    {
        "mine" => Form.Mine, "smoke" => Form.Smoke, "flare" => Form.Flare, "rocket" => Form.Rocket,
        _ when Missile(family) => Form.Missile,
        _ when Thrown(family) => Form.Toss, _ => Form.Shot
    };
    private void Record(in Flight flight, string kind)
    {
        var p = flight.Body.P;
        var socket = sockets[flight.Socket];
        objectHistory.Add(new(Tick,kind,flight.Body.Id,flight.Actor,socket.Id,socket.Part.Family,p.X,p.Y,p.Z));
    }
    private WorldObject Project(in Flight f)
    {
        var b = f.Body;
        var s = sockets[f.Socket];
        return new(b.Id, f.Actor, s.Id, s.Part.Family, b.Born, b.P.X,b.P.Y,b.P.Z,b.V.X,b.V.Y,b.V.Z,
            b.Mode switch
            {
                Stage.Tracking => "guided", Stage.Armed => "armed", Stage.Arming => "rest",
                Stage.Cloud => "smoke", Stage.Light => "light", Stage.Lost => "lost",
                Stage.Resting => "rest", _ => "flight"
            }, b.Last);
    }
    private void TryRelease(int i)
    {
        ref var unit = ref Units[i];
        if (unit.Mode != Activity.Engage || !CanFight(i) || Tick-unit.LastShot < 27+i%17) return;
        ref readonly var note = ref mail[i].Delivered;
        if (note.Received == 0 || note.Received > Tick || Tick-note.Received > 35) return;
        int rounds = 0;
        for (int k = first[i]; k < first[i+1]; k++)
            if (sockets[k].Pool == Resource.Ammo && Enabled(k)) rounds += slots[k].Remaining;
        int start = first[i], length = first[i+1] - start;
        int key = SelectMount(sockets.AsSpan(start,length),slots.AsSpan(start,length),start,
            bodies[i].Domain, note, rounds, Sq(note.Marker.X-unit.Pose.X) + Sq(note.Marker.Z-unit.Pose.Z));
        if (key < 0) return;
        var socket = sockets[key];
        Form form = Shape(socket.Part.Family);
        var from = Centre(i);
        if (v3 && !InEnvelope(bodies[i], unit.Pose, form, note.Marker - from)) return;
        int receiver = 0;
        if (form == Form.Missile)
        {
            for (int k = key + 1; k < first[i+1] && sockets[k].Parent == key; ++k)
                if (Enabled(k) && sockets[k].Part.Family is "radar" or "radio")
                    receiver = Math.Max(1,4-sockets[k].Part.Capacity);
        }
        if (slots[key].Remaining > 0) --slots[key].Remaining;
        else if (SpendResource(i, Resource.Ammo, 1) == 0) return;
        --unit.Ammo;
        slots[key].Received = note.Received;
        unit.LastShot = Tick;
        if (form == Form.Mine) from.Y = Terrain.Height(from.X,from.Z)+.04f;
        if (form == Form.Missile)
        {
            var angle = unit.Pose.Yaw;
            from += bodies[i].Domain switch
            {
                Domain.Sea => new Vector3(0,9,0),
                Domain.Air => new Vector3(-MathF.Sin(angle)*3,-1,MathF.Cos(angle)*3),
                _ => new Vector3(0,2,0)
            };
        }
        int duration = form switch
        {
            Form.Mine => 0, Form.Shot => 4, Form.Missile => 18, Form.Rocket => 10, _ => 16
        };
        var f = new Flight
        {
            Actor = i, Socket = key, Queue = new() { Address=unit.Contact },
            Body = new()
            {
                Id = ++serial, Born = Tick, Duration = duration, P = from, Start = from,
                Mark = note.Marker, Form = form, Receiver = receiver, Last = note.Received,
                Mode = form == Form.Mine ? Stage.Arming :
                    receiver > 0 ? Stage.Tracking : form == Form.Missile ? Stage.Lost : Stage.Flying
            }
        };
        if (v3 && form is Form.Shot or Form.Rocket or Form.Missile)
            LaunchProjectile(ref f.Body, socket.Part.Family);
        else if (duration != 0) f.Body.V = (Animate(f.Body,.25f)-from)*40;
        flights.Add(f);
        Record(f,form switch
        {
            Form.Mine => "plant", Form.Missile => "launch",
            Form.Toss or Form.Flare or Form.Smoke => "throw", _ => "shoot"
        });
        if (f.Body.Mode == Stage.Lost) Record(f,"lost");
    }

    private static void ReadNotice(ref Piece body, in Receipt incoming, int tick)
    {
        if (body.Form != Form.Missile || body.Receiver == 0) return;
        if (incoming.Received > body.Last && incoming.Received <= tick)
        {
            body.Mark = incoming.Marker;
            body.Last = incoming.Received;
            body.Mode = Stage.Tracking;
        }
        if (tick - Math.Max(body.Born,body.Last) > 6) body.Mode = Stage.Lost;
    }

    // Deterministic game curves. An update changes the remaining animation segment only.
    private static Vector3 Animate(in Piece body, float age)
    {
        float t = Math.Min(age/body.Duration, 1);
        float lift = body.Form switch
        {
            Form.Flare => 21, Form.Toss or Form.Smoke => 5, Form.Missile => 3, _ => .3f
        };
        return Vector3.Lerp(body.Start,body.Mark,t) + Vector3.UnitY*(4*lift*t*(1-t));
    }

    private void AdvanceObjects()
    {
        int used = 0;
        for (int k = 0; k < flights.Count; k++)
        {
            var f = flights[k];
            if (Advance(ref f)) flights[used++] = f;
        }
        flights.RemoveRange(used,flights.Count-used);
        for (int i = 0; i < Units.Length; ++i) TryRelease(i);
    }

    private bool Advance(ref Flight f)
    {
        ref var b = ref f.Body;
        int age = Tick - b.Born;
        if (b.Mode is Stage.Cloud or Stage.Light)
        {
            if (b.Mode == Stage.Light)
                b.P.Y = Math.Max(Terrain.Height(b.P.X,b.P.Z)+.3f,b.P.Y-.28f);
            if (age < (b.Mode == Stage.Cloud ? 128 : 78)) return true;
            Record(f,"expire");
            return false;
        }
        if (b.Form == Form.Mine)
        {
            if (age < 20) return true;
            if (b.Mode == Stage.Arming) { b.Mode = Stage.Armed; Record(f,"armed"); }
            if (!Touch(ref f, b.P, true)) return true;
            return Finish(f);
        }
        var receipt = Route(ref f.Queue,b);
        var before = b.Mode;
        ReadNotice(ref b,receipt,Tick);
        if (receipt.Received != 0) Record(f,"update");
        else if (b.Mode != before) Record(f,"lost");

        bool tossed = b.Form is Form.Toss or Form.Smoke or Form.Flare;
        if (v3 && !tossed) return AdvanceFast(ref f,age);
        for (int n = 1; n <= 4 && b.Mode != Stage.Resting; n++)
        {
            Vector3 last = b.P;
            float elapsed = age-1 + n*.25f;
            if (elapsed <= b.Duration && b.Bounces == 0)
            {
                var nextPoint = Animate(b,elapsed);
                if (b.Form == Form.Missile)
                {
                    // Blend a changed game marker over the remaining frames to avoid teleports.
                    float fwd = 1 / (4*(b.Duration - elapsed)+1);
                    nextPoint = Vector3.Lerp(last,b.Mark,fwd);
                }
                b.P = nextPoint;
                b.V = (b.P-last)*40;
            }
            else
            {
                b.V.Y -= .8f;
                b.P += b.V*.025f;
            }
            if (b.P.X is < 0 or >= Formation.MapSize || b.P.Z is < 0 or >= Formation.MapSize)
            {
                Record(f,"expire");
                return false;
            }
            float floor = Terrain.Height(b.P.X,b.P.Z);
            bool wall = Terrain.Structure(b.P.X,b.P.Y,b.P.Z, DemolitionTick > 0);
            bool ground = b.P.Y <= floor;
            if (tossed)
            {
                if (b.Form == Form.Flare && age >= 8)
                {
                    b.Mode=Stage.Light; b.V = new(0,-2.8f,0); Record(f,"light"); return true;
                }
                if (!wall && !ground) continue;
                if (wall) b.P = last;
                else b.P.Y = floor + .08f;
                b.V *= wall ? -.22f : .16f;
                b.V.Y = Math.Min(3f,Math.Abs(b.V.Y));
                if (++b.Bounces >= 2 || wall) { b.Mode = Stage.Resting; b.V = default; }
                Record(f,"bounce");
                continue;
            }
            if (ground || wall)
            {
                b.P = wall ? last : new(b.P.X,floor,b.P.Z);
                return Finish(f);
            }
            if (Touch(ref f,last,false)) return Finish(f);
        }
        if (!tossed && age >= b.Duration) return Finish(f);
        if (tossed && age >= 26)
        {
            if (b.Form == Form.Smoke) { b.Mode = Stage.Cloud; b.V = default; Record(f,"smoke"); return true; }
            return Finish(f);
        }
        return true;
    }

    private static float Radius(Kind kind) => kind switch
    {
        Kind.Infantry => 1.2f, Kind.Warship => 10, Kind.Boat or Kind.Support => 6,
        Kind.Jet or Kind.Delta or Kind.Sweep or Kind.Twin or Kind.Cargo => 5, _ => 3
    };
    private static float SegmentPoint(Vector3 point,Vector3 a,Vector3 b)
    {
        var d = b-a;
        return Math.Clamp(Vector3.Dot(point-a,d)/Math.Max(.0001f,d.LengthSquared()),0,1);
    }

    private bool Touch(ref Flight f, Vector3 previous, bool mine)
    {
        var p = f.Body.P;
        float nearest = float.MaxValue;
        int firstBand = mine ? (int)Domain.Ground : 0;
        int lastBand = mine ? (int)Domain.Ground : 3;
        for (int band = firstBand; band <= lastBand; ++band)
        {
            int sector = Sector((Domain)band, new Motion { X=p.X,Z=p.Z });
            for (int dz = -1; dz <= 1; ++dz)
            for (int dx = -1; dx <= 1; ++dx)
            {
                if ((uint)((sector & 63) + dx) >= 64 || (uint)(((sector >> 6) & 63) + dz) >= 64) continue;
                for (int j = heads[sector+dz*64+dx]; j >= 0; j = next[j])
                {
                    if (Relief(j) || !Deployed(j) || (!mine && (j == f.Actor || Roster[j].Team == Roster[f.Actor].Team))) continue;
                    Vector3 point = Centre(j);
                    float t = SegmentPoint(point,previous,p);
                    if (t < nearest && Vector3.DistanceSquared(point,Vector3.Lerp(previous,p,t)) <= Sq(ContactRadius(f.Body.Form,bodies[j])))
                        nearest = t;
                }
            }
        }
        if (nearest > 1) return false;
        f.Body.P = Vector3.Lerp(previous,p,nearest);
        return true;
    }

    private bool Finish(in Flight f)
    {
        var p = f.Body.P;
        var weapon = sockets[f.Socket].Part;
        bool area = f.Body.Form != Form.Shot;
        float reach = v3 && f.Body.Form == Form.Missile ? 24 : 16;
        float extra = area ? 4 : .65f;
        Record(f,"blast");
        for (int j = 0; j < Units.Length; j++)
        {
            if (!Active(Units[j]) || !Deployed(j) || Relief(j) || (!area && Roster[j].Team == Roster[f.Actor].Team)) continue;
            var q = Units[j].Pose;
            if (Math.Abs(q.X-p.X)>reach || Math.Abs(q.Z-p.Z)>reach) continue;
            if (Vector3.DistanceSquared(Centre(j),p) > Sq(extra + ContactRadius(f.Body.Form,bodies[j]))) continue;
            int amount = Math.Max(3,10+weapon.Power*2 - Profiles[j].Armor + (Tick+f.Actor)%4);
            damage[j] += amount;
            Events.Add(new(Tick,"impact",f.Actor,j,amount));
            if (!area) break;
        }
        return false;
    }
}
