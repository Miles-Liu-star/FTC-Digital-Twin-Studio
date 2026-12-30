using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace Studio
{
    // Preview triangles and the runtime's convex support points share this
    // construction. Never derive physics from WPF bounds or visibility.
    internal static class CollisionScene
    {
        const int Sides=16, CylinderSides=24;
        internal static int VertexCount(Collider c)
        {
            switch (c.Type) {
                case "Box": return 8;
                case "Sphere": return 7*Sides+2;
                case "Capsule": return 8*Sides+2;
                case "Cylinder": return 2*CylinderSides;
                default: return c.Hull.Length/3;
            }
        }

        static Matrix3D Frame(Collider c,Dictionary<string,RobotNode> nodes)
        {
            var m=Matrix3D.Identity;
            m.Scale(new Vector3D(.001,.001,.001));
            m.Rotate(new Quaternion(new Vector3D(1,0,0),c.Rotation[0]));
            m.Rotate(new Quaternion(new Vector3D(0,1,0),c.Rotation[1]));
            m.Rotate(new Quaternion(new Vector3D(0,0,1),c.Rotation[2]));
            m.Translate(new Vector3D(c.Position[0],c.Position[1],c.Position[2])/1000);
            for (string id=c.NodeId;id!=null;id=nodes[id].Parent) m.Append(nodes[id].Local());
            return m;
        }

        // Faces point out from an interior point of the initial tetrahedron.
        // Insert one point at a time, replacing visible faces with a horizon fan.
        struct Face
        {
            internal int A,B,C;
            internal Vector3D Normal;
            internal Face(int a,int b,int c,Point3D[] p,Point3D inside)
            {
                A=a; B=b; C=c;
                Normal=Vector3D.CrossProduct(p[b]-p[a],p[c]-p[a]);
                Normal.Normalize();
                if (Vector3D.DotProduct(Normal,inside-p[a])>0) {
                    B=c; C=b; Normal=-Normal;
                }
            }
        }

        static void Edge(HashSet<int> edges,int a,int b)
        {
            if (!edges.Remove(b*256+a)) edges.Add(a*256+b);
        }

        static int[] Convex(Point3D[] p)
        {
            var all=Enumerable.Range(0,p.Length);
            int b=all.OrderByDescending(i=>(p[i]-p[0]).LengthSquared).First();
            var line=p[b]-p[0];
            int c=all.OrderByDescending(i=>Vector3D.CrossProduct(line,p[i]-p[0]).LengthSquared).First();
            var normal=Vector3D.CrossProduct(line,p[c]-p[0]);
            normal.Normalize();
            int d=all.OrderByDescending(i=>Math.Abs(Vector3D.DotProduct(normal,p[i]-p[0]))).First();
            double tolerance=line.Length*1e-10;
            RobotModel.Require(Math.Abs(Vector3D.DotProduct(normal,p[d]-p[0]))>tolerance,
                Ui.Pick("凸包顶点共面或退化","Flat or degenerate convex hull"));
            var inside=p[0]+(line+(p[c]-p[0])+(p[d]-p[0]))*.25;
            var faces=new List<Face>{new Face(0,b,c,p,inside),new Face(0,b,d,p,inside),
                new Face(0,c,d,p,inside),new Face(b,c,d,p,inside)};
            var edges=new HashSet<int>();
            for (int i=0;i<p.Length;i++) {
                edges.Clear();
                for (int j=faces.Count-1;j>=0;j--) {
                    var face=faces[j];
                    if (Vector3D.DotProduct(face.Normal,p[i]-p[face.A])<=tolerance) continue;
                    Edge(edges,face.A,face.B); Edge(edges,face.B,face.C); Edge(edges,face.C,face.A);
                    faces.RemoveAt(j);
                }
                foreach (int e in edges) faces.Add(new Face(e/256,e%256,i,p,inside));
            }
            return faces.SelectMany(f=>new[]{f.A,f.B,f.C}).ToArray();
        }

        static Point3D[] Points(Collider c,Dictionary<string,RobotNode> nodes,out int[] triangles)
        {
            var p=new Point3D[VertexCount(c)];
            var size=c.Size;
            if (c.Type=="Box") {
                for (int i=0;i<8;i++) p[i]=new Point3D((i%2-.5)*size[0],((i/2)%2-.5)*size[1],(i/4-.5)*size[2]);
                triangles=new[]{0,2,3,0,3,1,4,5,7,4,7,6,0,1,5,0,5,4,2,6,7,2,7,3,0,4,6,0,6,2,1,3,7,1,7,5};
            } else if (c.Type=="ConvexHull") {
                for (int i=0;i<p.Length;i++)
                    p[i]=new Point3D(c.Hull[i*3]*size[0],c.Hull[i*3+1]*size[1],c.Hull[i*3+2]*size[2]);
                triangles=Convex(p);
            } else {
                bool cylinder=c.Type=="Cylinder", capsule=c.Type=="Capsule";
                int sides=cylinder ? CylinderSides : Sides, rings=cylinder ? 2 : capsule ? 8 : 7;
                double r=size[0], half=c.Type=="Sphere" ? 0 : size[2]/2;
                var faces=new List<int>();
                for (int j=0;j<rings;j++) {
                    double lat=cylinder ? 0 : (j-3-(capsule && j>=4 ? 1 : 0))*Math.PI/8;
                    double radius=r*Math.Cos(lat), z=r*Math.Sin(lat)+(j<rings/2 ? -half : half);
                    for (int i=0;i<sides;i++) {
                        int a=j*sides+i, b=j*sides+(i+1)%sides;
                        double angle=i*2*Math.PI/sides;
                        p[a]=new Point3D(radius*Math.Cos(angle),radius*Math.Sin(angle),z);
                        if (j!=0) faces.AddRange(new[]{a-sides,b-sides,a, b-sides,b,a});
                    }
                }
                int end=(rings-1)*sides;
                if (!cylinder) {
                    p[p.Length-2]=new Point3D(0,0,-half-r);
                    p[p.Length-1]=new Point3D(0,0,half+r);
                }
                for (int i=cylinder ? 1 : 0;i<(cylinder ? sides-1 : sides);i++) {
                    int j=(i+1)%sides;
                    faces.AddRange(new[]{cylinder ? 0 : p.Length-2,j,i, cylinder ? end : p.Length-1,end+i,end+j});
                }
                triangles=faces.ToArray();
            }
            var frame=Frame(c,nodes);
            frame.Transform(p);
            RobotModel.Require(p.All(v=>Math.Abs(v.X)<=10000 && Math.Abs(v.Y)<=10000 && Math.Abs(v.Z)<=10000),
                Ui.Pick("碰撞体坐标超出范围","Collider outside coordinate range"));
            return p;
        }

        internal static void ValidateGeometry(RobotModel model,CancellationToken token,Collider edited=null)
        {
            var nodes=model.Nodes.ToDictionary(n=>n.Id);
            IEnumerable<Collider> bodies=model.Collisions.Bodies;
            if (edited!=null) bodies=new[]{edited};
            foreach (var c in bodies) {
                token.ThrowIfCancellationRequested();
                int[] faces;
                Points(c,nodes,out faces);
            }
        }

        // Null = unchanged built-in solver. Hidden preview bodies are still solid.
        internal static double[][] Runtime(RobotModel model)
        {
            if (model==null || model.Collisions.Bodies.Count==0) return null;
            var nodes=model.Nodes.ToDictionary(n=>n.Id);
            var shapes=new List<double[]>();
            foreach (var c in model.Collisions.Bodies.Where(x=>x.Enabled)) {
                int[] faces;
                var points=Points(c,nodes,out faces);
                shapes.Add(points.SelectMany(p=>new[]{p.X*1000,p.Y*1000,p.Z*1000}).ToArray());
            }
            return shapes.Count==0 ? null : shapes.ToArray();
        }

        static MeshGeometry3D Wire(Point3D[] p,int[] faces,double width)
        {
            var mesh=new MeshGeometry3D();
            var edges=new Dictionary<int,Vector3D>();
            for (int i=0;i<faces.Length;i+=3) {
                var normal=Vector3D.CrossProduct(p[faces[i+1]]-p[faces[i]],p[faces[i+2]]-p[faces[i]]);
                normal.Normalize();
                for (int k=0;k<3;k++) {
                    int a=faces[i+k],b=faces[i+(k+1)%3],key=Math.Min(a,b)*256+Math.Max(a,b);
                    Vector3D before;
                    if (!edges.TryGetValue(key,out before)) { edges[key]=normal; continue; }
                    if (Vector3D.DotProduct(normal,before)>.99999) continue;
                    var u=Vector3D.CrossProduct(p[b]-p[a],normal);
                    u.Normalize();
                    foreach (var offset in new[]{u*width,normal*width}) {
                        int start=mesh.Positions.Count;
                        mesh.Positions.Add(p[a]+offset); mesh.Positions.Add(p[a]-offset);
                        mesh.Positions.Add(p[b]-offset); mesh.Positions.Add(p[b]+offset);
                        foreach (int index in new[]{0,1,2,0,2,3}) mesh.TriangleIndices.Add(start+index);
                    }
                }
            }
            return mesh;
        }

        internal static Model3DGroup Build(RobotModel model,string selectedColliderId,int view)
        {
            // Separate depth buffers in RobotPreview keep a fitted shape visible
            // even inside opaque CAD or another collider.
            var layers=new Model3DGroup();
            var regular=new Model3DGroup();
            var highlight=new Model3DGroup();
            layers.Children.Add(view==1 ? new Model3DGroup() :
                RobotScene.Build(model,view==0 && selectedColliderId==null ? model.Selected : null));
            layers.Children.Add(regular);
            layers.Children.Add(highlight);
            var nodes=model.Nodes.ToDictionary(n=>n.Id);
            foreach (var c in model.Collisions.Bodies.Where(x=>view!=0 && x.Visible)) {
                int[] triangles;
                var p=Points(c,nodes,out triangles);
                bool selected=c.Id==selectedColliderId;
                var result=selected ? highlight : regular;
                var color=selected ? Color.FromRgb(255,185,38) : c.Enabled ? Color.FromRgb(32,238,198) : Color.FromRgb(184,160,199);
                var mesh=new MeshGeometry3D { Positions=new Point3DCollection(p), TriangleIndices=new Int32Collection(triangles) };
                var fill=new DiffuseMaterial(new SolidColorBrush(Color.FromArgb((byte)(selected ? 123 : 68),color.R,color.G,color.B)));
                result.Children.Add(new GeometryModel3D(mesh,fill) { BackMaterial=fill });
                var edge=new EmissiveMaterial(new SolidColorBrush(color));
                double thickness=Math.Min(.0018,(mesh.Bounds.SizeX+mesh.Bounds.SizeY+mesh.Bounds.SizeZ)*.003);
                result.Children.Add(new GeometryModel3D(Wire(p,triangles,thickness*(selected ? 1.8 : 1)),edge) { BackMaterial=edge });
            }
            layers.Freeze();
            return layers;
        }
    }
}
