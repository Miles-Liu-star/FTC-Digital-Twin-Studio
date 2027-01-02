using System.Numerics;
using System.Text.Json;

namespace PhysicsHost.Physics;

internal sealed partial class RigidWorld
{
    private bool field;

    // Same exported CAD prisms as FieldCollision. Keep the deck's inside edges as
    // the playing limits. Its thickness is independent of the perimeter height.
    private void InstallField()
    {
        field = true;
        using var stream = typeof(RigidWorld).Assembly.GetManifestResourceStream("biobuzz.json")!;
        using var json = JsonDocument.Parse(stream);
        var deck = json.RootElement.GetProperty("deck");
        static Vector3 Point(JsonElement p) => new Vector3(p[0].GetSingle(),p[1].GetSingle(),p[2].GetSingle())/1000;
        var min = Point(deck[0]);
        var max = Point(deck[1]);
        var size = max-min;
        var mid = (max+min)/2;
        void Box(string id,Vector3 center,Vector3 extent) =>
            Add(new(id) { Type = Motion.Static, Position = center, Collider = new() { Size = extent } });
        Box("floor",mid,size);
        foreach (int sign in new[]{-1,1})
        {
            Box("edgeX"+sign,new(mid.X+sign*(size.X/2+.025f),mid.Y,.15f),new(.05f,size.Y,.30f));
            Box("edgeY"+sign,new(mid.X,mid.Y+sign*(size.Y/2+.025f),.15f),new(size.X,.05f,.30f));
        }
        int index = 0;
        foreach (var solid in json.RootElement.GetProperty("solids").EnumerateArray())
        {
            var xy = solid.GetProperty("xy");
            var vertices = new Vector3[xy.GetArrayLength()];
            float low = solid.GetProperty("low").GetSingle()/1000;
            float high = solid.GetProperty("high").GetSingle()/1000;
            for (int j=0;j<vertices.Length;j+=2)
            {
                vertices[j] = new(xy[j].GetSingle()/1000,xy[j+1].GetSingle()/1000,low);
                vertices[j+1] = vertices[j] with { Z = high };
            }
            // Merge consecutive CAD samples closer than 0.01 mm before making triangles.
            var ring = new List<Vector3>();
            for (int j=0;j<vertices.Length;j+=2)
            {
                if (ring.Count>0 && Vector3.Distance(ring[^2],vertices[j])<1e-5f) continue;
                ring.Add(vertices[j]);
                ring.Add(vertices[j+1]);
            }
            if (Vector3.Distance(ring[0],ring[^2])<1e-5f) ring.RemoveRange(ring.Count-2,2);
            vertices = ring.ToArray();
            var center = vertices.Aggregate(Vector3.Zero,(a,b)=>a+b)/vertices.Length;
            // These are already convex CCW footprints. Triangulate explicitly:
            // reducing thin, almost collinear CAD faces with 2.4's hull builder is unsafe.
            // Bepu front faces wind clockwise when viewed from outside.
            var faces = new List<Vector3>(vertices.Length*6);
            var bottom = center with { Z = low };
            var top = center with { Z = high };
            for (int j=0;j<vertices.Length;j+=2)
            {
                int k = (j+2)%vertices.Length;
                var a = vertices[j]; var b = vertices[k];
                var c = vertices[j+1]; var d = vertices[k+1];
                faces.AddRange([bottom,a,b, top,d,c, a,c,d, a,d,b]);
            }
            Add(new($"fixed-{index++}") { Type = Motion.Static, Position = center,
                Collider = new() { Kind = Geometry.StaticMesh, Points = faces.Select(v=>v-center).ToArray() } });
        }
    }
}
