using System.Numerics;
using PhysicsHost.Physics;
using static PhysicsHost.Tests.PhysicsTests;

namespace PhysicsHost.Tests;

internal static partial class Stage1Tests
{
    private static void Reject(Action action)
    {
        try { action(); }
        catch (ArgumentException) { return; }
        throw new InvalidOperationException("Expected rejection.");
    }

    public static void Run()
    {
        using var w = new RigidWorld(dt: .01f);
        w.Add(new("floor") { Type = Motion.Static });
        w.Add(new("box") { Position = Vector3.UnitZ });
        Reject(() => w.Add(new("box")));
        for (int i = 0; i < 50; i++)
        {
            w.Step();
            w.Reset();
            Check(w.Steps == 0 && w.BodyCount == 1 && w.StaticCount == 1 && w.ColliderCount == 2, "Reset");
            Check(w.Remove("box") && !w.Remove("box"), "Remove");
            w.Add(new("box") { Position = Vector3.UnitZ });
        }
        w.Paused = true;
        w.Step();
        Check(w.Steps == 0 && w.Epoch == 50 && w.Remove("floor"), "Pause or static removal");
        w.Paused = false;
        w.Add(new("light") { Mass = .00001f, Position = new(5,0,0) });
        w.ApplyImpulse("light",new(1e18f,0,0));
        try { w.Step(); throw new Exception("Overflow not detected."); }
        catch (ArithmeticException) { Check(w.Faulted, "Fault state"); }
        w.Reset();
        w.Step();
        Check(!w.Faulted && w.Steps == 1 && w.Read("light").LinearVelocity.X == 0, "Fault recovery");
        Console.WriteLine("PASS A world: reset x50, duplicate, remove/re-add, pause, overflow recovery");
        Bodies();
        Shapes();
        Response();
        using var demo = new RigidWorld();
        PlaygroundScene.Install(demo);
        bool hit = false, rolling = false, pair = false;
        for (int i = 0; i < 600; i++)
        {
            demo.Step();
            rolling |= demo.Read("ball").AngularVelocity.Y > 2 && demo.Read("ball").Position.X < -1;
            foreach (var e in demo.Events)
            {
                var c = e.Contact;
                hit |= c.A == "ball" && c.B.StartsWith("tower") || c.B == "ball" && c.A.StartsWith("tower");
                pair |= c.A == "red" && c.B == "blue" || c.B == "red" && c.A == "blue";
            }
        }
        Check(rolling && hit && pair && Math.Abs(demo.Read("drop").Position.Z - .43f) < .002,
            $"Playground rolling={rolling} hit={hit} pair={pair}");
        Console.WriteLine("PASS F playground: ramp roll, tower impact, opposing boxes, dropped cube settled");
        Scenes();
    }

    private static void Bodies()
    {
        using var w = new RigidWorld();
        w.Add(new("free") { Position = new(0,0,2) });
        w.Add(new("fixed") { Type = Motion.Static, Position = new(-5,0,0) });
        w.Add(new("driver") { Type = Motion.Kinematic, Position = new(8,0,0) });
        w.Add(new("test") { Mass = 2, Inertia = new(1,1,1), GravityEnabled = false,
            Position = new(4,0,0), CenterOfMass = new(.2f,0,0) });
        Reject(() => w.ApplyForce("driver", Vector3.One));
        Reject(() => w.SetLinearVelocity("fixed", Vector3.One));
        Reject(() => w.Add(new("bad") { Inertia = new(1,-1,1) }));
        w.SetLinearVelocity("driver", Vector3.UnitY);
        w.ApplyForce("test", new(400,0,0));
        w.ApplyTorque("test", new(0,0,200));
        w.ApplyImpulse("test", Vector3.UnitY, Vector3.UnitX);
        w.ApplyAngularImpulse("test", Vector3.UnitZ);
        for (int j = 0; j < 100; j++) w.Step();
        var s = w.Read("test");
        var f = w.Read("free");
        Check(Math.Abs(f.Position.Z - .77375f) < .0124f && Math.Abs(f.LinearVelocity.Z + 4.905f) < .0001f, "Gravity");
        Check(Vector3.Distance(s.LinearVelocity, new(1,.5f,0)) < 1e-5 && Math.Abs(s.AngularVelocity.Z - 3) < .001 &&
            Math.Abs(s.Center.X - 4.7f) < .001 && Math.Abs(s.Position.Y - .0505f) < .001 &&
            Math.Abs(w.Read("driver").Position.Y - .5f) < .001, "Dynamics");
        w.SetAngularVelocity("test", Vector3.Zero);
        Check(w.Read("test").AngularVelocity == default, "Set angular velocity");
        w.Reset();
        Check(Vector3.Distance(w.Read("test").Position, new(4,0,0)) < 1e-6f && w.Read("test").LinearVelocity == default, "Restore pose");
        Console.WriteLine($"PASS B gravity z={f.Position.Z:F6} vz={f.LinearVelocity.Z:F6}, mass, inertia, COM, impulses, velocities, kinematic");
    }
}
