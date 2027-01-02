using System.Numerics;
using BepuPhysics.Constraints;

namespace PhysicsHost.Physics;

// SI. Wheel positions are relative to the chassis model origin, never its center of mass.
internal sealed record ChassisSpec(string Id, Vector3 Size, float Mass, Vector3 Center, Vector3? Inertia,
    Vector3 Position, Quaternion Rotation, Vector3 Velocity, Vector3 AngularVelocity)
{
    internal BodySpec Body() => new(Id) {
        Position = Position, Rotation = Rotation, LinearVelocity = Velocity, AngularVelocity = AngularVelocity,
        Mass = Mass, CenterOfMass = Center, Inertia = Inertia, Collider = new() { Size = Size },
        Group = 2, Mask = 1
    };
}

internal sealed record WheelSpec(string Id, Vector3 Offset, float Radius, float Width, float Mass, float Inertia,
    Vector3 TopAxis, float Grip, float Free, float Resistance, float Spin, int Direction);

internal sealed record MecanumRig(int Version, ChassisSpec Chassis, WheelSpec[] Wheels, MechanismSpec? Mechanism=null);

internal sealed partial class RigidWorld
{
    private MecanumRig? rig;

    public void Install(MecanumRig config, bool official = false)
    {
        if (objects.Count != 0 || config.Version != 1 || config.Wheels.Length is not (1 or 4))
            throw new ArgumentException("Expected one wheel or the four default mounts in an empty world.");
        rig = config;
        simulation.Solver.VelocityIterationCount = 24;
        var chassis = config.Chassis;
        var q = chassis.Rotation;
        if (official) InstallField();
        else Add(new("floor") { Type = Motion.Static, Position = new(0,0,-.05f),
            Collider = new() { Size = new(32,32,.1f) } });
        if (config.Wheels.Length == 4) Add(ChassisBody(chassis));
        foreach (var wheel in config.Wheels)
        {
            if (!(wheel.Width > 0 && wheel.Radius > 0 && wheel.Inertia > 0 && wheel.Direction is 1 or -1 &&
                wheel.Grip >= wheel.Free && wheel.Free >= 0 && wheel.Grip <= 5 && wheel.Resistance is >= 0 and <= 1 &&
                Finite(wheel.TopAxis) && Math.Abs(wheel.TopAxis.X) > .1f && Math.Abs(wheel.TopAxis.Y) > .1f))
                throw new ArgumentException("Invalid wheel " + wheel.Id);
            float diameter = wheel.Radius * 2;
            float transverse = wheel.Inertia/2 + wheel.Mass*wheel.Width*wheel.Width/12;
            var speed = chassis.Velocity + Vector3.Cross(chassis.AngularVelocity,
                Vector3.Transform(wheel.Offset-chassis.Center,q));
            Add(new(wheel.Id) {
                Position = chassis.Position + Vector3.Transform(wheel.Offset,q), Rotation = q,
                Mass = wheel.Mass, Inertia = new(transverse,wheel.Inertia,transverse),
                LinearVelocity = speed, AngularVelocity = chassis.AngularVelocity +
                    Vector3.Transform(Vector3.UnitY,q)*(wheel.Spin*wheel.Direction),
                Group = 2, Mask = config.Mechanism==null ? 1u : 5u, Friction = 0,
                Collider = new() { Kind = Geometry.Wheel, Size = new(diameter,wheel.Width,diameter) }
            });
        }
        AttachWheels();
        InstallMechanisms();
    }

    private void AttachWheels()
    {
        if (rig?.Wheels.Length != 4) return;
        foreach (var wheel in rig.Wheels)
            simulation.Solver.Add(objects[rig.Chassis.Id].Body, objects[wheel.Id].Body, new Hinge {
                LocalOffsetA = wheel.Offset-rig.Chassis.Center, LocalOffsetB = default,
                LocalHingeAxisA = Vector3.UnitY, LocalHingeAxisB = Vector3.UnitY,
                SpringSettings = new SpringSettings(120,1)
            });
    }

    // One physics tick. Motor commands apply equal and opposite shaft torques.
    public void ShaftTorque(string id,float torque)
    {
        var wheel = rig?.Wheels.Single(w=>w.Id==id) ?? throw new InvalidOperationException("No axle");
        var moment = Vector3.Transform(Vector3.UnitY,Read(id).Rotation)*(wheel.Direction*torque);
        ApplyTorque(id,moment);
        if (rig.Wheels.Length == 4) ApplyTorque(rig.Chassis.Id,-moment);
    }
}
