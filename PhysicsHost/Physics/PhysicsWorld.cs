using System.Numerics;
using BepuPhysics;
using BepuPhysics.Collidables;
using BepuPhysics.CollisionDetection;
using BepuPhysics.Constraints;
using BepuUtilities;
using BepuUtilities.Memory;
using static PhysicsHost.Physics.PhysicsSettings;

namespace PhysicsHost.Physics;

internal sealed class PhysicsWorld : IDisposable
{
    private readonly BufferPool pool = new();
    private readonly Simulation simulation;
    private readonly BodyHandle[] boxes;
    public StaticHandle Ground { get; }
    public BodyReference BoxAt(int index = 0) => simulation.Bodies[boxes[index]];
    public long Steps { get; private set; }

    public PhysicsWorld(int count = 1, ContactProbe? probe = null)
    {
        if (count is < 1 or > 100 || (probe != null && count != 1))
            throw new ArgumentOutOfRangeException(nameof(count));

        simulation = Simulation.Create(pool, new Contacts(probe), new GravityIntegrator(), new SolveDescription(8, 1));
        var ground = simulation.Shapes.Add(new Box(32, 32, 1));
        Ground = simulation.Statics.Add(new StaticDescription(new Vector3(0, 0, -0.5f), ground));

        var box = new Box(Side, Side, Side);
        var shape = simulation.Shapes.Add(box);
        var inertia = box.ComputeInertia(Mass);
        boxes = new BodyHandle[count];
        for (int i = 0; i < count; i++)
        {
            // Disable sleeping so the benchmark always pays for active floor contacts.
            var center = new Vector3(i % 10, i / 10, StartZ);
            boxes[i] = simulation.Bodies.Add(BodyDescription.CreateDynamic(center, inertia,
                new CollidableDescription(shape, 0.05f), new BodyActivityDescription(-1)));
        }
    }

    public void Step()
    {
        simulation.Timestep(Dt);
        Steps++;
    }

    public void AdvanceControl(float impulseZ)
    {
        BoxAt().ApplyLinearImpulse(new Vector3(0, 0, impulseZ));
        for (int i = 0; i < StepsPerControl; ++i) Step();
    }

    public ContactImpulses ReadBoxContact()
    {
        ref var constraints = ref BoxAt().Constraints;
        ContactImpulses result = default;
        if (constraints.Count != 1 || !simulation.NarrowPhase.TryExtractSolverContactData(
                constraints[0].ConnectingConstraintHandle, ref result))
            throw new InvalidOperationException("Expected exactly one box/ground constraint.");
        return result;
    }

    public void Dispose()
    {
        simulation.Dispose();
        pool.Clear();
    }

    private struct GravityIntegrator : IPoseIntegratorCallbacks
    {
        public AngularIntegrationMode AngularIntegrationMode => AngularIntegrationMode.Nonconserving;
        public bool AllowSubstepsForUnconstrainedBodies => false;
        public bool IntegrateVelocityForKinematics => false;
        public void Initialize(Simulation simulation) { }
        public void PrepareForIntegration(float dt) { }

        public void IntegrateVelocity(Vector<int> bodyIndices, Vector3Wide position, QuaternionWide orientation,
            BodyInertiaWide localInertia, Vector<int> integrationMask, int workerIndex, Vector<float> dt,
            ref BodyVelocityWide velocity) => velocity.Linear.Z -= Gravity * dt;
    }

    private struct Contacts(ContactProbe? probe) : INarrowPhaseCallbacks
    {
        private Simulation simulation = null!;
        public void Initialize(Simulation world) => simulation = world;
        public void Dispose() { }

        public bool AllowContactGeneration(int worker, CollidableReference a, CollidableReference b,
            ref float margin) => a.Mobility == CollidableMobility.Dynamic || b.Mobility == CollidableMobility.Dynamic;

        public bool ConfigureContactManifold<T>(int worker, CollidablePair pair, ref T manifold,
            out PairMaterialProperties material) where T : unmanaged, IContactManifold<T>
        {
            material = new PairMaterialProperties(0.7f, 2f, new SpringSettings(30, 1));
            if (probe != null && manifold.Count > 0)
                probe.Capture(simulation, pair, ref manifold);
            return true;
        }

        public bool AllowContactGeneration(int worker, CollidablePair pair, int childA, int childB) => true;
        public bool ConfigureContactManifold(int worker, CollidablePair pair, int childA, int childB,
            ref ConvexContactManifold manifold) => true;
    }
}
