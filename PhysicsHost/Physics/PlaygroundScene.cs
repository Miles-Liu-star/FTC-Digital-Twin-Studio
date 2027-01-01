using System.Numerics;

namespace PhysicsHost.Physics;

internal static class PlaygroundScene
{
    public static void Install(RigidWorld world)
    {
        void Fixed(string id, Vector3 pos, Vector3 size, float pitch = 0) =>
            world.Add(new(id) { Type = Motion.Static, Position = pos,
                Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY,pitch), Collider = new() { Size = size } });
        Fixed("floor", new(0,0,-.14f), new(10,6,.28f));
        Fixed("ramp", new(-2.55f,.85f,.685f), new(3.8f,1.9f,.22f), .42f);
        Fixed("rail", new(4.93f,0,.22f), new(.14f,6,.44f));
        world.Add(new("ball") { Position = new(-3.8f,.85f,2.35f), Mass = 2,
            Collider = new() { Kind = Geometry.Sphere, Size = new(.84f) } });
        world.Add(new("drop") { Position = new(-2.1f,-1.45f,2.65f),
            Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ,.24f),
            Collider = new() { Size = new(.86f) } });
        for (int i = 0; i < 3; i++)
            world.Add(new("tower" + i) { Position = new(1.3f,.85f,.36f + .72f*i), Mass = .55f,
                Collider = new() { Size = new(.72f) } });
        world.Add(new("red") { Position = new(.2f,-1.45f,.4f), LinearVelocity = new(3.2f,0,0),
            Friction = .035f, Restitution = .6f, Collider = new() { Size = new(.8f) } });
        world.Add(new("blue") { Position = new(3.45f,-1.45f,.4f), LinearVelocity = new(-1.2f,0,0),
            Friction = .035f, Collider = new() { Size = new(.8f) } });
    }
}
