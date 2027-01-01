using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace Studio
{
    internal sealed class RollerLine
    {
        public double[] Center { get; set; }
        public double[] Axis { get; set; }
    }

    internal sealed class WheelCad
    {
        public string Variant { get; set; }
        public string Source { get; set; }
        public string Assembly { get; set; }
        public double Radius { get; set; }
        public double Width { get; set; }
        public double Angle { get; set; }
        public int Count { get; set; }
        public int Triangles { get; set; }
        public double[] TopAxis { get; set; }
        public RollerLine[] Axles { get; set; }
        internal readonly MeshGeometry3D[] Mesh = new MeshGeometry3D[3];
        internal const string Left="3606-0000-0096", Right="3606-0100-0096";
        static readonly Lazy<WheelCad> left=new Lazy<WheelCad>(()=>Read(Left));
        static readonly Lazy<WheelCad> right=new Lazy<WheelCad>(()=>Read(Right));

        internal static WheelCad Get(string id)
        {
            if (id==Left) return left.Value;
            if (id==Right) return right.Value;
            throw new InvalidDataException("Unknown mecanum CAD "+id);
        }

        static WheelCad Read(string id)
        {
            using (var file=typeof(WheelCad).Assembly.GetManifestResourceStream(id+".gz"))
            using (var r=new BinaryReader(new GZipStream(file,CompressionMode.Decompress))) {
                int length=r.ReadInt32(), count=r.ReadInt32();
                var cad=new JavaScriptSerializer().Deserialize<WheelCad>(Encoding.UTF8.GetString(r.ReadBytes(length)));
                RobotModel.Require(cad.Variant==id && cad.Count==cad.Axles.Length && cad.Count>0 &&
                    cad.TopAxis[0]>0 && (id==Left ? cad.TopAxis[1]>0 : cad.TopAxis[1]<0),"CAD slant mismatch");
                var points=new Point3DCollection(count);
                for (int i=0;i<count;i++) points.Add(new Point3D(r.ReadSingle(),r.ReadSingle(),r.ReadSingle()));
                points.Freeze();
                int total=0;
                for (int k=0;k<3;k++) {
                    int n=r.ReadInt32();
                    var indices=new Int32Collection(n);
                    for (int i=0;i<n;i++) indices.Add(r.ReadInt32());
                    var mesh=new MeshGeometry3D { Positions=points, TriangleIndices=indices };
                    mesh.Freeze();
                    cad.Mesh[k]=mesh;
                    total+=n;
                }
                RobotModel.Require(total==cad.Triangles*3,"Incomplete wheel mesh");
                return cad;
            }
        }

        internal void Draw(Model3DGroup group,Material rubber,bool selected)
        {
            var colors=new[]{Color.FromRgb(149,167,186),Color.FromRgb(246,175,42)};
            for (int i=0;i<Mesh.Length;i++) {
                var m=i==2 || selected ? rubber : new DiffuseMaterial(new SolidColorBrush(colors[i]));
                group.Children.Add(new GeometryModel3D(Mesh[i],m) { BackMaterial=m });
            }
        }

        internal static Vector3D Vector(double[] v) { return new Vector3D(v[0],v[1],v[2]); }

        // Use the uppermost measured axle, including the user's mounting rotation.
        internal static Vector3D Upper(RobotNode node,Matrix3D world)
        {
            var line=node.Wheel.Cad.Axles.OrderByDescending(a=>world.Transform(Vector(a.Center)).Z).First();
            return world.Transform(Vector(line.Axis));
        }
    }

    // The owning node holds the persistent ID and local transform. SI except CAD dimensions (mm).
    internal sealed class MecanumSpec
    {
        public int Version=1, Direction=1;
        public string Variant, Source, Assembly;
        public double Radius, Width, Angle;
        public int Count;
        public double[] TopAxis;
        // goBILDA 3213-3606-0002 specification, 207 g per wheel. Iyy is estimated as m*r²/2.
        public double Mass=.207, Inertia=.000238464, Grip=.85, Free=.035, Resistance=.012;
        internal WheelCad Cad { get { return WheelCad.Get(Variant); } }
        internal MecanumSpec Copy()
        {
            var copy=(MecanumSpec)MemberwiseClone();
            copy.TopAxis=TopAxis.ToArray();
            return copy;
        }
        internal void Set(RobotNode n,string id)
        {
            Variant=id;
            var cad=Cad;
            Source=cad.Source; Assembly=cad.Assembly;
            Radius=cad.Radius; Width=cad.Width; Count=cad.Count; Angle=cad.Angle;
            TopAxis=cad.TopAxis.ToArray();
            n.Size=new[]{2*Radius,Width,2*Radius};
        }
        internal void Validate()
        {
            var c=Cad;
            RobotModel.Require(Version==1 && Source==c.Source && Assembly==c.Assembly && Radius==c.Radius &&
                Width==c.Width && Count==c.Count && Math.Abs(Angle-c.Angle)<1e-6 && TopAxis.SequenceEqual(c.TopAxis) &&
                (Direction==1 || Direction==-1) && Mass>0 && Mass<=20 && Inertia>0 && Inertia<=1 &&
                Grip>=Free && Free>=0 && Grip<=5 && Resistance>=0 && Resistance<=1,"Invalid mecanum specification");
        }
    }

    internal sealed class ChassisPhysics
    {
        public int Version=1;
        public double Mass=8;
        public double[] Center=new double[3], Inertia=new double[3];
        internal ChassisPhysics Copy()
        {
            return new ChassisPhysics { Version=Version,Mass=Mass,Center=Center.ToArray(),Inertia=Inertia.ToArray() };
        }
        internal void Validate()
        {
            RobotModel.Require(Version==1 && Mass>=.1 && Mass<=100 && Center.Length==3 && Center.All(x=>Math.Abs(x)<1000)
                && Inertia.Length==3 && (Inertia.All(x=>x==0) || Inertia.All(x=>x>0 && x<100) &&
                Inertia.Max()*2<=Inertia.Sum()),"Invalid mass, center or principal inertia");
        }
    }

    internal static class MecanumInstall
    {
        internal static bool Correct(RobotModel m,RobotNode n)
        {
            var world=m.World(n.Id);
            var axis=WheelCad.Upper(n,world);
            var axle=world.Transform(new Vector3D(0,1,0));
            return Math.Abs(Math.Abs(axle.Y)-1)<1e-6 && Math.Abs(axle.X)+Math.Abs(axle.Z)<1e-6 &&
                axis.X*axis.Y*world.OffsetX*world.OffsetY>0;
        }

        internal static void Upgrade(RobotModel m)
        {
            if (m.ModelId!=ModelEntry.DefaultId || m.Nodes.Any(n=>n.Wheel!=null)) return;
            var body=m.Nodes.FirstOrDefault(n=>n.Kind=="Box" && n.Size.SequenceEqual(new[]{370d,310,120}) &&
                n.Position.SequenceEqual(new[]{0d,0,96}));
            if (body==null) return;
            var wheels=m.Nodes.Where(n=>n.Kind=="Box" && (n.Parent==body.Id || n.Parent==m.Root.Id) &&
                n.Size.SequenceEqual(new[]{134d,66,144}) && Math.Abs(n.Position[0])==120 &&
                Math.Abs(n.Position[1])==180 && n.Rotation.All(r=>r==0) && n.Scale.All(s=>s==1)).ToList();
            if (wheels.Count!=4 || wheels.Select(n=>new { X=n.Position[0], Y=n.Position[1] }).Distinct().Count()!=4) return;
            body.Physics=new ChassisPhysics();
            foreach (var n in wheels) {
                var p=n.Position;
                n.Kind="Mecanum";
                n.Wheel=new MecanumSpec();
                n.Wheel.Set(n,p[0]*p[1]>0 ? WheelCad.Left : WheelCad.Right);
                n.Rotation[2]=p[1]<0 ? 180 : 0;
                p[2]=n.Wheel.Radius-(n.Parent==body.Id ? body.Position[2] : 0);
                if (new[]{"左前轮块","左后轮块","右前轮块","右后轮块"}.Contains(n.Name)) n.Name=n.Name.Substring(0,n.Name.Length-1);
                else if (new[]{"Front left block","Front right block","Rear left block","Rear right block"}.Contains(n.Name)) n.Name=n.Name.Replace(" block"," wheel");
                RobotModel.Require(Correct(m,n),"Invalid mecanum installation "+n.Id);
                if (m.Drivetrain!=null) foreach (var slot in m.Drivetrain.Wheels.Where(w=>w.NodeId==n.Id))
                    slot.RadiusMm=n.Wheel.Radius;
                foreach (var c in m.Collisions.Bodies.Where(c=>c.NodeId==n.Id && c.Method=="Auto" && !c.Edited)) {
                    var proxy=CollisionGenerator.Generate(n,null,"Balanced",CancellationToken.None).Single();
                    c.Type=proxy.Type; c.Size=proxy.Size; c.Rotation=proxy.Rotation; c.Name=proxy.Name;
                    c.Approximate=true; c.Source=CollisionModel.Source(m,n.Id);
                }
            }
        }
    }
}
