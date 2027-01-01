using System.Numerics;
using BepuPhysics;
using BepuPhysics.Collidables;
using BepuUtilities;

namespace PhysicsHost.Physics;

internal enum Geometry { Box, Sphere, Capsule, Cylinder, ConvexHull, StaticMesh, Compound, Wheel }

internal sealed record ColliderSpec
{
    public Geometry Kind { get; init; }
    public Vector3 Size { get; init; } = Vector3.One;
    public Vector3 Offset { get; init; }
    public Quaternion Rotation { get; init; } = Quaternion.Identity;
    public Vector3[] Points { get; init; } = [];
    public ColliderSpec[] Children { get; init; } = [];
    public bool Enabled { get; init; } = true;
    public uint? Group { get; init; }
    public uint? Mask { get; init; }
}

internal sealed partial class RigidWorld
{
    // Validate the whole tree before allocating any unmanaged shapes. Keep our own copy for reset.
    private static ColliderSpec Validate(ColliderSpec c, bool allowMesh, bool child = false)
    {
        if (c == null || !Enum.IsDefined(c.Kind) || !Finite(c.Offset) || !Finite(c.Size) ||
            !(Math.Abs(c.Rotation.LengthSquared() - 1) < .001f) ||
            c.Size.X < .0001f || c.Size.Y < .0001f || c.Size.Z < .0001f ||
            c.Children == null || c.Points == null || c.Points.Any(p => !Finite(p)))
            throw new ArgumentException("Invalid collider data.");
        if (c.Kind == Geometry.Compound ? child || c.Children.Length is < 1 or > 128 : c.Children.Length != 0)
            throw new ArgumentException("Expected 1..128 convex children on a compound only.");
        var p = c.Points;
        switch (c.Kind)
        {
            case Geometry.StaticMesh:
                if (!allowMesh || child || p.Length is < 3 or > 300000 || p.Length % 3 != 0)
                    throw new ArgumentException("Mesh requires a static root and triangle triples.");
                for (int j = 0; j < p.Length; j += 3)
                    if (Vector3.Cross(p[j+1]-p[j], p[j+2]-p[j]).LengthSquared() < 1e-16f)
                        throw new ArgumentException("Degenerate triangle.");
                break;
            case Geometry.ConvexHull:
                if (p.Length is < 4 or > 256) throw new ArgumentException("Hull requires 4..256 proxy vertices.");
                var axis = p.MaxBy(v => Vector3.DistanceSquared(v,p[0])) - p[0];
                var normal = p.Select(v => Vector3.Cross(axis,v-p[0])).MaxBy(v => v.LengthSquared());
                if (!p.Any(v => Math.Abs(Vector3.Dot(v-p[0],normal)) > 1e-10f))
                    throw new ArgumentException("Degenerate convex hull.");
                break;
            default:
                if (p.Length != 0 || c.Kind == Geometry.Capsule && c.Size.Z <= c.Size.X)
                    throw new ArgumentException("Unexpected vertices or invalid capsule height.");
                break;
        }
        return c with { Points = p.ToArray(), Rotation = Quaternion.Normalize(c.Rotation),
            Children = c.Children.Select(x => Validate(x, false, true)).ToArray() };
    }

    private (TypedIndex, BodyInertia) BuildShape(BodySpec body)
    {
        var root = body.Collider;
        var local = new RigidPose(root.Offset - body.CenterOfMass, root.Rotation);
        var shapes = simulation.Shapes;
        if (root.Kind == Geometry.StaticMesh)
        {
            Vector3 Transform(Vector3 p) => Vector3.Transform(p, local.Orientation) + local.Position;
            pool.Take<Triangle>(root.Points.Length / 3, out var triangles);
            for (int i = 0; i < triangles.Length; i++)
                triangles[i] = new Triangle(Transform(root.Points[i*3]), Transform(root.Points[i*3+1]), Transform(root.Points[i*3+2]));
            return (shapes.Add(new Mesh(triangles, Vector3.One, pool)), default);
        }

        var parts = root.Kind == Geometry.Compound ? root.Children : [root];
        float mass = body.Mass / parts.Length;
        using var builder = new CompoundBuilder(pool, shapes, parts.Length);
        foreach (var part in parts)
        {
            var pose = root.Kind != Geometry.Compound ? local :
                new RigidPose(local.Position + Vector3.Transform(part.Offset, local.Orientation),
                    local.Orientation * part.Rotation);
            var s = part.Size;
            if (part.Kind is Geometry.Capsule or Geometry.Cylinder)
                pose.Orientation *= Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI/2); // Y -> Z
            (TypedIndex, BodyInertia) Register<T>(T shape) where T : unmanaged, IConvexShape =>
                (shapes.Add(shape), shape.ComputeInertia(mass));
            (TypedIndex, BodyInertia) Hull()
            {
                var hull = new ConvexHull(part.Points, pool, out var center);
                pose.Position += Vector3.Transform(center, pose.Orientation);
                return Register(hull);
            }
            var (index, inertia) = part.Kind switch
            {
                Geometry.Box => Register(new Box(s.X,s.Y,s.Z)),
                Geometry.Sphere => Register(new Sphere(s.X/2)),
                Geometry.Capsule => Register(new Capsule(s.X/2,s.Z-s.X)),
                // Native cylinder axis Y is already the Studio wheel axle. Keep a single
                // convex constraint for unambiguous per-wheel normal load extraction.
                Geometry.Wheel => Register(new Cylinder(s.X/2,s.Y)),
                Geometry.Cylinder => Register(new Cylinder(s.X/2,s.Z)),
                Geometry.ConvexHull => Hull(),
                _ => throw new ArgumentException("Expected convex proxy.")
            };
            if (root.Kind != Geometry.Compound && pose.Position == default && pose.Orientation == Quaternion.Identity)
                return (index, inertia);
            // The TypedIndex overload expects inertia in the compound frame.
            var rotation = Matrix3x3.CreateFromQuaternion(pose.Orientation);
            Symmetric3x3.RotationSandwich(rotation, inertia.InverseInertiaTensor, out var rotated);
            builder.Add(index, pose, rotated, mass);
        }
        // Do not recenter: the caller supplied the model-space center of mass.
        builder.BuildDynamicCompound(out var children, out var combined);
        return (shapes.Add(new Compound(children)), combined);
    }
}
