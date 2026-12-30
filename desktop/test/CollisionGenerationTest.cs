using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Media.Media3D;

namespace Studio
{
    internal static class CollisionGenerationTest
    {
        // Also runnable via csc /main:Studio.CollisionGenerationTest for an
        // isolated fit benchmark without launching the desktop or a Java VM.
        static int Main()
        {
            try { Run(); return 0; }
            catch (Exception error) { Console.WriteLine(error.Message); return 1; }
        }

        static readonly CancellationToken none=CancellationToken.None;
        static readonly string[] modes={"Fast","Balanced","Accurate"};

        static void Check(bool value,string what)
        {
            if (!value) throw new Exception("Collision generation: "+what);
        }

        sealed class Triangles
        {
            readonly List<Point3D> vertices=new List<Point3D>();
            readonly List<int> faces=new List<int>();
            internal CadMesh Encode() { return CadMesh.Encode(vertices,faces,0,none); }

            // One watertight, concave island. Split all shared indices as in STL.
            internal void U(bool upright,bool sheet=false)
            {
                int[] xy={0,0,100,0,100,100,70,100,70,30,30,30,30,100,0,100};
                var indices=new List<int>();
                for (int i=0;i<8;i++) {
                    int j=(i+1)%8;
                    indices.AddRange(new[]{i,j,j+8,i,j+8,i+8});
                }
                for (int z=0;z<=8;z+=8)
                    foreach (int i in new[]{0,1,4,0,4,5,1,2,3,1,3,4,0,5,6,0,6,7}) indices.Add(i+z);
                foreach (int i in sheet ? indices.Skip(48).Take(18) : indices) {
                    int x=xy[i%8*2],y=xy[i%8*2+1],z=i/8*15;
                    faces.Add(vertices.Count);
                    vertices.Add(new Point3D(x*.001,(upright ? z : y)*.001,(upright ? y : z)*.001));
                }
            }

            internal void Frame()
            {
                foreach (int z in new[]{0,20})
                    foreach (int r in new[]{200,190})
                        foreach (int i in new[]{0,1,3,2})
                            vertices.Add(new Point3D(((i&1)*2-1)*r*.001,((i&2)-1)*r*.001,z*.001));
                for (int i=0;i<4;i++) {
                    int j=(i+1)%4;
                    foreach (int layer in new[]{0,8})
                        faces.AddRange(new[]{layer+i,layer+j,layer+j+4,layer+i,layer+j+4,layer+i+4});
                    foreach (int layer in new[]{0,4})
                        faces.AddRange(new[]{layer+i,layer+j,layer+j+8,layer+i,layer+j+8,layer+i+8});
                }
            }

            internal void Hoop(int slices,double phase)
            {
                for (int i=0;i<slices;i++) {
                    double t=(i+phase)*2*Math.PI/slices;
                    foreach (double z in new[]{-.01,.01})
                        foreach (double r in new[]{.05,.03})
                            vertices.Add(new Point3D(r*Math.Cos(t),r*Math.Sin(t),z));
                    int a=4*i,b=4*((i+1)%slices);
                    foreach (int u in new[]{0,1,3,2}) {
                        int v=u==0 ? 1 : u==1 ? 3 : u==3 ? 2 : 0;
                        faces.AddRange(new[]{a+u,b+u,b+v,a+u,b+v,a+v});
                    }
                }
            }

            internal void Box(double z)
            {
                int offset=vertices.Count;
                for (int i=0;i<8;i++) vertices.Add(new Point3D((i&1)*.2,((i>>1)&1)*.1,z+(i>>2)*.02));
                foreach (int i in new[]{0,2,3,0,3,1,4,5,7,4,7,6,0,1,5,0,5,4,2,6,7,2,7,3,0,4,6,0,6,2,1,3,7,1,7,5})
                    faces.Add(offset+i);
            }

            // Y-axis cylinder when rings=1, otherwise a sphere or ellipsoid.
            internal void Round(int slices,int rings,double stretch)
            {
                for (int j=0;j<=rings;j++) {
                    double t=Math.PI*(j/(double)rings-.5);
                    double radius=.05*(rings==1 ? 1 : Math.Cos(t));
                    for (int i=0;i<slices;i++) {
                        double a=i*2*Math.PI/slices;
                        vertices.Add(new Point3D(radius*Math.Cos(a),.05*stretch*Math.Sin(t),radius*Math.Sin(a)));
                        if (j==0) continue;
                        int left=(j-1)*slices+i,right=(j-1)*slices+(i+1)%slices;
                        faces.AddRange(new[]{left,right,left+slices,right,right+slices,left+slices});
                    }
                }
                if (rings==1)
                    for (int i=1;i<slices-1;i++) faces.AddRange(new[]{0,i+1,i,slices,slices+i,slices+i+1});
            }
        }

        static RobotNode MeshNode(CadMesh mesh)
        {
            var node=RobotNode.Create("Mesh","CAD","owner");
            node.Asset=mesh.Key;
            return node;
        }

        static List<Collider> Fit(CadMesh mesh,string mode="Balanced")
        {
            return CollisionGenerator.Generate(MeshNode(mesh),mesh,mode,none);
        }

        // A convex footprint excludes the hub axis exactly when all of its
        // vertices fit into a single open half-plane through that axis.
        static bool ExcludesAxis(double[] xyz,double x,double y)
        {
            var angle=Enumerable.Range(0,xyz.Length/3).Select(i=>Math.Atan2(xyz[i*3+1]-y,xyz[i*3]-x)).OrderBy(v=>v).ToArray();
            for (int i=1;i<angle.Length;i++) if (angle[i]-angle[i-1]>Math.PI) return true;
            return angle.Last()-angle.First()<Math.PI;
        }

        static void Benchmark(CadMesh mesh)
        {
            var node=MeshNode(mesh);
            var clock=new Stopwatch();
            foreach (var mode in modes) {
                // Time a fresh fit of an already decoded mesh, bypassing the
                // model-level template cache. No disk or WPF rendering time.
                var sample=CollisionGenerator.Generate(node,mesh,mode,none);
                var ms=new double[7];
                for (int i=0;i<ms.Length;i++) {
                    clock.Restart();
                    CollisionGenerator.Generate(node,mesh,mode,none);
                    clock.Stop();
                    ms[i]=clock.Elapsed.TotalMilliseconds;
                }
                Array.Sort(ms);
                Console.WriteLine("CAD fit {0}: triangles={1}, RTM={2} bytes, bodies={3}, vertices={4}, median(7)={5:F3} ms",
                    mode,mesh.Batches.Sum(b=>b.TriangleIndices.Count)/3,mesh.Bytes.Length,
                    sample.Count,sample.Sum(c=>CollisionScene.VertexCount(c)),ms[3]);
            }
        }

        internal static void Run()
        {
            foreach (string type in new[]{"Box","Sphere","Cylinder"}) {
                var node=RobotNode.Create(type,"part","owner");
                node.Size=new[]{80d,45,60};
                node.Position[0]=150;
                node.Scale[2]=-3;
                var body=CollisionGenerator.Generate(node,null,"Balanced",none).Single();
                Check(body.NodeId==node.Id && body.Type==type && !body.Approximate &&
                    body.Position.All(x=>x==0) && body.Size[0]==(type=="Box" ? 80 : 40) &&
                    (type=="Sphere" || body.Size[2]==60),"primitive local dimensions "+type);
            }
            var layers=new Triangles();
            layers.Box(.1); layers.Box(.26);
            var pair=Fit(layers.Encode());
            Check(pair.Count==2 && pair.All(c=>c.Type=="Box" && !c.Approximate &&
                Math.Abs(c.Size[0]-200)<1e-5 && Math.Abs(c.Size[2]-20)<1e-5) &&
                Math.Abs(pair[0].Position[2]-pair[1].Position[2])>159.9,"disconnected height gap");
            var wheel=new Triangles();
            wheel.Round(32,1,.4);
            var cylinder=Fit(wheel.Encode()).Single();
            Check(cylinder.Type=="Cylinder" && cylinder.Rotation[0]==-90 &&
                Math.Abs(cylinder.Size[0]-50)<1e-6 && Math.Abs(cylinder.Size[2]-40)<1e-6,"Y-axis CAD roller");
            var ball=new Triangles();
            ball.Round(24,12,1);
            Check(Fit(ball.Encode()).Single().Type=="Sphere","CAD sphere");
            var frame=new Triangles();
            frame.Frame();
            var rails=Fit(frame.Encode());
            Check(rails.Count>=4 && rails.All(c=>Math.Abs(c.Position[0])>c.Size[0]/2 ||
                Math.Abs(c.Position[1])>c.Size[1]/2),"thin chassis rail gap");
            foreach (int sides in new[]{8,16,24,32,64}) foreach (double phase in new[]{0d,.5}) {
                var hoop=new Triangles();
                hoop.Hoop(sides,phase);
                var rim=hoop.Encode();
                var model=RobotModel.New();
                var owner=MeshNode(rim);
                owner.Parent=model.Root.Id;
                model.Nodes.Add(owner);
                model.Assets.Add(rim.Key,rim);
                foreach (var mode in modes) {
                    var assembly=CollisionModel.Generate(model,"All",mode,true,none);
                    var shapes=CollisionScene.Runtime(assembly);
                    foreach (int x in new[]{-10,0,10}) foreach (int y in new[]{-10,0,10})
                        Check(shapes.Length>2 && shapes.All(p=>ExcludesAxis(p,x,y)),
                            "hollow rim turned solid "+mode+" sides="+sides+" phase="+phase+" x="+x+" y="+y);
                }
            }
            var tilted=Matrix3D.Identity;
            tilted.Rotate(new Quaternion(new Vector3D(1,2,3),47));
            var tetra=CadMesh.Encode(new[]{new Point3D(),new Point3D(.07,0,0),new Point3D(0,.1,0),new Point3D(0,0,.015)}
                .Select(p=>tilted.Transform(p)).ToArray(),new[]{0,1,2,0,3,2,0,1,3,1,2,3},0,none);
            var hull=Fit(tetra).Single();
            Check(hull.Type=="ConvexHull" && hull.Hull.Length==12,"tilted irregular mesh");
            foreach (int test in new[]{0,1,2}) {
                bool upright=test==1;
                var bent=new Triangles();
                bent.U(upright,test==2);
                var mesh=bent.Encode();
                int y=upright ? 2 : 1;
                foreach (string mode in modes) {
                    var parts=Fit(mesh,mode);
                    Check(parts.Count>=3 && parts.All(c=>c.Type=="Box"),"connected U partition "+mode);
                    Func<double,double,bool> hit=(x,v)=>parts.Any(c=>Math.Abs(x-c.Position[0])<=c.Size[0]/2 &&
                        Math.Abs(v-c.Position[y])<=c.Size[y]/2);
                    Check(!hit(50,75) && hit(10,75) && hit(90,75) && hit(50,10),"U opening and solid legs "+mode);
                }
                if (test==0) Benchmark(mesh);
            }
            var smooth=new Triangles();
            smooth.Round(96,48,1.7);
            var curved=smooth.Encode();
            var fast=Fit(curved,"Fast").Single();
            var balanced=Fit(curved).Single();
            var accurate=Fit(curved,"Accurate").Single();
            Check(fast.Type=="Box" && balanced.Type=="ConvexHull" && accurate.Type=="ConvexHull" &&
                fast.Approximate && balanced.Approximate && accurate.Approximate &&
                accurate.Hull.Length>balanced.Hull.Length && accurate.Hull.Length<=192,"bounded mode-specific convex hulls");
            Benchmark(curved);
            try {
                CollisionGenerator.Generate(MeshNode(curved),curved,"Accurate",new CancellationToken(true));
                throw new Exception("cancel ignored");
            } catch (OperationCanceledException) { }
            var line=CadMesh.Encode(new[]{new Point3D(),new Point3D(0,.1,0),new Point3D(0,.2,0)},new[]{0,1,2},0,none);
            try { Fit(line); throw new Exception("degenerate mesh accepted"); }
            catch (InvalidDataException) { }
            var invalid=RobotNode.Create("Box","invalid","owner");
            invalid.Size[0]=double.NaN;
            try { CollisionGenerator.Generate(invalid,null,"Balanced",none); throw new Exception("invalid size accepted"); }
            catch (InvalidDataException) { }
            Console.WriteLine("PASS collision primitives, CAD islands, U and hollow rim gaps, tilted hulls, bounded modes, cancellation and degenerate input");
        }
    }
}
