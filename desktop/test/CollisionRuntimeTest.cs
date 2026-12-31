using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Media3D;

namespace Studio
{
    // Real Java child process, existing FTC SDK fixture and the normal JSONL
    // transport. An offset part contacts a hive foot bar early in the same run.
    internal static class CollisionRuntimeTest
    {
        static void Check(bool ok,string reason)
        {
            if (!ok) throw new Exception("Collision integration: "+reason);
        }

        static RobotModel Assembly()
        {
            var model=RobotModel.New();
            var group=RobotNode.Create("Group","same",model.Root.Id);
            group.Rotation[2]=90;
            group.Scale=new[]{1.5,2,-1};
            var arm=RobotNode.Create("Box","same",group.Id);
            arm.Size=new[]{100d,80,40};
            arm.Position=new[]{0d,-235,-20};
            model.Nodes.AddRange(new[]{group,arm});
            model=CollisionModel.Generate(model,"All","Balanced",true,CancellationToken.None);
            var bodies=model.Collisions.Bodies;
            var part=bodies.Single();
            var changed=model.Copy();
            changed.Find(arm.Id).Name="renamed";
            Check(CollisionModel.Source(changed,arm.Id)==part.Source,"name-based linkage");
            changed.Find(arm.Id).Size[0]=120;
            Check(CollisionModel.Source(changed,arm.Id)!=part.Source,"stale size");
            var refit=CollisionModel.Generate(changed,"All","Accurate",true,CancellationToken.None);
            Check(refit.Collisions.Bodies.Single().Id==part.Id && refit.Collisions.Bodies.Single().Size[0]==120 &&
                part.Size[0]==100,"refit identity or isolation");
            changed.Remove(group.Id);
            Check(changed.Collisions.Bodies.Count==0 && CollisionScene.Runtime(changed)==null,"orphan after deletion");
            changed=model.Copy();
            string stamp=CollisionModel.Source(changed,group.Id);
            changed.Find(arm.Id).Position[0]+=10;
            Check(CollisionModel.Source(changed,group.Id)!=stamp,"stale group fit");
            changed.Collisions.Bodies.Single().Enabled=false;
            Check(CollisionScene.Runtime(changed)==null && changed.Collisions.Status(changed).Contains("默认小车"),
                "all-disabled chassis fallback");
            foreach (var type in new[]{"Sphere","Cylinder","Capsule","ConvexHull"}) {
                var body=Collider.Create(model.Root.Id,type,"same");
                body.Source=CollisionModel.Source(model,body.NodeId);
                body.Rotation=new[]{24d,-17,36};
                body.Position=new[]{0d,0,150};
                bodies.Add(body);
            }
            model.Validate();
            var xyz=CollisionScene.Runtime(model);
            var visual=RobotScene.Visual(model).Bounds;
            Check(Math.Abs(visual.X+visual.SizeX-.550)<1e-8 && Math.Abs(visual.SizeY-.150)<1e-8 &&
                xyz.Length==5 && Math.Abs(xyz[0].Where((v,i)=>i%3==0).Max()-550)<1e-6,"nested transforms");
            for (int i=0;i<bodies.Count;i++) {
                var layer=(Model3DGroup)CollisionScene.Build(model,bodies[i].Id,1).Children[2];
                var mesh=(MeshGeometry3D)((GeometryModel3D)layer.Children[0]).Geometry;
                Check(mesh.Positions.SelectMany(v=>new[]{1000*v.X,1000*v.Y,1000*v.Z}).SequenceEqual(xyz[i]),
                    "preview/runtime mismatch for "+bodies[i].Type);
            }
            part.Visible=false;
            var off=Collider.Create(arm.Id,"Box","off");
            off.Source=part.Source; off.Position[0]=4000; off.Enabled=false;
            bodies.Add(off);
            Check(CollisionScene.Runtime(model).Length==5,"preview visibility or disabled filtering");
            return model;
        }

        static async Task<Reply> Send(SimulationRuntime client,string cmd)
        {
            var frame=await client.Send(cmd,new { cmd=cmd },null,cmd=="init" ? "fixture.MotionFeedback" : null);
            Check(!frame.rejected && frame.state!="ERROR",cmd+" "+frame.error);
            return frame;
        }

        static void Contact(Reply frame)
        {
            double yaw=frame.pose.headingRad;
            double extreme=frame.pose.xMm+550*Math.Cos(yaw)+75*Math.Abs(Math.Sin(yaw));
            Check(Math.Abs(extreme-577.84998)<.01,"missed bar, tip="+extreme);
            Check(Math.Abs(frame.hardware["imu"].yaw.Value-yaw*180/Math.PI)<1e-4 &&
                Math.Abs(frame.hardware["odo"].heading.Value-yaw*180/Math.PI)<1e-4 &&
                Math.Abs(frame.hardware["odo"].x.Value-frame.pose.xMm)<.35,"IMU or odometry divergence");
        }

        internal static async Task Run(string[] args)
        {
            var model=Assembly();
            WiringDriveTest.AddWheels(model);
            var wiringSpec=WiringProtocol.Encode(model);
            var geometry=CollisionScene.Runtime(model);
            var folder=Directory.CreateDirectory(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"desktop-check")).FullName;
            using (var client=new SimulationRuntime(args[0],args[1],args[2],args[3],null,null)) {
                await client.ChangeCollision(geometry,null,wiringSpec);
                await Send(client,"init");
                await Send(client,"start");
                Reply blocked=null;
                for (int i=0;i<30;i++) blocked=await Send(client,"step");
                Contact(blocked);
                // This extension fits at reset but overlaps at the current pose.
                model.Collisions.Bodies[0].Position[1]=-6;
                bool wrote=false;
                try {
                    await client.ChangeCollision(CollisionScene.Runtime(model),()=>wrote=true,wiringSpec);
                    throw new Exception("overlap accepted");
                } catch (InvalidDataException) { Check(!wrote,"overlap persisted"); }
                try {
                    await client.ChangeCollision(null,()=>{ throw new IOException("test write failure"); });
                    throw new Exception("I/O failure ignored");
                } catch (IOException ex) { Check(ex.Message=="test write failure","failed rollback"); }
                var after=await Send(client,"status");
                Check(after.tick==blocked.tick && after.pose.xMm==blocked.pose.xMm && after.state=="RUNNING","switch moved robot");
                for (int i=0;i<10;i++) after=await Send(client,"step");
                Contact(after);
                Check(after.hardware["lf"].encoder!=blocked.hardware["lf"].encoder,"shaft frozen");
                await client.ChangeCollision(null,null);
                var released=await Send(client,"status");
                Check(released.tick==after.tick && released.pose.xMm==after.pose.xMm,"default teleported");
                // Sample while MotionFeedback still commands forward power.
                for (int i=0;i<4;i++) released=await Send(client,"step");
                Check(released.hardware["lf"].power>0 && released.pose.xMm==after.pose.xMm && released.bindingTargets.Count==0,"default still moving");
                await client.ChangeCollision(null,null,wiringSpec);
                for (int i=0;i<20;i++) released=await Send(client,"step");
                Check(released.pose.xMm>after.pose.xMm+25 && released.telemetry.Length>0,"default geometry still blocked "+after.pose.xMm+" -> "+released.pose.xMm);
                await Send(client,"stop");
                client.Recording.Save(Path.Combine(folder,"collisions.jsonl"));
                Console.WriteLine("PASS five shapes, preview vertices, hidden fit, overlap and I/O rollback, motion feedback, live default. X {0:F3} -> {1:F3} mm",
                    after.pose.xMm,released.pose.xMm);
                await Send(client,"reset");
                await client.ChangeCollision(geometry,null,wiringSpec);
                await Send(client,"reset");
                var apply=await client.Send("apply",new {cmd="apply",config=args[3]});
                Check(apply.state=="IDLE","apply");
                await Send(client,"init");
                await Send(client,"start");
                var times=new double[300];
                var clock=new Stopwatch();
                for (int i=-50;i<times.Length;i++) {
                    clock.Restart();
                    var reply=await Send(client,"step");
                    clock.Stop();
                    if (i==-20) Contact(reply);
                    if (i>=0) times[i]=clock.Elapsed.TotalMilliseconds;
                }
                var stop=await Send(client,"stop");
                Check(stop.tick==350 && Math.Abs(stop.time-7)<1e-5,"20 ms clock");
                Array.Sort(times);
                Console.WriteLine("PASS reset/apply/init retain geometry. 5 bodies / {0} vertices, 300 JSONL step round trips mean {1:F4} ms p95 {2:F4} ms",
                    geometry.Sum(a=>a.Length/3),times.Average(),times[284]);
            }
        }
    }
}
