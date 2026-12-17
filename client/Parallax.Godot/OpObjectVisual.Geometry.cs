using Godot;

namespace Parallax.Client;

internal static partial class VehicleModels
{
    // One mesh per silhouette. Colour bands remain readable in an orbiting close-up.
    internal static Mesh OperationProp(PropShape shape)
    {
        var p = new Parts();
        var enamel = new Color("667486");
        var zinc = new Color("979b9c");
        var frost = new Color("d5d8d3");
        var teal = new Color("48859a");
        var X = Vector3.Right;
        var Y = Vector3.Up;

        void Disc(Color tint, float y, float h, float radius) =>
            p.Rod(tint, Y * (y - h * .5f), Y * (y + h * .5f), radius, 20);

        Vector3[] Ring(float along, float radius, bool upright = false)
        {
            var ring = new Vector3[16];
            for (int i = 0; i < ring.Length; i++)
            {
                float a = i * Mathf.Tau / ring.Length;
                float u = Mathf.Cos(a) * radius, v = Mathf.Sin(a) * radius;
                ring[i] = upright ? new(u, along, v) : new(along, u, v);
            }
            return ring;
        }

        switch (shape)
        {
            case PropShape.Mine:
                p.Loft([Ring(-.043f, .13f, true), Ring(-.03f, .167f, true),
                    Ring(.017f, .167f, true), Ring(.037f,.138f,true)], (i, _) => i == 0 ? Rubber : Olive);
                Disc(Rubber, -.003f, .009f, .168f);
                Disc(Graphite, .036f, .008f, .107f);
                Disc(Sage, .041f, .01f, .093f);
                for (int i = 0; i < 12; ++i)
                {
                    var spin = new Basis(Y, i * Mathf.Tau / 12);
                    p.Box(i % 6 == 0 ? Amber : Graphite, spin.X * .124f + Y * .038f,
                        new(.026f, .008f, .013f), spin);
                }
                break;
            case PropShape.Grenade:
                p.Loft([Ring(-.056f,.023f,true), Ring(-.043f,.041f,true), Ring(-.008f,.052f,true),
                    Ring(.026f,.046f,true), Ring(.044f,.024f,true)], (s,i) => (s + i) % 2 == 0 ? Olive : Sage, false);
                Disc(Graphite, -.008f,.004f,.0525f);
                Disc(Amber, .023f,.006f,.0475f);
                Disc(Graphite,.051f,.018f,.024f);
                p.Box(Alloy, new(.012f,.062f,0), new(.062f,.006f,.018f));
                p.Box(zinc, new(.05f,.025f,0), new(.006f,.076f,.017f), new Basis(Vector3.Back, .22f));
                break;
            case PropShape.Smoke or PropShape.Flare:
                bool signal = shape == PropShape.Flare;
                Disc(signal ? Amber : enamel, 0,.173f,.045f);
                Disc(Ivory, .01f,.054f,.0455f);
                Disc(signal ? Red : teal, .01f,.022f,.046f);
                Disc(Graphite, .085f,.013f,.046f);
                Disc(zinc, -.084f,.005f,.046f);
                Disc(Sage, .097f,.012f,.022f);
                break;
            case PropShape.Missile or PropShape.Rocket:
                bool rocket = shape == PropShape.Rocket;
                float h = rocket ? .63f : 1.35f;
                float r = rocket ? .071f : .097f;
                p.Loft([Ring(-h, .78f*r), Ring(-h*.92f, r), Ring(.60f*h,r), Ring(.81f*h,.79f*r),
                    Ring(.95f*h,.36f*r), Ring(h,.059f*r)],
                    (s, _) => s switch { 0 => Graphite, 1 => rocket ? Sage : frost, 2 => zinc, _ => enamel });
                p.Rod(Rubber, -X*(h+.008f), -X*h, r*.68f, 16);
                foreach (float x in new[] { -.47f, .33f, .54f })
                    p.Rod(x < 0 ? Graphite : x < .50f ? teal : Amber, X*x*h, X*(x+.042f)*h, r+.002f, 16);
                for (int i = 0; i < 4; i++)
                {
                    var spin = new Basis(X, i * Mathf.Pi / 2 + Mathf.Pi / 4);
                    Vector3[] Edge(float front, float back, float span) =>
                    [
                        spin * new Vector3(back*h,span*r,-.01f), spin * new Vector3(back*h,span*r,.01f),
                        spin * new Vector3(front*h,span*r,.01f), spin * new Vector3(front*h,span*r,-.01f)
                    ];
                    p.Loft([Edge(-.61f,-.95f,.83f), Edge(-.83f,-.96f,rocket ? 2 : 3.4f)], (_,_) => zinc, false);
                    if (!rocket)
                        p.Loft([Edge(.22f,-.19f,.91f), Edge(-.04f,-.17f,2.41f)], (_,_) => frost, false);
                }
                break;
            case PropShape.Shell or PropShape.Round:
                bool small = shape == PropShape.Round;
                float extent = small ? .036f : .21f, bore = small ? .012f : .065f;
                p.Loft([Ring(-extent,bore),Ring(extent*.29f,bore),Ring(extent,.12f*bore)],
                    (s, _) => s == 0 ? Graphite : Sand);
                p.Rod(Amber, X*(-.8f*extent), X*(-.6f*extent), bore*1.06f);
                break;
        }
        return p.Mesh();
    }
}

internal enum PropShape { Mine, Grenade, Smoke, Flare, Missile, Rocket, Shell, Round }
