using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace Studio
{
    internal sealed class ComponentSpec
    {
        public string Key=null,Source=null,Accuracy=null,Confidence=null,Material=null,Role=null;
        public double Mass=0;
        public double[] Inertia;
        internal ComponentSpec Copy() {
            var copy=(ComponentSpec)MemberwiseClone();
            copy.Inertia=Inertia.ToArray();
            return copy;
        }
    }

    internal static class DefaultRobotTemplate
    {
        static readonly Lazy<RobotModel> factory=new Lazy<RobotModel>(Read);
        static RobotModel Read()
        {
            using (var stream=typeof(DefaultRobotTemplate).Assembly.GetManifestResourceStream("BioBuzz.gz"))
            using (var r=new BinaryReader(new GZipStream(stream,CompressionMode.Decompress))) {
                var model=new JavaScriptSerializer().Deserialize<RobotModel>(Encoding.UTF8.GetString(r.ReadBytes(r.ReadInt32())));
                model.ModelId=ModelEntry.DefaultId;
                int count=r.ReadInt32();
                for (int i=0;i<count;i++) {
                    var mesh=CadMesh.Decode(r.ReadBytes(r.ReadInt32()),null,0,CancellationToken.None);
                    model.Assets.Add(mesh.Key,mesh);
                }
                foreach (var n in model.Nodes.Where(x=>x.Kind=="Mecanum")) {
                    n.Wheel=new MecanumSpec();
                    n.Wheel.Set(n,n.Position[0]*n.Position[1]>0 ? WheelCad.Left : WheelCad.Right);
                    RobotModel.Require(MecanumInstall.Correct(model,n),"Invalid BioBuzz wheel");
                }
                model.Validate();
                CollisionScene.ValidateGeometry(model,CancellationToken.None);
                return model;
            }
        }

        internal static RobotModel Geometry() { return Create(CancellationToken.None); }

        internal static RobotModel Create(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var m=factory.Value.Copy();
            m.DisplayName=Ui.Pick("默认机器人","Default Robot");
            return m;
        }
    }
}
