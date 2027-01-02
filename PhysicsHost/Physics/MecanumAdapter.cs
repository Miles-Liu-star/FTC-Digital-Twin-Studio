using System.Numerics;
using static System.Numerics.Vector3;

namespace PhysicsHost.Physics;

internal readonly record struct TireState(string Id, float Spin, float Load, Vector3 Point, Vector3 Normal,
    Vector3 Forward, Vector3 GripAxis, Vector3 FreeAxis, Vector3 Impulse, float Slip);

internal sealed partial class RigidWorld
{
    private readonly List<TireState> tires = new();
    public IReadOnlyList<TireState> Tires => tires;

    // Prototype: split tangential solve after the normal/hinge solve. Only upward support
    // constraints contribute to grip. Side impacts cannot inflate the wheel load.
    private void SolveTires()
    {
        if (rig == null) return;
        tires.Clear();
        var chassisRate = rig.Wheels.Length==4 ? Read(rig.Chassis.Id).AngularVelocity : Zero;
        foreach (var wheel in rig.Wheels)
        {
            var body = simulation.Bodies[objects[wheel.Id].Body];
            var axle = Transform(UnitY,body.Pose.Orientation);
            var normal = Zero;
            var point = Zero;
            int count = 0;
            foreach (var c in points)
            {
                if (c.A != wheel.Id || c.Normal.Z < .99f || c.Depth < -1e-7f) continue;
                normal += c.Normal;
                point += c.Point;
                count++;
            }
            ContactImpulses load = new() { GroundOnly = field };
            if (count != 0)
            {
                ref var connections = ref body.Constraints;
                for (int j=0;j<connections.Count;j++)
                    simulation.NarrowPhase.TryExtractSolverContactData(connections[j].ConnectingConstraintHandle,ref load);
                point /= count;
                normal = Normalize(normal);
            }
            var forward = Cross(axle,normal);
            var high = Zero;
            var low = Zero;
            var net = Zero;
            float slip = 0;
            if (load.NormalSum > 0 && forward.LengthSquared() > .1f)
            {
                forward = Normalize(forward);
                var lateral = Cross(normal,forward);
                // Bottom roller is the measured top roller rotated half a revolution
                // about the axle. Its *axis* resists slip. It rolls across that axis.
                high = Normalize(forward*wheel.TopAxis.X-lateral*wheel.TopAxis.Y);
                low = Cross(normal,high);
                // Manifold coordinates were captured before pose integration. Use the same
                // pre-integration center to avoid an artificial lever arm when translating.
                var arm = point-(body.Pose.Position-body.Velocity.Linear*Dt);
                var principal = objects[wheel.Id].Spec.Inertia!.Value;
                float Resolve(Vector3 tangent, float mu)
                {
                    var angular = Transform(Cross(arm,tangent),Quaternion.Conjugate(body.Pose.Orientation));
                    float inverseMass = 1/wheel.Mass + Dot(angular,angular/principal);
                    float speed = Dot(body.Velocity.Linear+Cross(body.Velocity.Angular,arm),tangent);
                    float limit = mu*load.NormalSum;
                    var impulse = tangent*Math.Clamp(-speed/inverseMass,-limit,limit);
                    body.ApplyImpulse(impulse,arm);
                    net += impulse;
                    return speed;
                }
                slip = Resolve(high,wheel.Grip);
                Resolve(low,wheel.Free);
                float cap = wheel.Resistance*wheel.Radius*load.NormalSum;
                float rate = Dot(body.Velocity.Angular,axle);
                body.ApplyAngularImpulse(axle*Math.Clamp(-rate*wheel.Inertia,-cap,cap));
            }
            tires.Add(new(wheel.Id,Dot(body.Velocity.Angular-chassisRate,axle),load.NormalSum/Dt,
                point,normal,forward,high,low,net,slip));
        }
    }
}
