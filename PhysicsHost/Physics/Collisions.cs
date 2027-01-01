using System.Numerics;
using BepuPhysics.Collidables;
using BepuPhysics.CollisionDetection;
using PairKey = (string First, string Second);

namespace PhysicsHost.Physics;

internal enum Phase { Enter, Stay, Exit }
internal readonly record struct Contact(string A, string B, Vector3 Point, Vector3 Normal, float Depth);
internal readonly record struct CollisionEvent(long Step, Phase Phase, Contact Contact);

internal sealed partial class RigidWorld
{
    private readonly Dictionary<uint, BodySpec> owners = new();
    private Dictionary<PairKey, Contact> active = new(), pending = new();
    private readonly List<CollisionEvent> events = new();
    private readonly List<Contact> points = new();
    public IReadOnlyList<CollisionEvent> Events => events;
    public IReadOnlyList<Contact> ContactsNow => points;

    private static uint Key(Entry e) => (e.Spec.Type == Motion.Static
        ? new CollidableReference(e.Fixed)
        : new CollidableReference(e.Spec.Type == Motion.Dynamic ? CollidableMobility.Dynamic :
            CollidableMobility.Kinematic, e.Body)).Packed;

    private static ColliderSpec Part(BodySpec body, int child) =>
        child >= 0 && body.Collider.Kind == Geometry.Compound ? body.Collider.Children[child] : body.Collider;

    private bool Allow(CollidableReference a, CollidableReference b, int ca = -1, int cb = -1)
    {
        if (a.Mobility != CollidableMobility.Dynamic && b.Mobility != CollidableMobility.Dynamic) return false;
        var x = owners[a.Packed];
        var y = owners[b.Packed];
        if (!x.CollisionEnabled || !y.CollisionEnabled || !x.Collider.Enabled || !y.Collider.Enabled) return false;
        // Defer compound masks to the per-child callback so an override can enable a pair.
        if (ca < 0 && (x.Collider.Kind == Geometry.Compound || y.Collider.Kind == Geometry.Compound)) return true;
        var p = Part(x, ca);
        var q = Part(y, cb);
        return p.Enabled && q.Enabled &&
            ((p.Group ?? x.Collider.Group ?? x.Group) & (q.Mask ?? y.Collider.Mask ?? y.Mask)) != 0 &&
            ((q.Group ?? y.Collider.Group ?? y.Group) & (p.Mask ?? x.Collider.Mask ?? x.Mask)) != 0;
    }

    private void Capture<T>(CollidablePair pair, ref T manifold, string a, string b)
        where T : unmanaged, IContactManifold<T>
    {
        var origin = pair.A.Mobility == CollidableMobility.Static
            ? simulation.Statics[pair.A.StaticHandle].Pose.Position : simulation.Bodies[pair.A.BodyHandle].Pose.Position;
        PairKey key = string.CompareOrdinal(a,b) < 0 ? (a,b) : (b,a);
        for (int i = 0; i < manifold.Count; i++)
        {
            manifold.GetContact(i, out var offset, out var normal, out var depth, out _);
            if (depth < -.0001f) continue; // Ignore speculative gaps beyond 0.1 mm.
            var contact = new Contact(a,b,origin + offset,normal,depth);
            points.Add(contact);
            if (!pending.TryGetValue(key, out var old) || old.Depth < depth) pending[key] = contact;
        }
    }

    private void CommitContacts()
    {
        foreach (var (key,c) in pending)
            events.Add(new(Steps, active.ContainsKey(key) ? Phase.Stay : Phase.Enter, c));
        foreach (var (key,c) in active)
            if (!pending.ContainsKey(key)) events.Add(new(Steps, Phase.Exit, c));
        (active,pending) = (pending,active);
        pending.Clear();
    }

    // Changes take effect at the next complete step, without replacing the body
    // or disturbing its momentum. The normal pair diff then produces Exit/Enter.
    public void SetCollision(string id, bool enabled, uint? group = null, uint? mask = null)
    {
        Ready();
        var entry = objects[id];
        var root = entry.Spec.Collider;
        var spec = entry.Spec with { CollisionEnabled = enabled,
            Collider = root with { Enabled = enabled, Group = group ?? root.Group, Mask = mask ?? root.Mask } };
        objects[id] = entry with { Spec = spec };
        owners[Key(entry)] = spec;
    }

    private void Forget(Entry entry)
    {
        owners.Remove(Key(entry));
        string id = entry.Spec.Id;
        foreach (var key in active.Keys.Where(k => k.First == id || k.Second == id).ToArray())
        {
            events.Add(new(Steps, Phase.Exit, active[key]));
            active.Remove(key);
        }
        points.RemoveAll(c => c.A == id || c.B == id);
    }

    private void ClearContacts()
    {
        owners.Clear();
        active.Clear();
        pending.Clear();
        points.Clear();
        events.Clear();
    }
}
