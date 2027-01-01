using System.Diagnostics;
using System.Numerics;
using PhysicsHost.Physics;
using static PhysicsHost.Tests.PhysicsTests;

namespace PhysicsHost.Tests;

internal static class Stage2Tests
{
    static readonly ChassisSpec Chassis = new("base", new(.37f,.31f,.12f), 8, default, null,
        new(0,0,.096f), Quaternion.Identity, default, default);

    static readonly WheelSpec[] Wheels = (from x in new[]{1,-1} from y in new[]{1,-1}
        select new WheelSpec($"{x}/{y}", new(x*.12f,y*.18f,-.048f), .048f,x*y>0 ? .03720537f : .03719741f,.207f,.000238464f,
            new(.70682f,.707394f*x*y,0),.85f,.035f,.012f,0,1)).ToArray();

    public static void Run()
    {
        using var w = new RigidWorld();
        var spec = Chassis with { Center = new(.02f,0,.015f), Inertia = new(.08f,.1f,.15f) };
        w.Add(spec.Body());
        Check(Vector3.Distance(w.Read("base").Center,spec.Position+spec.Center)<1e-6f,"COM offset");
        w.ApplyAngularImpulse("base",new(0,0,.15f));
        w.Step();
        Check(w.Read("base").LinearVelocity.Z<0 && Math.Abs(w.Read("base").AngularVelocity.Z-1)<.001f,"Chassis dynamics");
        Console.WriteLine("PASS D dynamic chassis, gravity, COM and inertia");
        using var rig = new RigidWorld();
        rig.Install(new(1,Chassis,Wheels));
        for (int k=0;k<2;k++)
        {
            rig.ShaftTorque(Wheels[0].Id,.1f);
            rig.Step();
            Check(rig.Read(Wheels[0].Id).AngularVelocity.Y > 1 && Math.Abs(rig.Read(Wheels[1].Id).AngularVelocity.Y)<1,
                "Independent axles");
            for (int i=0;i<600;i++) rig.Step();
            var b=rig.Read("base");
            foreach (var wheel in Wheels)
            {
                var p=rig.Read(wheel.Id).Position;
                Check(Vector3.Distance(p,b.Position+Vector3.Transform(wheel.Offset,b.Rotation))<.001f,"Detached wheel");
                Check(Math.Abs(p.Z-.048f)<.001 && rig.ContactsNow.Any(c=>c.A==wheel.Id && c.B=="floor"),"Wheel support "+p);
            }
            rig.Reset();
        }
        Console.WriteLine("PASS E four hinges, independent spin, ground manifolds and reset");
        Contact();
        Stability();
        Landing();
        ParameterSensitivity();
    }

    static void Contact()
    {
        foreach (var wheel in Wheels.Take(2))
        {
            using var w = new RigidWorld();
            var test = wheel with { Offset=default, Spin=10 };
            w.Install(new(1,Chassis with { Position=new(0,0,.048f) },[test]));
            w.Step();
            var t=w.Tires.Single();
            var velocity=w.Read(wheel.Id).LinearVelocity;
            Console.WriteLine($"Single {wheel.Id} N={t.Load:F5}, slip={t.Slip:F4}, J={t.Impulse}, v={velocity}");
            Check(t.Load>0 && Math.Abs(Vector3.Dot(t.GripAxis,t.FreeAxis))<1e-5f &&
                Math.Abs(Vector3.Dot(t.Impulse,t.GripAxis))>5*Math.Abs(Vector3.Dot(t.Impulse,t.FreeAxis)) &&
                velocity.Y*wheel.TopAxis.Y<0 && velocity.X>0,"Directional response");
            w.SetLinearVelocity(wheel.Id,Vector3.UnitZ);
            for (int k=0;k<10;k++) w.Step();
            Check(w.Tires.Single().Load==0 && w.Tires.Single().Impulse==default,"Airborne grip");
        }
        using var rig = new RigidWorld();
        rig.Install(new(1,Chassis,Wheels.Select(x=>x with { Spin=12 }).ToArray()));
        for (int i=0;i<20;i++) rig.Step();
        var b=rig.Read("base");
        Check(b.LinearVelocity.X>.01f && Math.Abs(b.LinearVelocity.Y)<.005,"No chassis reaction");
        Console.WriteLine($"PASS F mirror, orthogonality, airborne, reaction v={b.LinearVelocity}");
    }

    static void ParameterSensitivity()
    {
        (float X, float Y, float Load) Response(WheelSpec spec)
        {
            using var w=new RigidWorld();
            w.Install(new(1, Chassis with { Position=new(0,0,.048f) }, [spec]));
            w.Step();
            var v=w.Read(spec.Id).LinearVelocity;
            return (v.X,v.Y,w.Tires.Single().Load);
        }
        var wheel=Wheels[0] with { Offset=default, Spin=10 };
        var normal=Response(wheel);
        var weak=Response(wheel with { Grip=.12f });
        var neutral=Response(wheel with { Grip=0, Free=0 });
        var reversed=Response(wheel with { Direction=-1 });
        Check(weak.X>0 && weak.X<normal.X/2 && neutral.X==0 && neutral.Y==0 &&
            // Bepu's first normal impulse differs slightly for opposite initial spin.
            // Saturated tangential impulse per unit load must still be antisymmetric.
            reversed.X<0 && Math.Abs(reversed.X/reversed.Load+normal.X/normal.Load)<1e-6f,$"Grip sensitivity {normal} {weak} {neutral} {reversed}");
        Console.WriteLine($"PASS friction sweep vx={normal.X:F6}/{weak.X:F6}/{neutral.X:F6}, reverse={reversed.X:F6}");
    }

    static void Landing()
    {
        using var w = new RigidWorld();
        w.Install(new(1,Chassis with { Position = Chassis.Position + Vector3.UnitZ*.06f, Center = new(.015f,0,0) },
            Wheels.Select(x=>x with { Spin=12 }).ToArray()));
        float minZ=1, worst=0;
        for (int i=0;i<1000;i++)
        {
            w.Step();
            if (i<15) Check(w.Tires.All(t=>t.Impulse==default && t.Load==0),"Grip in free fall");
            var b=w.Read("base");
            foreach (var wheel in Wheels)
            {
                var p=w.Read(wheel.Id).Position;
                minZ=Math.Min(minZ,p.Z);
                worst=Math.Max(worst,Vector3.Distance(p,b.Position+Vector3.Transform(wheel.Offset,b.Rotation)));
            }
        }
        float front=w.Tires.Take(2).Sum(t=>t.Load), rear=w.Tires.Skip(2).Sum(t=>t.Load);
        Console.WriteLine($"60mm drop, 12 rad/s: minimum z={1000*minZ:F3} mm, peak hinge error={1000*worst:F3} mm, +15mm COM front/rear N={front:F2}/{rear:F2}");
        Check(front>rear && rear>0 && minZ>.04 && worst<.01 && Math.Abs(w.Read("base").LinearVelocity.Z)<.001,"Landing stability");
    }

    // Compare geometry costs alone with four equally loaded, upright wheels. No tire adapter,
    // motors or hinges here. The compound is a lower bound on the cost of independent rollers.
    public static void Compare(string directory)
    {
        ColliderSpec Hulls(string code)
        {
            var data=File.ReadAllText(Path.Combine(directory,code+"-hulls.json"));
            var rollers=System.Text.Json.JsonSerializer.Deserialize<float[][][]>(data)!;
            return new() { Kind=Geometry.Compound, Children=rollers.Select(r=>new ColliderSpec {
                Kind=Geometry.ConvexHull, Points=r.Select(v=>new Vector3(v[0],v[1],v[2])).ToArray()
            }).ToArray() };
        }
        var left=Hulls("0000");
        var right=Hulls("0100");
        foreach (bool compound in new[]{false,true})
        {
            using var w=new RigidWorld();
            w.Add(new("floor") { Type=Motion.Static, Position=new(0,0,-.05f), Collider=new() { Size=new(32,32,.1f) } });
            foreach (var wheel in Wheels)
                w.Add(new(wheel.Id) {
                    Position=Chassis.Position+wheel.Offset, Mass=wheel.Mass, Friction=0,
                    Inertia=new(.0001431f,wheel.Inertia,.0001431f),
                    Collider=compound ? (wheel.TopAxis.Y>0 ? left : right) :
                        new() { Kind=Geometry.Wheel, Size=new(.096f,wheel.Width,.096f) }
                });
            double[] times=new double[3000];
            int points=0;
            float min=1,max=0;
            for (int i=-600;i<times.Length;i++)
            {
                long start=Stopwatch.GetTimestamp();
                w.Step();
                if (i<0) continue;
                times[i]=Stopwatch.GetElapsedTime(start).TotalMicroseconds;
                points+=w.ContactsNow.Count;
                foreach (var wheel in Wheels)
                {
                    var z=w.Read(wheel.Id).Position.Z;
                    min=Math.Min(min,z); max=Math.Max(max,z);
                }
            }
            Array.Sort(times);
            Console.WriteLine($"Compound={compound} mean/P95/P99 us={times.Average():F2}/{times[2849]:F2}/{times[2969]:F2} points={points/(double)times.Length:F2} z mm={min*1000:F3}..{max*1000:F3}");
        }
    }

    static void Stability()
    {
        using var w = new RigidWorld();
        w.Install(new(1,Chassis,Wheels));
        for (int i=0;i<600;i++) w.Step();
        double[] times=new double[5000];
        float minZ=1,maxZ=0,error=0,normal=0;
        int points=0;
        for (int i=0;i<times.Length;i++)
        {
            long start=Stopwatch.GetTimestamp();
            w.Step();
            times[i]=Stopwatch.GetElapsedTime(start).TotalMicroseconds;
            var b=w.Read("base");
            points+=w.ContactsNow.Count;
            Check(w.Tires.Count(t=>t.Load>0)==4,"Missing wheel load");
            normal+=w.Tires.Sum(t=>t.Load);
            foreach (var wheel in Wheels)
            {
                var p=w.Read(wheel.Id).Position;
                minZ=Math.Min(minZ,p.Z); maxZ=Math.Max(maxZ,p.Z);
                error=Math.Max(error,Vector3.Distance(p,b.Position+Vector3.Transform(wheel.Offset,b.Rotation)));
            }
        }
        Array.Sort(times);
        normal/=times.Length;
        Console.WriteLine($"n={times.Length} mean/P95/P99/max us {times.Average():F2}/{times[4749]:F2}/{times[4949]:F2}/{times.Last():F2}, points={points/(float)times.Length}, N={normal:F4}, z mm={minZ*1000:F5}..{maxZ*1000:F5}, hinge mm={error*1000:F5}");
        Check(minZ>.047 && maxZ<.049 && maxZ-minZ<.0005 && error<.001 && Math.Abs(normal-(Chassis.Mass+Wheels.Sum(t=>t.Mass))*9.81)<.5,"Static support");
        Console.WriteLine("PASS G loaded stability and performance");
    }
}
