using Godot;
using Parallax.Core.Operations;

namespace Parallax.Client;

internal static partial class VehicleModels
{
    internal static float Stance(Kind kind) => kind switch
    {
        Kind.Cargo => 3.03f, Kind.Helicopter => 1.74f, Kind.Tilt => .84f, _ => 1.94f
    };

    // Low and high detail share one set of struts and tyres, so a change of LOD
    // does not alter the contact patch during a roll-out.
    internal static Mesh OperationGear(Kind kind)
    {
        Parts p = new();
        bool cargo = kind == Kind.Cargo, tilt = kind == Kind.Tilt;
        float reach = cargo ? 2.06f : tilt ? .4f : 1;
        float height = Stance(kind);
        void Leg(float x, float z, float radius)
        {
            Vector3 hub = new(x, radius - height, z);
            Vector3 top = new(x + .18f * reach, -.26f * height, .48f * z);
            var side = Vector3.Back * radius;
            p.Rod(Alloy, top, hub, radius * .21f, 8);
            p.Rod(Graphite, top - Vector3.Right * (.44f * reach), hub, radius * .12f, 6);
            p.Rod(Rubber, hub - side * .36f, hub + side * .36f, radius, 14);
            p.Rod(Alloy, hub - side * .38f, hub + side * .38f, radius * .53f, 10);
        }
        Leg(reach * 3.18f, 0, tilt ? .104f : cargo ? .364f : .212f);
        foreach (int s in Sides)
        {
            Leg(-reach * 1.13f, s * reach * 1.21f, tilt ? .115f : cargo ? .48f : .333f);
            if (cargo) Leg(-1.23f, s * 2.49f, .48f);
        }
        return p.Mesh();
    }

    internal static Mesh OperationPod(Kind kind)
    {
        Parts p = new();
        float x = kind == Kind.Jet ? .9f : 1.3f;
        p.Box(Graphite, new(x,-.68f,0), new(1.4f,.39f,.46f));
        p.Rod(Alloy, new(x - 1,-.99f,0), new(x + .82f,-.99f,0), .36f, 12);
        p.Rod(Graphite, new(x + .82f,-.99f,0), new(x + 1.01f,-.99f,0), .31f, 12);
        p.Rod(Glass, new(x + 1,-.99f,0), new(x + 1.1f,-.99f,0), .22f, 12);
        return p.Mesh();
    }

    // Distant geometry shares the local +X forward axis and footprint with each detailed model.
    // The magenta paint channel is replaced by the projected team's colour in OpPopulation.
    internal static Mesh OperationHull(Kind kind, bool far)
    {
        Parts p = new();
        var stripe = new Color(1, 0, 1);
        var iron = new Color("444f53");
        var blue = new Color("788589");
        var moss = new Color("6a6e51");
        var gray = new Color("889298");
        var canvas = new Color("827c60");
        if (kind == Kind.Infantry)
        {
            if (far)
            {
                p.Box(Olive,new(0,.63f,0),new(.36f,1.26f,.47f));
                p.Box(stripe,new(0,1.35f,0),new(.36f,.18f,.53f));
                p.Box(Graphite,new(0,1.62f,0),new(.31f,.36f,.31f));
            }
            else
            {
                p.Box(Olive,new(0,1.19f,0),new(.30f,.58f,.4f));
                p.Box(moss,new(-.22f,1.22f,0),new(.22f,.56f,.37f));
                p.Box(stripe,new(-.23f,1.35f,0),new(.23f,.07f,.39f));
                p.Box(Graphite,new(.02f,1.59f,0),new(.22f,.27f,.23f));
                p.Box(moss,new(.035f,1.74f,0),new(.3f,.17f,.305f));
                foreach (int s in Sides)
                {
                    p.Box(Olive,new(0,.46f,s*.119f),new(.19f,.92f,.185f));
                    p.Box(Rubber,new(.04f,.088f,s*.12f),new(.28f,.17f,.18f));
                    p.Box(moss,new(.08f,1.25f,s*.275f),new(.19f,.49f,.14f),new Basis(Vector3.Back,.31f));
                    p.Box(stripe,new(.037f,1.365f,s*.275f),new(.2f,.08f,.15f));
                }
            }
        }
        else if (kind <= Kind.Recovery)
        {
            bool truck = kind >= Kind.Truck;
            bool tracks = kind <= Kind.HeavyTank;
            float l = kind switch
            {
                Kind.LightTank => 5.6f, Kind.Tank => 6.6f, Kind.HeavyTank => 7.6f,
                Kind.Four => 4.4f, Kind.Six => 5.4f, Kind.Eight => 6.4f, Kind.Truck => 4.5f, _ => 6.7f
            };
            float w = kind switch
            {
                Kind.LightTank => 3, Kind.Tank => 3.4f, Kind.HeavyTank => 4,
                Kind.Four => 2.3f, Kind.Six => 2.6f, Kind.Eight => 2.8f, Kind.Truck => 2, _ => 2.5f
            };
            if (tracks)
            {
                foreach (int s in Sides)
                {
                    float z = s*w*.37f;
                    p.Panel(Rubber,z,w*.21f,[
                        new(-l*.5f,.87f),new(-l*.37f,.02f),new(l*.36f,.02f),new(l*.5f,.87f)]);
                    for (int j = 0; j < 6; j++)
                    {
                        float x = l*(.34f-.135f*j);
                        p.Rod(Olive,new(x,.42f,z),new(x,.42f,s*w*.49f),.362f,6);
                    }
                    p.Box(moss,new(0,.91f,z),new(l,.43f,w*.247f));
                    p.Box(stripe,new(-l*.21f,.92f,z),new(.43f,.44f,w*.26f));
                }
                p.Panel(Olive,0,w*.75f,[
                    new(-l*.48f,.66f),new(l*.45f,.66f),new(l*.5f,1.05f),new(l*.27f,1.56f),new(-l*.47f,1.4f)]);
                p.Panel(moss,0,w*.65f,[
                    new(-l*.3f,1.4f),new(l*.23f,1.4f),new(l*.15f,2.12f),new(-l*.24f,2.26f)]);
                p.Box(stripe,new(-l*.16f,1.8f,0),new(.33f,.82f,w*.66f));
                p.Box(Olive,new(-l*.13f,2.26f,.4f),new(.84f,.23f,.71f));
                p.Rod(Graphite,new(.15f*l,1.9f,0),new(.76f*l,2,0),.105f,6);
            }
            else
            {
                int axles = kind switch { Kind.Four or Kind.Truck => 2, Kind.Eight => 4, _ => 3 };
                float r = truck ? .435f : .55f;
                for (int j = 0; j < axles; j++)
                {
                    float x = l * (.33f - (truck && j > 0 && axles == 3 ? (j==1 ? .50f : .68f) : .66f*j/(axles-1)));
                    foreach (int s in Sides)
                    {
                        p.Rod(Rubber,new(x,r,s*w*.32f),new(x,r,s*w*.5f),r,10);
                        p.Rod(Olive,new(x,r,s*w*.5f),new(x,r,s*w*.515f),r*.58f,7);
                    }
                }
                if (truck)
                {
                    p.Box(Olive,new(0,.85f,0),new(l,.48f,w*.95f));
                    p.Box(Sage,new(l*.25f,1.33f,0),new(l*.47f,.56f,w*.93f));
                    p.Box(Glass,new(l*.16f,1.92f,0),new(l*.30f,.62f,w*.9f));
                    p.Box(Olive,new(l*.15f,2.24f,0),new(l*.32f,.12f,w*.94f));
                    p.Box(stripe,new(l*.14f,1.36f,0),new(.33f,.45f,w*.95f));
                    if (kind == Kind.Transport)
                        p.Box(canvas,new(-l*.25f,1.88f,0),new(l*.48f,1.63f,w*.95f));
                    else if (kind == Kind.Recovery)
                    {
                        p.Box(Olive,new(-1.02f,1.63f,0),new(1.08f,1.05f,1.3f));
                        p.Rod(Amber,new(-1,1.78f,0),new(-3.62f,3.12f,0),.22f,6);
                    }
                    else foreach (int s in Sides)
                        p.Box(Sage,new(-l*.24f,1.29f,w*.43f*s),new(l*.49f,.54f,.14f));
                }
                else
                {
                    p.Panel(Olive,0,w*.90f,[new(-l*.48f,.77f),new(l*.43f,.77f),
                        new(l*.5f,1.34f),new(l*.21f,2.16f),new(-l*.5f,2.16f)]);
                    p.Box(stripe,new(-l*.29f,1.66f,0),new(.32f,1.05f,w*.92f));
                    p.Box(moss,new(0,2.31f,0),new(1.29f,.39f,1.2f));
                    p.Box(Glass,new(l*.25f,2,0),new(l*.11f,.24f,w*.75f));
                }
            }
        }
        else if (kind <= Kind.Tilt)
        {
            if (kind == Kind.Helicopter)
            {
                p.Panel(Olive,0,2.47f,[new(-4,.05f),new(-2,-1),new(2.58f,-1),new(3.73f,.11f),
                    new(2.08f,1.32f),new(-2.3f,1.32f)]);
                p.Box(Glass,new(1.87f,.46f,0),new(2.2f,.83f,2.49f));
                p.Box(stripe,new(-1.51f,.2f,0),new(.49f,2.18f,2.52f));
                p.Rod(Olive,new(-1.41f,0,0),new(-9.49f,1.34f,0),.36f,7);
                p.Box(Sage,new(-9.16f,1.32f,0),new(1.28f,.47f,.64f));
                p.Rod(Rubber,new(0,1,0),new(0,2,0),.19f,6);
                p.Box(Graphite,new(0,2.12f,0),new(13,.07f,.28f));
                p.Box(Graphite,new(0,2.12f,0),new(.28f,.07f,13));
                foreach (int s in Sides)
                {
                    p.Rod(Graphite,new(0,-.93f,s),new(0,-1.44f,1.36f*s),.11f,5);
                    p.Rod(Graphite,new(-2.74f,-1.44f,1.36f*s),new(2.58f,-1.44f,1.36f*s),.09f,5);
                }
            }
            else if (kind == Kind.Tilt) return DistantHull("air",stripe);
            else
            {
                bool cargo = kind == Kind.Cargo;
                float l = kind switch { Kind.Jet => 12, Kind.Sweep => 16, Kind.Cargo => 24, _ => 14 };
                float w = kind switch { Kind.Jet => 9, Kind.Twin => 11, Kind.Delta => 13, Kind.Cargo => 27, _ => 14 };
                float r = cargo ? 1.84f : .81f;
                Vector3[] Tube(float x, float radius) =>
                    [.. Enumerable.Range(0,8).Select(i => new Vector3(x*l, Mathf.Cos(i*Mathf.Tau/8)*r*radius,
                         Mathf.Sin(i*Mathf.Tau/8)*r*radius))];
                p.Loft([Tube(-.5f,.59f),Tube(-.29f,1),Tube(.245f,1),Tube(.38f,.65f),Tube(.5f,.055f)],
                    (section,_) => section == 0 ? iron : gray);
                p.Panel(Glass,0,r*1.23f,[new(.07f*l,r*.79f),new(.18f*l,r*1.58f),
                    new(.29f*l,r*1.42f),new(.4f*l,r*.51f)]);
                foreach (int s in Sides)
                {
                    float lead = cargo ? .08f : kind == Kind.Sweep ? -.31f : -.18f;
                    Vector3[] Section(float a, float b, float span) => [new(l*a,-.085f,span*s*w),
                        new(l*b,-.085f,span*s*w),new(l*b,.085f,span*s*w),new(l*a,.085f,span*s*w)];
                    float root = kind == Kind.Delta ? -.4f : cargo ? -.09f : -.22f;
                    p.Loft([Section(root,cargo ? .14f : .25f,0), Section(lead-.08f,lead,.50f)],(_,_) => blue,false);
                    if (kind != Kind.Delta)
                        p.Loft([Section(-.48f,-.24f,0),Section(-.5f,-.43f,.23f)],(_,_) => gray,false);
                    if (cargo) p.Rod(iron,new(.14f*l,-.83f,s*.27f*w),new(-.068f*l,-.83f,s*.27f*w),.69f,8);
                    if (kind != Kind.Twin && s < 0) continue;
                    float z = kind == Kind.Twin ? s*1.02f : 0;
                    p.Panel(stripe,z,.164f,[new(-l*.47f,0),new(-l*.45f,.179f*l),
                        new(-l*.39f,.18f*l),new(-l*.25f,0)]);
                }
            }
        }
        else if (kind is Kind.Sub or Kind.Boat) return DistantHull(kind == Kind.Sub ? "underwater" : "surface",stripe);
        else
        {
            bool cargo = kind == Kind.Support;
            float l = cargo ? 34 : 28, w = cargo ? 8 : 6.5f;
            Vector3[] Hull(float x, float width) =>
                [new(x*l,-.8f,width*w*.3f),new(x*l,2.1f,width*w*.5f),
                 new(x*l,2.1f,-width*w*.5f),new(x*l,-.8f,-width*w*.3f)];
            p.Loft([Hull(-.5f,.88f),Hull(-.29f,1),Hull(.29f,1),Hull(.5f,.04f)],(_,i)=>i == 1 ? iron : blue,false);
            float center = cargo ? -9 : 1;
            p.Box(gray,new(center,3.41f,0),new(10,2.7f,w*.74f));
            p.Box(Glass,new(center,5.14f,0),new(5,1.14f,w*.73f));
            p.Box(stripe,new(center,5.84f,0),new(5.2f,.46f,w*.77f));
            p.Rod(iron,new(center-1,5,0),new(center-1,10.62f,0),.28f,7);
            p.Box(iron,new(center-1,9,0),new(.67f,.61f,4.32f));
            if (cargo)
                for (int j = 0; j < 4; j++)
                    p.Box(j%2 == 0 ? moss : canvas,new(4.05f*j-1.2f,3.35f,0),new(3.68f,2.54f,6.54f));
            else p.Box(iron,new(-3.46f,5.41f,0),new(1.93f,2.78f,2.02f));
        }
        return p.Mesh();
    }
}
