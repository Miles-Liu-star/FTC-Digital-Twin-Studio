using System.Numerics;
using PhysicsHost.Physics;
using static PhysicsHost.Tests.PhysicsTests;

namespace PhysicsHost.Tests;

internal static partial class Stage1Tests
{
    private static BodySpec Ground => new("ground") { Type = Motion.Static, Position = new(0,0,-.5f),
        Collider = new() { Size = new(30,30,1) } };

    private static void Shapes()
    {
        using var w = new RigidWorld();
        var mesh = new ColliderSpec { Kind = Geometry.StaticMesh, Points =
            [new(-12,-12,0),new(-12,12,0),new(12,12,0), new(-12,-12,0),new(12,12,0),new(12,-12,0)] };
        Reject(() => w.Add(new("mesh") { Collider = mesh }));
        w.Add(new("mesh") { Type = Motion.Static, Collider = mesh });
        var cube = Enumerable.Range(0,8).Select(i => new Vector3(i%2-.5f,i/2%2-.5f,i/4-.5f)).ToArray();
        ColliderSpec[] shapes = [
            new() { Offset = new(0,0,.2f), Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY,MathF.PI/2), Size = new(.6f,1,1) },
            new() { Kind = Geometry.Sphere },
            new() { Kind = Geometry.Capsule, Size = new(.5f,.5f,1) },
            new() { Kind = Geometry.Cylinder, Size = new(.8f,.8f,1) },
            new() { Kind = Geometry.ConvexHull, Points = cube },
            new() { Kind = Geometry.Compound, Children = [new() { Offset = new(-.5f,0,0) },new() { Offset = new(.5f,0,0) }] }
        ];
        for (int round = 0; round < 2; round++)
        {
            for (int j = 0; j < shapes.Length; j++)
                w.Add(new(j.ToString()) { Position = new(j*3-8,1,2), Collider = shapes[j] });
            for (int i = 0; i < 450; i++) w.Step();
            for (int j = 0; j < shapes.Length; j++)
            {
                var z = w.Read(j.ToString()).Position.Z;
                Check(Math.Abs(z - (j == 0 ? .1f : .5f)) < .005f, $"{shapes[j].Kind} mesh contact z={z}");
                w.Remove(j.ToString());
            }
        }
        Check(w.Remove("mesh") && w.ColliderCount == 0, "Mesh release");
        w.Add(new("axle") { Mass = 2, Collider = new() { Kind = Geometry.Cylinder, Size = new(1,1,2) } });
        w.ApplyAngularImpulse("axle", Vector3.UnitZ);
        var spin = w.Read("axle").AngularVelocity;
        Check(Vector3.Distance(spin,new(0,0,4)) < .001f, $"Rotated cylinder inertia {spin}");
        Console.WriteLine("PASS C six types on static triangle mesh x2, Z axes, translation, rotation and removal");
    }
}
