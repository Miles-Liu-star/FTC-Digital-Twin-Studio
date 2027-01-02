using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using System.Windows.Media.Media3D;

namespace Studio
{
    // Versioned separately from both the read-only field assets and robot manifests.
    // Object keys are CAD assembly node IDs within this source revision.
    internal sealed class FieldLayout
    {
        public int version { get; set; }
        public string field { get; set; }
        public Dictionary<string,double[]> objectsMm { get; set; }
        public Dictionary<string,SensorView.Pose> starts { get; set; }

        internal static FieldLayout Empty()
        {
            return new FieldLayout { version=2, field=FieldAsset.Source,
                objectsMm=new Dictionary<string,double[]>(), starts=new Dictionary<string,SensorView.Pose>() };
        }

        static bool Finite(double v) { return !Double.IsNaN(v) && !Double.IsInfinity(v); }

        internal static FieldLayout Read(string path)
        {
            if (!File.Exists(path)) return Empty();
            if (new FileInfo(path).Length>2097152) throw new InvalidDataException("Field layout too large");
            var data=new JavaScriptSerializer().Deserialize<FieldLayout>(File.ReadAllText(path));
            if (data==null || (data.version!=1 && data.version!=2) || data.field!=FieldAsset.Source || data.starts==null ||
                data.objectsMm==null || data.objectsMm.Count>56 || (data.version==1 && data.objectsMm.Count!=56) ||
                data.objectsMm.Values.Any(a=>a==null || a.Length!=3 || !a.All(Finite)) ||
                data.starts.Values.Any(p=>p==null || !Finite(p.xMm+p.yMm+p.headingRad)))
                throw new InvalidDataException("Invalid BIOBUZZ layout");
            return data;
        }

        // v1 always serialized all 56 balls, even on a pose-only save. Compare
        // each entry with the old generated value, never with its neighbors.
        // Migration stays in memory until the user explicitly saves.
        internal void Bind(IEnumerable<FieldBall> balls)
        {
            var byId=balls.ToDictionary(b=>b.Key);
            if (objectsMm.Keys.Any(k=>!byId.ContainsKey(k)))
                throw new InvalidDataException(Ui.Pick("场地对象 ID 不匹配","Field object ID mismatch"));
            if (version!=1) return;
            foreach (var b in byId.Values) {
                var a=objectsMm[b.Key];
                var p=new Point3D(a[0],a[1],a[2]);
                if (p==b.Original || (p-LegacyPosition(b)).Length<1e-8) objectsMm.Remove(b.Key);
            }
            version=2;
        }

        // Recognize only the obsolete v1 snapshot. This formula is never used
        // to place a visual, reset a ball, or write a new layout.
        static Point3D LegacyPosition(FieldBall ball)
        {
            var p=ball.Original;
            double radius=ball.Radius;
            int sx=Math.Sign(p.X), sy=Math.Sign(p.Y);
            if (radius>40) {
                if (p.Z>1000) return new Point3D(p.X*1.008,p.Y,p.Z);
                return new Point3D(sx*(Math.Abs(p.X)>1900 ? 1600 : 1690),p.Y*1.08,radius);
            }
            if (Math.Abs(p.X)>1800) return new Point3D(1690*sx,p.Y*1.045,radius);
            if (Math.Abs(p.Y)>1750) return new Point3D(p.X-14*sx,1745*sy,radius);
            double row=480+78*Math.Round((p.Z-35.56)/73.406);
            return Math.Abs(p.X)>1500 ? new Point3D(1510*sx,row*sy,radius)
                : new Point3D(row*sx,1510*sy,radius);
        }

        internal SensorView.Pose Start(string id)
        {
            SensorView.Pose value;
            return starts.TryGetValue(id,out value) ? value : new SensorView.Pose();
        }

        internal FieldLayout Save(string path,string id,SensorView.Pose start,IEnumerable<FieldBall> balls)
        {
            var next=Empty();
            next.starts=new Dictionary<string,SensorView.Pose>(starts);
            next.starts[id]=start;
            foreach (var b in balls) if (b.Center!=b.Original)
                next.objectsMm.Add(b.Key,new[]{b.Center.X,b.Center.Y,b.Center.Z});
            ProfileStore.Write(path,new JavaScriptSerializer().Serialize(next),true);
            return next;
        }
    }

    internal sealed class FieldBall
    {
        readonly FieldAsset.Piece piece;
        readonly TranslateTransform3D transform=new TranslateTransform3D();
        internal readonly ModelVisual3D Visual;
        internal string Key { get { return "node-"+piece.Id; } }
        internal double Radius { get { return piece.Radius; } }
        internal Point3D Original { get { return piece.Center; } }
        internal Point3D Center { get; private set; }
        internal FieldBall(FieldAsset.Piece asset)
        {
            piece=asset;
            Visual=new ModelVisual3D { Content=piece.Mesh,Transform=transform };
            Move(Original);
        }
        // Runtime transforms never change the saved/editor center.
        internal void Display(PieceInfo sample)
        {
            if (sample==null) { Visual.Transform=transform; return; }
            var m=Matrix3D.Identity;
            m.Translate(-(Vector3D)Original/1000);
            m.Rotate(sample.Rotation);
            m.Translate(sample.Position);
            Visual.Transform=new MatrixTransform3D(m);
        }
        internal void Move(Point3D p)
        {
            Visual.Transform=transform;
            Center=p;
            var d=(p-piece.Center)/1000;
            transform.OffsetX=d.X; transform.OffsetY=d.Y; transform.OffsetZ=d.Z;
        }
        // Carry immutable CAD provenance separately from the editable center.
        internal double[] Body()
        {
            return new[]{Center.X,Center.Y,Center.Z,Radius,Original.X,Original.Y,Original.Z,
                piece.RailOuterX,piece.RailTop};
        }
    }
}
