using System.Numerics;
using PhysicsHost.Physics;
using static PhysicsHost.Tests.PhysicsTests;

namespace PhysicsHost.Tests;

internal static partial class Stage1Tests
{
    private static void Response()
    {
        using var w = new RigidWorld();
        w.Add(Ground);
        w.Add(new("box") { Position = new(0,0,2) });
        w.Add(new("off") { CollisionEnabled = false, Position = new(2,0,2) });
        w.Add(new("masked") { Mask = 2, Position = new(4,0,2) });
        w.Add(new("part") { Position = new(6,0,2), Collider = new() { Kind = Geometry.Compound,
            Children = [new() { Enabled = false },new() { Group = 2, Mask = 2 }] } });
        bool enter = false, stay = false;
        for (int i = 0; i < 600; i++)
        {
            w.Step();
            foreach (var e in w.Events)
            {
                Check(e.Contact.A == "box" && e.Contact.B == "ground" &&
                    e.Contact.Normal.Z > .99f && Math.Abs(e.Contact.Point.Z) < .02f, "Contact identity or filter");
                enter |= e.Phase == Phase.Enter;
                stay |= e.Phase == Phase.Stay;
            }
            if (i > 300) Check(Math.Abs(w.Read("box").Position.Z - .5f) < .001f, "Sinking");
        }
        Check(enter && stay && w.Read("off").Position.Z < -10 && w.Read("part").Position.Z < -10 &&
            w.Read("masked").Position.Z < -10, "Events or filtering");
        Console.WriteLine($"PASS D static z={w.Read("box").Position.Z:F6}, contacts={w.ContactsNow.Count}, filters, enter/stay");
        w.ApplyImpulse("box", new(0,0,2));
        for (int i = 0; i < 10 && !w.Events.Any(e => e.Phase == Phase.Exit); i++) w.Step();
        Check(w.Events.Any(e => e.Phase == Phase.Exit), "Separation exit");
        for (int i = 0; i < 200; i++) w.Step();
        w.Remove("ground");
        Check(w.Events.Last().Phase == Phase.Exit && w.ContactsNow.Count == 0, "Removal exit");
        w.Add(Ground);
        w.Step();
        Check(w.Events.Single().Phase == Phase.Enter, "Recycled handle");
        w.SetCollision("box",false);
        w.Step();
        Check(w.Events.Single().Phase == Phase.Exit && w.ContactsNow.Count == 0, "Disable collider");
        w.SetCollision("box",true,mask:2);
        w.Step();
        Check(w.ContactsNow.Count == 0, "Change collision mask");
        w.SetCollision("box",true,mask:1);
        w.Step();
        Check(w.Events.Single().Phase == Phase.Enter, "Re-enable collider");
        w.Reset();
        Check(w.Events.Count == 0 && w.ContactsNow.Count == 0, "Reset contact history");

        using var pair = new RigidWorld(Vector3.Zero);
        pair.Add(new("a") { Position = new(-1,0,0), LinearVelocity = new(2,0,0) });
        pair.Add(new("b") { Position = new(1,0,0) });
        for (int i = 0; i < 150; i++) pair.Step();
        var a = pair.Read("a").LinearVelocity.X;
        var b = pair.Read("b").LinearVelocity.X;
        Check(Math.Abs(a+b-2) < .001 && b > .9f && a <= 1.01f, "Dynamic collision");
        Console.WriteLine($"PASS D dynamic vx={a:F5},{b:F5}, separation/removal exit and reuse");

        float Slide(float angle, float friction)
        {
            using var slide = new RigidWorld();
            var q = Quaternion.CreateFromAxisAngle(Vector3.UnitY,angle);
            var n = Vector3.Transform(Vector3.UnitZ,q);
            slide.Add(Ground with { Rotation = q, Position = -.5f*n, Friction = friction });
            slide.Add(new("slider") { Rotation = q, Position = .5f*n, Friction = friction,
                LinearVelocity = angle == 0 ? new(2,0,0) : default });
            for (int i = 0; i < 200; i++) slide.Step();
            var s = slide.Read("slider");
            Check(Math.Abs(Vector3.Dot(s.Position,n)-.5f) < .005, "Slope contact");
            return s.LinearVelocity.X;
        }
        float ice = Slide(0,0), rough = Slide(0,.6f), glide = Slide(.3f,0), slope = Slide(.3f,.12f);
        double expected = 9.81*(Math.Sin(.3)-.12*Math.Cos(.3))*Math.Cos(.3);
        Check(ice > 1.99 && Math.Abs(rough) < .01 && glide > slope + .3 && Math.Abs(slope-expected) < .005,
            $"Friction or slope {ice} {rough} {glide} {slope}");
        Console.WriteLine($"PASS D horizontal vx={ice:F4}/{rough:F4}, slope vx={glide:F4}/{slope:F4}");

        float Bounce(float restitution)
        {
            using var drop = new RigidWorld();
            drop.Add(Ground);
            drop.Add(new("ball") { Position = new(0,0,1.5f), Restitution = restitution,
                Collider = new() { Kind = Geometry.Sphere } });
            float peak = 0;
            for (int i = 0; i < 180; i++) { drop.Step(); peak = Math.Max(peak,drop.Read("ball").LinearVelocity.Z); }
            return peak;
        }
        float low = Bounce(0), high = Bounce(.95f);
        Check(high > low + .5 && high < 4.5, $"Restitution {low}/{high}");
        Console.WriteLine($"PASS D rebound peak vz={low:F4}/{high:F4}");
    }
}
