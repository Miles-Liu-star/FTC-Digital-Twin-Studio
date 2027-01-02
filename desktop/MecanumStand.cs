using System;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using System.Windows.Media.Media3D;

namespace Studio
{
    // One SI assembly description shared by Playground and the official Java session.
    internal sealed class MecanumStand
    {
        internal RobotNode Body;
        internal RobotNode[] Wheels;
        internal string Json;
        internal static RobotModelStore Library()
        {
            return new ProfileStore(null,false,Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,@"..\config"))).Models;
        }

        static object V(Vector3D v) { return new { v.X,v.Y,v.Z }; }

        internal static MecanumStand Build(RobotModel model,bool single,double lift,double spin)
        {
            var up=new Vector3D(0,0,1);
            var body=model.Nodes.Single(n=>n.Physics!=null);
            var slots=model.Nodes.Where(n=>n.Kind=="Mecanum").OrderByDescending(n=>Math.Sign(model.World(n.Id).OffsetY))
                .ThenByDescending(n=>model.World(n.Id).OffsetX).ToArray();
            RobotModel.Require(slots.Length==4 && slots.Select((n,i)=>MecanumInstall.Correct(model,n) &&
                Math.Sign(model.World(n.Id).OffsetY)==(i<2 ? 1 : -1) &&
                Math.Sign(model.World(n.Id).OffsetX)==(i%2==0 ? 1 : -1)).All(ok=>ok),
                "安装错误 · 请检查四轮型号及轮轴，俯视滚子须呈 X");
            var local=model.World(body.Id);
            var center=local.Transform(new Point3D());
            local.OffsetX=local.OffsetY=local.OffsetZ=0;
            RobotModel.Require(local.IsIdentity && slots.All(n=>n.Scale.All(s=>s==1)),
                "台架仅支持原始车身方向及 1:1 轮组");
            var phys=body.Physics;
            var position=(Vector3D)center+up*(lift/1000);
            if (single) {
                slots=slots.Take(1).ToArray();
                position=up*((slots[0].Wheel.Radius+lift)/1000);
            }
            var config=new {
                Version=1,
                Mechanism=single ? null : BioRig.Build(model,center),
                Chassis=new { body.Id, Size=V(WheelCad.Vector(body.Size)/1000), phys.Mass,
                    Center=V(WheelCad.Vector(phys.Center)/1000),
                    Inertia=phys.Inertia.All(x=>x==0) ? null : V(WheelCad.Vector(phys.Inertia)),
                    Position=V(position), Rotation=new { X=0,Y=0,Z=0,W=1 },
                    Velocity=V(new Vector3D()), AngularVelocity=V(new Vector3D()) },
                Wheels=slots.Select(n=>{
                    var s=n.Wheel;
                    var transform=model.World(n.Id);
                    var offset=single ? new Vector3D() : transform.Transform(new Point3D())-center;
                    // Use the measured axle in a canonical upright wheel frame. Spin and
                    // the inboard/outboard flip do not change the wheel's handedness.
                    return new { n.Id, Offset=V(offset), Radius=s.Radius/1000, Width=s.Width/1000,
                        s.Mass,s.Inertia,TopAxis=V(WheelCad.Vector(s.TopAxis)),s.Grip,s.Free,s.Resistance,
                        Spin=spin,s.Direction };
                }).ToArray()
            };
            return new MecanumStand { Body=body, Wheels=slots, Json=new JavaScriptSerializer().Serialize(config) };
        }
    }
}
