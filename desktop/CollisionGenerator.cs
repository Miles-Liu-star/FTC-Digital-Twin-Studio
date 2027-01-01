using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Media.Media3D;

namespace Studio
{
    // Fit in *node-local* millimetres. The same mesh can be instanced under
    // different transforms, so none of the hierarchy belongs in this pass.
    internal sealed class CollisionGenerator
    {
        sealed class Settings
        {
            internal readonly int Depth;
            internal readonly double Notch;
            internal readonly Vector3D[] Directions;
            internal Settings(int depth,double notch,int samples)
            {
                Depth=depth;
                Notch=notch;
                var directions=new List<Vector3D>();
                for (int x=-1;x<=1;x++) for (int y=-1;y<=1;y++) for (int z=-1;z<=1;z++) {
                    int terms=x*x+y*y+z*z;
                    if (terms!=0 && (samples>=26 || terms!=2)) directions.Add(new Vector3D(x,y,z));
                }
                // Additional approximately uniform support directions on a sphere.
                int extra=samples-directions.Count;
                for (int i=0;i<extra;i++) {
                    double z=(2.0*i+1)/extra-1, r=Math.Sqrt(1-z*z), a=i*Math.PI*(3-Math.Sqrt(5));
                    directions.Add(new Vector3D(r*Math.Cos(a),r*Math.Sin(a),z));
                }
                Directions=directions.ToArray();
            }
        }

        static readonly Settings fast=new Settings(2,.09,14), balanced=new Settings(3,.04,26),
            accurate=new Settings(5,.015,64);
        const double SheetThickness=1; // Open sheets have no physical thickness in the CAD.
        const double FlatNotch=.002, AlignedCosine=.999999, CurvedCutWeight=4;
        const double RadialError=.025, RelativeTolerance=1e-7;
        const int MaxCutPoints=512*1024, MaxSheetTriangles=32768;

        static Settings Options(string mode)
        {
            switch (mode) {
                case "Fast": return fast;
                case "Balanced": return balanced;
                case "Accurate": return accurate;
                default: throw new InvalidDataException(Ui.Pick("未知碰撞生成模式","Unknown collision generation mode"));
            }
        }

        internal static string Parameters(string mode)
        {
            var settings=Options(mode);
            return String.Format(CultureInfo.InvariantCulture,"fit1/depth={0}/notch={1}/samples={2}/sheet={3}",
                settings.Depth,settings.Notch,settings.Directions.Length,SheetThickness);
        }

        readonly string nodeId;
        readonly CancellationToken token;
        readonly Settings settings;
        readonly List<Collider> result=new List<Collider>();
        readonly List<Vector3D> points=new List<Vector3D>();
        int cutLimit;

        CollisionGenerator(string id,string mode,CancellationToken cancel)
        {
            nodeId=id;
            token=cancel;
            settings=Options(mode);
        }

        internal static List<Collider> Generate(RobotNode node,CadMesh mesh,string mode,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            node.Validate();
            var fit=new CollisionGenerator(node.Id,mode,token);
            if (node.Kind=="Mecanum") {
                var wheel=fit.Add("Cylinder",new Vector3D(),true);
                wheel.Size=new[]{node.Wheel.Radius,1,node.Wheel.Width};
                wheel.Rotation[0]=-90;
            } else if (node.Kind=="Mesh") {
                RobotModel.Require(mesh!=null && mesh.Key==node.Asset,Ui.Pick("节点缺少对应网格","Missing mesh for node"));
                foreach (var part in fit.Components(mesh)) fit.Fit(part,0);
            } else {
                RobotModel.Require(node.Kind=="Box" || node.Kind=="Sphere" || node.Kind=="Cylinder",
                    Ui.Pick("请选择有几何体的节点","Select a node with geometry"));
                var body=fit.Add(node.Kind,new Vector3D(),false);
                body.Size=node.Kind=="Box" ? node.Size.ToArray() :
                    new[]{node.Size[0]/2,1,node.Kind=="Cylinder" ? node.Size[2] : 1};
            }
            token.ThrowIfCancellationRequested();
            foreach (var body in fit.result) body.Validate();
            return fit.result;
        }

        Collider Add(string type,Vector3D center,bool approximate)
        {
            CheckCount(result.Count);
            var body=Collider.Create(nodeId,type,type+" "+(result.Count+1));
            body.Position=new[]{center.X,center.Y,center.Z};
            body.Approximate=approximate;
            result.Add(body);
            return body;
        }

        static void CheckCount(int count)
        {
            RobotModel.Require(count<CollisionModel.MaxBodies,Ui.Pick("零件过多，请分组简化网格或手动添加碰撞体",
                "Too many parts. Simplify the mesh or add colliders manually."));
        }

        static int Root(List<int> parent,int i)
        {
            while (parent[i]>=0) {
                if (parent[parent[i]]>=0) parent[i]=parent[parent[i]];
                i=parent[i];
            }
            return i;
        }

        static void Join(List<int> parent,int i,int j)
        {
            i=Root(parent,i); j=Root(parent,j);
            if (i==j) return;
            if (parent[i]>parent[j]) { int swap=i; i=j; j=swap; }
            parent[i]+=parent[j];
            parent[j]=i;
        }

        // WPF's XOR hash collapses all (x,x,0) points into a single bucket.
        sealed class PositionComparer : IEqualityComparer<Vector3D>
        {
            public bool Equals(Vector3D a,Vector3D b) { return a==b; }
            public int GetHashCode(Vector3D p)
            {
                return unchecked((p.X.GetHashCode()*397+p.Y.GetHashCode())*397+p.Z.GetHashCode());
            }
        }

        // Weld equal positions rather than WPF indices: STL repeats every
        // vertex and the renderer can split one part over multiple batches.
        ICollection<List<int>> Components(CadMesh mesh)
        {
            var weld=new Dictionary<Vector3D,int>(new PositionComparer());
            var parent=new List<int>();
            var indices=new List<int>();
            foreach (var batch in mesh.Batches) {
                var positions=batch.Positions;
                var map=new int[positions.Count];
                for (int i=0;i<map.Length;i++) {
                    if ((i&1023)==0) token.ThrowIfCancellationRequested();
                    var p=(Vector3D)positions[i]*1000;
                    if (!weld.TryGetValue(p,out map[i])) {
                        map[i]=points.Count;
                        weld.Add(p,points.Count);
                        parent.Add(-1);
                        points.Add(p);
                    }
                }
                var faces=batch.TriangleIndices;
                for (int i=0;i<faces.Count;i+=3) {
                    if ((i&1023)==0) token.ThrowIfCancellationRequested();
                    int a=map[faces[i]], b=map[faces[i+1]], c=map[faces[i+2]];
                    if (Vector3D.CrossProduct(points[b]-points[a],points[c]-points[a]).LengthSquared<=1e-20) continue;
                    Join(parent,a,b); Join(parent,a,c);
                    indices.Add(a); indices.Add(b); indices.Add(c);
                }
            }
            RobotModel.Require(indices.Count>0,Ui.Pick("网格没有有效三角面","No usable mesh triangles"));
            var groups=new Dictionary<int,List<int>>();
            for (int i=0;i<indices.Count;i+=3) {
                if ((i&1023)==0) token.ThrowIfCancellationRequested();
                int root=Root(parent,indices[i]);
                List<int> part;
                if (!groups.TryGetValue(root,out part)) {
                    CheckCount(groups.Count);
                    groups.Add(root,part=new List<int>());
                }
                part.Add(indices[i]); part.Add(indices[i+1]); part.Add(indices[i+2]);
            }
            cutLimit=points.Count+MaxCutPoints;
            return groups.Values;
        }

        static double Coord(Vector3D v,int axis) { return axis==0 ? v.X : axis==1 ? v.Y : v.Z; }
        static int Major(Vector3D v)
        {
            return Math.Abs(v.X)>Math.Abs(v.Y) ? (Math.Abs(v.X)>Math.Abs(v.Z) ? 0 : 2) :
                (Math.Abs(v.Y)>Math.Abs(v.Z) ? 1 : 2);
        }

        void Fit(List<int> faces,int depth,bool sheet=false)
        {
            token.ThrowIfCancellationRequested();
            var unique=new HashSet<int>();
            var vertices=new List<Vector3D>();
            var bounds=Rect3D.Empty;
            for (int i=0;i<faces.Count;i++) {
                if ((i&4095)==0) token.ThrowIfCancellationRequested();
                if (!unique.Add(faces[i])) continue;
                var p=points[faces[i]];
                vertices.Add(p);
                bounds.Union((Point3D)p);
            }
            var size=new Vector3D(bounds.SizeX,bounds.SizeY,bounds.SizeZ);
            var center=(Vector3D)bounds.Location+size/2;
            double eps=Math.Max(RelativeTolerance,size.Length*RelativeTolerance);
            if (Primitive(faces,vertices,center,size,eps,depth)) {
                if (sheet) result.Last().Approximate=true;
                return;
            }
            var samples=Support(vertices,center,size);
            Vector3D normal;
            bool solid=HasVolume(samples,eps,out normal);
            if (!solid && depth==0 && !sheet && faces.Count<=3*MaxSheetTriangles && normal.LengthSquared>.5 &&
                vertices.All(p=>Math.Abs(Vector3D.DotProduct(normal,p-samples[0]))<=eps)) {
                Fit(Thicken(faces,normal),depth,true);
                return;
            }
            if (depth<settings.Depth && Split(faces,samples,center,size,depth,eps)) return;
            // A box on every quadrant of a split ring would fill the bore.
            // Even Fast keeps a small hull on an irregular cut fragment.
            if ((settings!=fast || depth>0) && solid) {
                var body=Add("ConvexHull",center,true);
                body.Hull=samples.SelectMany(p=>new[]{p.X-center.X,p.Y-center.Y,p.Z-center.Z}).ToArray();
            } else {
                var body=Add("Box",center,true);
                body.Size=new[]{size.X,size.Y,size.Z}.Select(d=>d>eps ? d : SheetThickness).ToArray();
            }
        }

        // Give a planar CAD sheet a symmetric thickness. Extrude boundary
        // edges only, so a triangulation diagonal never becomes a wall.
        List<int> Thicken(List<int> faces,Vector3D normal)
        {
            var sheet=new List<int>();
            var layers=new Dictionary<int,int>();
            var edges=new HashSet<long>();
            for (int i=0;i<faces.Count;i++) {
                if ((i&1023)==0) token.ThrowIfCancellationRequested();
                int a=faces[i], b=faces[i%3==2 ? i-2 : i+1];
                long key=((long)Math.Min(a,b)<<32)|((uint)Math.Max(a,b));
                if (!edges.Add(key)) edges.Remove(key);
                if (!layers.ContainsKey(a)) {
                    CheckCutBudget();
                    layers.Add(a,points.Count);
                    points.Add(points[a]-normal*(SheetThickness/2));
                    points.Add(points[a]+normal*(SheetThickness/2));
                }
                sheet.Add(layers[a]);
            }
            for (int i=0;i<faces.Count;i++) sheet.Add(sheet[i]+1);
            foreach (long key in edges) {
                int a=layers[(int)(key>>32)], b=layers[(int)key];
                sheet.AddRange(new[]{a,b,b+1,a,b+1,a+1});
            }
            return sheet;
        }

        bool Primitive(List<int> faces,List<Vector3D> vertices,Vector3D center,Vector3D size,double eps,int depth)
        {
            if (Math.Min(size.X,Math.Min(size.Y,size.Z))<=eps) return false;
            // Eight corners are insufficient: a frame has those corners too.
            // Require EVERY triangle to lie on an exterior box plane.
            int planes=0;
            for (int i=0;i<faces.Count;i+=3) {
                if ((i&4095)==0) token.ThrowIfCancellationRequested();
                var a=points[faces[i]]-center;
                var b=points[faces[i+1]]-center;
                var c=points[faces[i+2]]-center;
                int axis=Major(Vector3D.CrossProduct(b-a,c-a));
                double d=Coord(a,axis);
                if (Math.Abs(Math.Abs(d)-Coord(size,axis)/2)>eps || Math.Abs(Coord(b,axis)-d)>eps ||
                    Math.Abs(Coord(c,axis)-d)>eps) { planes=0; break; }
                planes|=1<<(2*axis+(d>0 ? 1 : 0));
            }
            if (planes==63 || (depth>0 && planes!=0)) {
                Add("Box",center,depth>0).Size=new[]{size.X,size.Y,size.Z};
                return true;
            }
            if (depth!=0 || vertices.Count<12) return false;
            double radius=size.X/2;
            if (Math.Abs(size.Y-size.X)<radius*.03 && Math.Abs(size.Z-size.X)<radius*.03 &&
                vertices.All(p=>Math.Abs((p-center).Length-radius)<radius*.02)) {
                Add("Sphere",center,true).Size=new[]{radius,1d,1};
                return true;
            }
            for (int axis=0;axis<3;axis++) {
                int u=(axis+1)%3, v=(axis+2)%3;
                radius=(Coord(size,u)+Coord(size,v))/4;
                if (Math.Abs(Coord(size,u)-Coord(size,v))>radius*.04) continue;
                int top=0,bottom=0;
                bool ok=true;
                double outerSquared=0;
                for (int i=0;i<vertices.Count;i++) {
                    if ((i&4095)==0) token.ThrowIfCancellationRequested();
                    var p=vertices[i]-center;
                    double x=Coord(p,u), y=Coord(p,v), z=Coord(p,axis);
                    double radialSquared=x*x+y*y;
                    outerSquared=Math.Max(outerSquared,radialSquared);
                    bool rim=Math.Abs(Math.Sqrt(radialSquared)-radius)<=radius*RadialError;
                    bool cap=Math.Abs(Math.Abs(z)-Coord(size,axis)/2)<=eps;
                    if (!rim && !cap) { ok=false; break; }
                    if (rim && cap) {
                        int sector=1<<((int)Math.Round(4*Math.Atan2(y,x)/Math.PI)&7);
                        if (z>0) top|=sector; else bottom|=sector;
                    }
                }
                if (!ok || top!=255 || bottom!=255) continue;
                // A hollow rim has the same end coordinates as a solid wheel.
                // An interior wall must reach the decomposition pass.
                for (int i=0;i<faces.Count && ok;i+=3) {
                    if ((i&4095)==0) token.ThrowIfCancellationRequested();
                    var a=points[faces[i]];
                    if (Math.Abs(Coord(a-points[faces[i+1]],axis))<=eps &&
                        Math.Abs(Coord(a-points[faces[i+2]],axis))<=eps) continue;
                    for (int j=0;j<3;j++) {
                        var p=points[faces[i+j]]-center;
                        double x=Coord(p,u),y=Coord(p,v);
                        if (x*x+y*y<outerSquared*(1-10*RelativeTolerance)) ok=false;
                    }
                }
                if (!ok) continue;
                var body=Add("Cylinder",center,true);
                body.Size=new[]{radius,1d,Coord(size,axis)};
                if (axis==0) body.Rotation[1]=90;
                if (axis==1) body.Rotation[0]=-90;
                return true;
            }
            return false;
        }

        // A bounded inner approximation of the convex hull. Normalizing axes
        // before sampling keeps the thin end of a long link represented.
        List<Vector3D> Support(List<Vector3D> vertices,Vector3D center,Vector3D size)
        {
            if (vertices.Count<=settings.Directions.Length) return vertices.Distinct(new PositionComparer()).ToList();
            var samples=new List<Vector3D>();
            foreach (var d in settings.Directions) {
                var direction=new Vector3D(d.X/Math.Max(size.X,1e-9),d.Y/Math.Max(size.Y,1e-9),d.Z/Math.Max(size.Z,1e-9));
                double best=double.NegativeInfinity;
                var extreme=new Vector3D();
                for (int i=0;i<vertices.Count;i++) {
                    if ((i&8191)==0) token.ThrowIfCancellationRequested();
                    double support=Vector3D.DotProduct(direction,vertices[i]-center);
                    if (support>best) { best=support; extreme=vertices[i]; }
                }
                if (!samples.Contains(extreme)) samples.Add(extreme);
            }
            return samples;
        }

        static bool HasVolume(List<Vector3D> points,double eps,out Vector3D normal)
        {
            normal=new Vector3D();
            if (points.Count<3) return false;
            var a=points[0];
            var line=points.OrderByDescending(p=>(p-a).LengthSquared).First()-a;
            normal=points.Select(p=>Vector3D.CrossProduct(line,p-a)).OrderByDescending(v=>v.LengthSquared).First();
            if (normal.Length<=eps*line.Length) return false;
            normal.Normalize();
            foreach (var p in points) if (Math.Abs(Vector3D.DotProduct(normal,p-a))>eps) return true;
            return false;
        }

        // A convex surface has support samples on only one side of each face.
        // Split across the most significant internal face, ignoring winding.
        bool Split(List<int> faces,List<Vector3D> samples,Vector3D center,Vector3D size,int depth,double eps)
        {
            int axis=-1;
            double plane=0, best=0;
            for (int i=0;i<faces.Count;i+=3) {
                if ((i&1023)==0) token.ThrowIfCancellationRequested();
                var a=points[faces[i]];
                var b=points[faces[i+1]];
                var c=points[faces[i+2]];
                var normal=Vector3D.CrossProduct(b-a,c-a);
                int k=Major(normal);
                bool aligned=Math.Abs(Coord(normal,k))>=normal.Length*AlignedCosine;
                if (!aligned) k=Major(new Vector3D(normal.X*size.X,normal.Y*size.Y,normal.Z*size.Z));
                // Follow thin axis-aligned rails exactly. For an inclined or
                // curved wall, a tangential cut would leave most of the void
                // in one piece. Bisect along the largest projected span.
                double cut=Coord(aligned ? (a+b+c)/3 : center,k);
                double notch=aligned ? FlatNotch : settings.Notch;
                if (Math.Abs(cut-Coord(center,k))>=Coord(size,k)*(.5-notch)) continue;
                double low=0,high=0;
                foreach (var p in samples) {
                    double d=Vector3D.DotProduct(normal,p-a);
                    low=Math.Min(low,d);
                    high=Math.Max(high,d);
                }
                double score=Math.Min(-low,high);
                if (score<=(high-low)*notch || score<=eps*normal.Length) continue;
                if (!aligned) score*=CurvedCutWeight*Coord(size,k)/size.Length;
                if (score>best) {
                    best=score;
                    axis=k; plane=cut;
                }
            }
            if (axis<0) return false;
            // Coplanar triangles are the cut surface. Keeping them on both
            // sides would stretch the smaller piece back across the opening.
            var left=new List<int>();
            var right=new List<int>();
            var polygon=new int[4];
            for (int i=0;i<faces.Count;i+=3) {
                if ((i&1023)==0) token.ThrowIfCancellationRequested();
                Clip(faces,i,axis,plane,1,eps,polygon,left);
                Clip(faces,i,axis,plane,-1,eps,polygon,right);
            }
            if (left.Count==0 || right.Count==0) return false;
            Fit(left,depth+1);
            Fit(right,depth+1);
            return true;
        }

        void CheckCutBudget()
        {
            if (points.Count>=cutLimit)
                throw new InvalidDataException(Ui.Pick("网格裁切超出预算，请简化网格","Mesh clipping budget exceeded. Simplify the mesh."));
        }

        void Clip(List<int> faces,int start,int axis,double plane,int sign,double eps,int[] polygon,List<int> output)
        {
            int count=0;
            bool inside=false;
            for (int i=0;i<3;i++) {
                int a=faces[start+i],b=faces[start+(i+1)%3];
                double da=sign*(Coord(points[a],axis)-plane),db=sign*(Coord(points[b],axis)-plane);
                if (da< -eps) inside=true;
                if (da<=eps) polygon[count++]=a;
                if ((da< -eps && db>eps) || (da>eps && db< -eps)) {
                    CheckCutBudget();
                    polygon[count++]=points.Count;
                    points.Add(points[a]+(points[b]-points[a])*(da/(da-db)));
                }
            }
            if (!inside) return;
            for (int j=1;j<count-1;j++) {
                output.Add(polygon[0]); output.Add(polygon[j]); output.Add(polygon[j+1]);
            }
        }
    }
}
