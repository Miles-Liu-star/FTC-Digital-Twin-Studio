using System.Numerics;
using BepuPhysics;
using BepuPhysics.Collidables;
using BepuPhysics.CollisionDetection;
using BepuPhysics.Constraints.Contact;

namespace PhysicsHost.Physics;

// Only attached to the one-box, one-floor test. The static handle is absent from a one-body solver constraint.
internal sealed class ContactProbe
{
    public int Count { get; private set; }
    public BodyHandle Body { get; private set; }
    public StaticHandle Floor { get; private set; }
    public Vector3 Point { get; private set; }
    public Vector3 Normal { get; private set; }
    public float Depth { get; private set; }

    public void BeginStep() => Count = 0;

    public void Capture<T>(Simulation simulation, CollidablePair pair, ref T manifold)
        where T : unmanaged, IContactManifold<T>
    {
        if (Count != 0 || !manifold.Convex || pair.A.Mobility != CollidableMobility.Dynamic ||
            pair.B.Mobility != CollidableMobility.Static)
            throw new InvalidOperationException("Probe requires one dynamic/static convex pair.");

        Count = manifold.Count;
        Body = pair.A.BodyHandle;
        Floor = pair.B.StaticHandle;
        manifold.GetContact(0, out var offset, out var normal, out var depth, out _);
        Point = simulation.Bodies[Body].Pose.Position + offset;
        Normal = normal;
        Depth = depth;
    }
}

internal struct ContactImpulses : ISolverContactDataExtractor
{
    public BodyHandle Body;
    public int Count;
    public bool GroundOnly;
    public float NormalSum;
    public float TangentMagnitude;

    public void ConvexOneBody<T, U>(BodyHandle body, ref T prestep, ref U impulses)
        where T : struct, IConvexContactPrestep<T>
        where U : struct, IConvexContactAccumulatedImpulses<U>
    {
        if (GroundOnly && prestep.GetNormal(ref prestep).Z[0] < .99f) return;
        Body = body;
        Count = prestep.ContactCount;
        // The accessor offsets the SIMD bundle to this constraint. Only lane zero belongs to it.
        for (int i = 0; i < Count; i++)
            NormalSum += impulses.GetPenetrationImpulseForContact(ref impulses, i)[0];
        ref var tangent = ref impulses.GetTangentFriction(ref impulses);
        TangentMagnitude = new Vector2(tangent.X[0], tangent.Y[0]).Length();
    }

    public void ConvexTwoBody<T, U>(BodyHandle a, BodyHandle b, ref T prestep, ref U impulses)
        where T : struct, ITwoBodyConvexContactPrestep<T>
        where U : struct, IConvexContactAccumulatedImpulses<U> => throw new NotSupportedException();

    public void NonconvexOneBody<T, U>(BodyHandle body, ref T prestep, ref U impulses)
        where T : struct, INonconvexContactPrestep<T>
        where U : struct, INonconvexContactAccumulatedImpulses<U>
    {
        if (!GroundOnly) throw new NotSupportedException();
        for (int i=0;i<prestep.ContactCount;i++)
            if (prestep.GetContact(ref prestep,i).Normal.Z[0]>=.99f)
                NormalSum += impulses.GetImpulsesForContact(ref impulses,i).Penetration[0];
    }

    public void NonconvexTwoBody<T, U>(BodyHandle a, BodyHandle b, ref T prestep, ref U impulses)
        where T : struct, ITwoBodyNonconvexContactPrestep<T>
        where U : struct, INonconvexContactAccumulatedImpulses<U> => throw new NotSupportedException();
}
