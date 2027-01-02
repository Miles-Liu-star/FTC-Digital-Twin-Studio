using System.Numerics;
using BepuPhysics;
using BepuPhysics.Collidables;
using BepuPhysics.CollisionDetection;
using BepuPhysics.Constraints;
using BepuUtilities;
using BepuUtilities.Memory;

namespace PhysicsHost.Physics;

internal enum Motion { Dynamic, Static, Kinematic }
internal sealed record BodySpec(string Id)
{
    public Motion Type { get; init; }
    public Vector3 Position { get; init; }
    public ColliderSpec Collider { get; init; } = new();
    public float Mass { get; init; } = 1;
    public Quaternion Rotation { get; init; } = Quaternion.Identity;
    public Vector3 LinearVelocity { get; init; }
    public Vector3 AngularVelocity { get; init; }
    public Vector3 CenterOfMass { get; init; }
    public Vector3? Inertia { get; init; }
    public bool GravityEnabled { get; init; } = true;
    public bool CollisionEnabled { get; init; } = true;
    public float Friction { get; init; } = .7f;
    public float Restitution { get; init; }
    public uint Group { get; init; } = 1;
    public uint Mask { get; init; } = uint.MaxValue;
}

// Single writer. No engine reference escapes this world or appears in the wire format.
internal sealed partial class RigidWorld : IDisposable
{
    private sealed record Entry(BodySpec Spec, TypedIndex Shape, BodyHandle Body, StaticHandle Fixed);
    private readonly Dictionary<string, Entry> objects = new(StringComparer.Ordinal);
    private readonly List<Entry> moving = new();
    public int ConstraintCount => simulation.Solver.CountConstraints();
    private readonly BufferPool pool = new();
    private Simulation simulation;
    public long Steps { get; private set; }
    public long Epoch { get; private set; }
    public float Dt { get; }
    public Vector3 Gravity { get; }
    public bool Paused { get; set; }
    public bool Faulted { get; private set; }
    private bool disposed;
    public int StaticCount => simulation.Statics.Count;
    public int BodyCount => objects.Count - StaticCount;
    public int ColliderCount => objects.Count;

    public RigidWorld(Vector3? gravity = null, float dt = PhysicsSettings.Dt)
    {
        Gravity = gravity ?? -Vector3.UnitZ * PhysicsSettings.Gravity;
        if (!Finite(Gravity) || !(dt >= .0001f && dt <= .05f)) throw new ArgumentException("Invalid gravity or fixed step.");
        Dt = dt;
        simulation = Create();
    }

    private Simulation Create() => Simulation.Create(pool, new Contacts(this), new Integrator(), rig?.Mechanism==null ? new SolveDescription(rig == null ? 8 : 24, 1) : new SolveDescription(24,1,32));
    private static bool Finite(Vector3 v) => float.IsFinite(v.LengthSquared());
    private void Ready()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (Faulted) throw new InvalidOperationException("World faulted. Reset required.");
    }

    public void Add(BodySpec spec)
    {
        Ready();
        if (rig != null && rig.Mechanism==null && !field && objects.Count >= rig.Wheels.Length+(rig.Wheels.Length==4 ? 2 : 1))
            throw new InvalidOperationException("Mecanum test stand supports a single static floor only.");
        if (string.IsNullOrWhiteSpace(spec.Id) || objects.ContainsKey(spec.Id))
            throw new ArgumentException($"Missing or duplicate object ID '{spec.Id}'.");
        if (!Finite(spec.Position) || !(spec.Mass >= 1e-6f && spec.Mass <= 1e8f))
            throw new ArgumentException($"Invalid geometry or mass for {spec.Id}.");
        if (!Enum.IsDefined(spec.Type) || !Finite(spec.CenterOfMass) || !Finite(spec.LinearVelocity) ||
            (spec.Type == Motion.Static && (spec.LinearVelocity != default || spec.AngularVelocity != default)) ||
            !Finite(spec.AngularVelocity) || !(Math.Abs(spec.Rotation.LengthSquared() - 1) < .001f) ||
            !(spec.Friction >= 0 && spec.Friction <= 10 && spec.Restitution >= 0 && spec.Restitution <= 1) ||
            (spec.Inertia is Vector3 d && !(Finite(d) && d.X >= 1e-12f && d.Y >= 1e-12f && d.Z >= 1e-12f &&
                d.X + d.Y >= d.Z && d.X + d.Z >= d.Y && d.Y + d.Z >= d.X)))
            throw new ArgumentException($"Invalid body properties for {spec.Id}.");
        spec = spec with { Rotation = Quaternion.Normalize(spec.Rotation),
            Collider = Validate(spec.Collider, spec.Type == Motion.Static) };
        var (shape, inertia) = BuildShape(spec);
        if (spec.Inertia is Vector3 i)
            inertia.InverseInertiaTensor = new Symmetric3x3 { XX = 1/i.X, YY = 1/i.Y, ZZ = 1/i.Z };
        var pose = new RigidPose(spec.Position + Vector3.Transform(spec.CenterOfMass, spec.Rotation), spec.Rotation);
        var velocity = new BodyVelocity(spec.LinearVelocity, spec.AngularVelocity);
        BodyHandle body = default;
        StaticHandle fixedHandle = default;
        if (spec.Type == Motion.Static)
            fixedHandle = simulation.Statics.Add(new StaticDescription(pose, shape));
        else
        {
            var collision = new CollidableDescription(shape, .05f);
            var active = new BodyActivityDescription(-1);
            body = simulation.Bodies.Add(spec.Type == Motion.Dynamic
                ? BodyDescription.CreateDynamic(pose, velocity, inertia, collision, active)
                : BodyDescription.CreateKinematic(pose, velocity, collision, active));
        }
        var entry = new Entry(spec, shape, body, fixedHandle);
        if (spec.Type != Motion.Static) moving.Add(entry);
        objects.Add(spec.Id, entry);
        owners.Add(Key(entry), spec);
    }

    public bool Remove(string id)
    {
        Ready();
        if (rig != null) throw new InvalidOperationException("Replace the complete mecanum assembly.");
        if (!objects.Remove(id, out var entry)) return false;
        moving.Remove(entry);
        Forget(entry);
        if (entry.Spec.Type == Motion.Static) simulation.Statics.Remove(entry.Fixed);
        else simulation.Bodies.Remove(entry.Body);
        simulation.Shapes.RecursivelyRemoveAndDispose(entry.Shape, pool);
        return true;
    }

    public void Step()
    {
        Ready();
        if (Paused) return;
        try
        {
            drive?.Apply(this);
            ApplyMechanisms();
            foreach (var entry in moving)
            {
                var body = simulation.Bodies[entry.Body];
                if (entry.Spec.Type == Motion.Dynamic && entry.Spec.GravityEnabled)
                    body.ApplyLinearImpulse(Gravity * (Dt * entry.Spec.Mass));
                if (!Finite(body.Velocity.Linear) || !Finite(body.Velocity.Angular))
                    throw new ArithmeticException($"Velocity overflow on {entry.Spec.Id}. Reset required.");
            }
            events.Clear();
            points.Clear();
            simulation.Timestep(Dt);
            SolveTires();
            drive?.Measure(this);
            MeasureMechanisms();
            foreach (var entry in moving)
            {
                var body = simulation.Bodies[entry.Body];
                if (!Finite(body.Pose.Position) || !(Math.Abs(body.Pose.Orientation.LengthSquared()-1) < .01f) ||
                    !Finite(body.Velocity.Linear) || !Finite(body.Velocity.Angular))
                    throw new ArithmeticException($"Invalid Bepu state on {entry.Spec.Id}. Reset required.");
            }
            Steps++;
            CommitContacts();
        }
        catch { Faulted = true; throw; }
    }

    public void Reset()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        var specs = objects.Values.Select(e => e.Spec).ToArray();
        simulation.Dispose();
        pool.Clear();
        objects.Clear();
        moving.Clear();
        ClearContacts();
        simulation = Create();
        Steps = 0;
        Epoch++;
        Faulted = Paused = false;
        foreach (var spec in specs) Add(spec);
        tires.Clear();
        drive?.Reset();
        AttachWheels();
        AttachMechanisms();
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        simulation.Dispose();
        pool.Clear();
        objects.Clear();
        moving.Clear();
        ClearContacts();
    }

    // Gravity is applied once as an external impulse, before Bepu predicts contacts.
    private struct Integrator : IPoseIntegratorCallbacks
    {
        public AngularIntegrationMode AngularIntegrationMode => AngularIntegrationMode.ConserveMomentum;
        public bool AllowSubstepsForUnconstrainedBodies => false;
        public bool IntegrateVelocityForKinematics => false;
        public void Initialize(Simulation simulation) { }
        public void PrepareForIntegration(float dt) { }
        public void IntegrateVelocity(Vector<int> indices, Vector3Wide position, QuaternionWide orientation,
            BodyInertiaWide inertia, Vector<int> mask, int worker, Vector<float> dt, ref BodyVelocityWide velocity) { }
    }

    private struct Contacts(RigidWorld world) : INarrowPhaseCallbacks
    {
        public void Initialize(Simulation simulation) { }
        public void Dispose() { }
        public bool AllowContactGeneration(int worker, CollidableReference a, CollidableReference b,
            ref float margin) => world.Allow(a,b);
        public bool ConfigureContactManifold<T>(int worker, CollidablePair pair, ref T manifold,
            out PairMaterialProperties material) where T : unmanaged, IContactManifold<T>
        {
            var a = world.owners[pair.A.Packed];
            var b = world.owners[pair.B.Packed];
            // Bepu 2.4 exposes spring response, not a Newton restitution target.
            float bounce = Math.Max(a.Restitution,b.Restitution);
            // 2.4 convex manifolds share a tangent constraint capped using the mean
            // normal impulse. Convert Coulomb mu to the total normal load.
            float scale = manifold.Convex ? Math.Max(1,manifold.Count) : 1;
            material = new(scale * MathF.Sqrt(a.Friction*b.Friction), 2 + 12*bounce,
                world.rig != null && (a.Collider.Kind == Geometry.Wheel || b.Collider.Kind == Geometry.Wheel)
                    ? new SpringSettings(90,1) : new SpringSettings(30 - 20*bounce, 1 - .99f*bounce));
            if (world.pieces.Length>0 && (a.Group==4 || b.Group==4)) {
                var other=a.Group==4 ? b : a;
                if (other.Group==4 || other.Id==world.rig!.Chassis.Id ||
                    world.rotors.TryGetValue(other.Id,out var rotor) && rotor.Gate)
                    material=new(other.Group==4 ? .18f : .6f, 6, new SpringSettings(110,1));
                else if (world.rotors.ContainsKey(other.Id) && manifold.Count>0) {
                    // Compliant tread at the surface, increasing stiffness toward the hub.
                    manifold.GetContact(0,out _,out _,out var depth,out _);
                    var hz=30+Math.Clamp((depth-.007f)*6000,0,70);
                    material=new(MathF.Sqrt(a.Friction*b.Friction),5,new SpringSettings(hz,1));
                }
            }
            world.Capture(pair,ref manifold,a.Id,b.Id);
            return true;
        }
        public bool AllowContactGeneration(int worker, CollidablePair pair, int childA, int childB) =>
            world.Allow(pair.A,pair.B,childA,childB);
        public bool ConfigureContactManifold(int worker, CollidablePair pair, int childA, int childB,
            ref ConvexContactManifold manifold) => true;
    }
}
