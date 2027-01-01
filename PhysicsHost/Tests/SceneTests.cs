using System.Numerics;
using System.Text;
using PhysicsHost.Physics;
using static PhysicsHost.Tests.PhysicsTests;

namespace PhysicsHost.Tests;

internal static partial class Stage1Tests
{
    private static void Scenes()
    {
        using var w = new RigidWorld(new(0,0,-4),.01f);
        w.Add(Ground);
        w.Add(new("件-1") { Mass = 3, Friction = .28f, Restitution = .2f, Inertia = new(2,3,4),
            Position = new(0,0,3), CenterOfMass = new(.1f,0,0), Group = 4, Mask = 5,
            Collider = new() { Kind = Geometry.Compound, Children = [
                new() { Size = new(.8f), Offset = new(.2f,0,0), Rotation = new(0,0,1,0) },
                new() { Kind = Geometry.Cylinder, Enabled = false } ] } });
        w.ApplyImpulse("件-1",new(3,0,0));
        w.Step();
        using var file = new MemoryStream();
        w.Save(file,true);
        file.Position = 0;
        using var restored = SceneFile.Load(file);
        using var copy = new MemoryStream();
        restored.Save(copy);
        Check(copy.ToArray().SequenceEqual(file.ToArray()),"Scene property mismatch");
        for (int j=0; j<150; j++) { restored.Step(); w.Step(); }
        Check(Vector3.Distance(restored.Read("件-1").Position,w.Read("件-1").Position) < .001f &&
            restored.ContactsNow.Count > 0, "Restored dynamics");
        static RigidWorld Parse(string text) => SceneFile.Load(new MemoryStream(Encoding.UTF8.GetBytes(text)));
        using var defaults = Parse("""{"Objects":[{"Id":"a"}]}""");
        defaults.Step();
        Check(defaults.Dt == .005f && defaults.Read("a").LinearVelocity.Z < 0, "Missing defaults");
        foreach (var invalid in new[] { """{"Version":2}""", """{"Version":1,"Version":2}""",
            """{"Objects":[{"Id":"a","Type":"unknown"}]}""", """{"RobotProfile":{}}""" })
        {
            try { using var bad = Parse(invalid); throw new Exception("Invalid scene accepted"); }
            catch (InvalidDataException) { }
        }
        Console.WriteLine("PASS H versioned JSON, live save, compound properties, trajectory, defaults, incompatible files");
    }
}
