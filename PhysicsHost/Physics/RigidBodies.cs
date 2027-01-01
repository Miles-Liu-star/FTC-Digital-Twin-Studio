using System.Numerics;
using BepuPhysics;

namespace PhysicsHost.Physics;

internal readonly record struct BodyState(string Id, Vector3 Position, Quaternion Rotation, Vector3 Center,
    Vector3 LinearVelocity, Vector3 AngularVelocity);

internal sealed partial class RigidWorld
{
    public BodyState[] States() => objects.Keys.Select(Read).ToArray();
    public IEnumerable<object> Bounds()
    {
        foreach (var e in objects.Values)
        {
            var pose = e.Spec.Type == Motion.Static ? simulation.Statics[e.Fixed].Pose : simulation.Bodies[e.Body].Pose;
            var shape = e.Shape;
            simulation.Shapes.UpdateBounds(pose, ref shape, out var box);
            yield return new { e.Spec.Id, box.Min, box.Max };
        }
    }

    public object Describe() => objects.Values.Select(e => new { e.Spec.Id,
        Kind = e.Spec.Collider.Kind.ToString(), e.Spec.Collider.Size });

    public BodyState Read(string id)
    {
        Ready();
        var e = objects[id];
        bool fixedBody = e.Spec.Type == Motion.Static;
        var pose = fixedBody ? simulation.Statics[e.Fixed].Pose : simulation.Bodies[e.Body].Pose;
        BodyVelocity v = fixedBody ? default : simulation.Bodies[e.Body].Velocity;
        return new(id, pose.Position - Vector3.Transform(e.Spec.CenterOfMass, pose.Orientation),
            pose.Orientation, pose.Position, v.Linear, v.Angular);
    }

    private BodyReference Target(string id, Vector3 vector, bool allowKinematic = false)
    {
        Ready();
        var e = objects[id];
        if (!Finite(vector) || e.Spec.Type == Motion.Static || (!allowKinematic && e.Spec.Type != Motion.Dynamic))
            throw new ArgumentException($"Invalid operation on {id} ({e.Spec.Type})");
        return simulation.Bodies[e.Body];
    }

    // World axes. Offset is a world-space lever arm from the center of mass.
    // A force call supplies exactly one fixed step of impulse.
    public void ApplyForce(string id, Vector3 force, Vector3 offset = default) => ApplyImpulse(id, force * Dt, offset);
    public void ApplyTorque(string id, Vector3 torque) => ApplyAngularImpulse(id, torque * Dt);
    public void ApplyImpulse(string id, Vector3 impulse, Vector3 offset = default)
    {
        if (!Finite(offset)) throw new ArgumentException("Invalid lever arm.");
        Target(id, impulse).ApplyImpulse(impulse, offset);
    }
    public void ApplyAngularImpulse(string id, Vector3 impulse) => Target(id, impulse).ApplyAngularImpulse(impulse);
    public void SetLinearVelocity(string id, Vector3 velocity) => Target(id, velocity, true).Velocity.Linear = velocity;
    public void SetAngularVelocity(string id, Vector3 velocity) => Target(id, velocity, true).Velocity.Angular = velocity;
}
