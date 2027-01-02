using System;
using System.Linq;
using System.Windows.Media.Media3D;

namespace Studio
{
    internal static class BioRig
    {
        internal static RobotModel Wired(RobotProfile profile)
        {
            var model=DefaultRobotTemplate.Create(System.Threading.CancellationToken.None);
            var names=new[]{"lf","lb","rf","rb","intake","smallshooter","smallblocker"};
            var roles=new[]{"Intake","Flywheel","Gate"};
            for (int i=0;i<names.Length;i++) {
                var device=profile.Devices.SingleOrDefault(d=>d.Name==names[i]);
                RobotModel.Require(device!=null && device.Kind==(i==6 ? "Servo" : "Motor"),"BioBuzz · "+names[i]);
                var node=i<4 ? model.Find(model.Drivetrain.Wheels[i].NodeId) :
                    model.Nodes.Single(n=>n.Part!=null && n.Part.Role==roles[i-4]);
                var link=Wiring.Connect(model,device,node);
                link.Direction=i==0 || i==2 || i==4 ? -1 : 1;
            }
            model.Drivetrain.Enabled=true;
            model.FeedTest=true;
            return model;
        }

        static object V(Vector3D v) { return new { v.X,v.Y,v.Z }; }

        // All offsets are relative to the chassis origin (not COM). Use the saved proxy,
        // including its local pose, so swapping only the display mesh does not change physics.
        internal static object Build(RobotModel model,Point3D origin)
        {
            if (!model.Nodes.Any(n=>n.Part!=null && n.Part.Role!=null)) return null;
            var map=model.Nodes.ToDictionary(n=>n.Id);
            var parts=model.Collisions.Bodies.Where(c=>c.Enabled && map[c.NodeId].Wheel==null).Select(c=>{
                var n=map[c.NodeId];
                var m=model.World(n.Id);
                var p=m.Transform(new Point3D())-origin;
                var r=new Quaternion(new Vector3D(1,0,0),c.Rotation[0]);
                r=new Quaternion(new Vector3D(0,1,0),c.Rotation[1])*r;
                r=new Quaternion(new Vector3D(0,0,1),c.Rotation[2])*r;
                for (var part=n;part!=null;part=part.Parent==null ? null : map[part.Parent]) {
                    RobotModel.Require(part.Scale.All(x=>x==1),"BioBuzz requires 1:1 collider scale");
                    for (int i=0;i<3;i++) r=new Quaternion(new Vector3D(i==0?1:0,i==1?1:0,i==2?1:0),part.Rotation[i])*r;
                }
                RobotModel.Require(c.Type=="Box" || c.Type=="Cylinder","BioBuzz supports box and cylinder proxies");
                var size=WheelCad.Vector(c.Size)/1000;
                if (c.Type=="Cylinder") size=new Vector3D(2*size.X,2*size.X,size.Z);
                var role=n.Part==null ? null : n.Part.Role;
                var binding=model.Bindings.SingleOrDefault(b=>b.NodeId==n.Id && b.Enabled);
                var offset=m.Transform(WheelCad.Vector(c.Position)/1000);
                return new { n.Id, Role=role, Position=V(p), Offset=V(offset), Size=V(size),
                    Rotation=new { r.X,r.Y,r.Z,r.W }, Cylinder=c.Type=="Cylinder",
                    Mass=n.Part==null ? 0 : n.Part.Mass, Inertia=n.Part==null ? 0 : n.Part.Inertia[role=="Gate" ? 1 : 2],
                    Bound=binding!=null, Direction=binding==null ? 1 : binding.Direction };
            }).ToArray();
            var pieces=model.FeedTest ? new[]{ new { Id="piece-1",Position=V(new Vector3D(.35,0,.0357)-(Vector3D)origin),
                Velocity=V(new Vector3D(-.2,0,0)),Radius=.0357,Mass=.045,Friction=1.3,Restitution=.08 } } : null;
            return new { Parts=parts,Pieces=pieces };
        }
    }
}
