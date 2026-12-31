using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Studio
{
    internal static class WiringRuntimeTest
    {
        static readonly string bench=Path.GetFullPath("examples/stage3");
        static readonly string config=Path.Combine(bench,"robot.json");
        static readonly string dir=Directory.CreateDirectory(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
            "desktop-check","actuator-"+Guid.NewGuid().ToString("N"))).FullName;

        static void Check(bool ok,string reason) { if (!ok) throw new Exception("Wiring runtime: "+reason); }

        static async Task<Reply> Send(SimulationRuntime run,string cmd,double control=0,string target=null)
        {
            var frame=await run.Send(cmd,new { cmd,gamepad1=new { left_stick_x=control,left_stick_y=-control,right_stick_y=-control },
                gamepad2=new { y=control>0,b=control<0 } },null,target);
            Check(!frame.rejected && frame.state!="ERROR",cmd+" "+frame.error);
            return frame;
        }

        internal static async Task Run(string[] args)
        {
            var store=new ProfileStore(null,false,dir).Models;
            var profile=RobotProfile.Parse(File.ReadAllText(config));
            var model=RobotModel.New();
            foreach (var device in profile.Devices.Where(d=>d.Kind=="Motor" || d.Bank=="Servo")) {
                var node=RobotNode.Create("Box",device.Name,model.Root.Id);
                model.Nodes.Add(node);
                Wiring.Connect(model,device,node);
            }
            var saved=store.Save("Bench",model,null);
            model=store.Load(saved,CancellationToken.None);
            using (var run=new SimulationRuntime(args[0],args[1],bench,config,null,null)) {
                await run.ChangeCollision(null,null,WiringProtocol.Encode(model));
                var frame=await Send(run,"init",0,"fixture.Stage3Bench");
                Check(frame.bindingTargets.Count==3 && frame.wiringWarnings.Length==0,"registration");
                await Send(run,"start");
                for (int i=0;i<8;i++) frame=await Send(run,"step",.4);
                foreach (var b in model.Bindings) {
                    Check(frame.bindingTargets[b.HardwareName]==b.NodeId,"part ID");
                    double value=frame.outputs[b.NodeId];
                    if (b.Motor) Check(value>0 && Math.Abs(value-frame.hardware[b.HardwareName].encoder)<=.5,"motor");
                    else Check(Math.Abs(value-(b.DeviceType=="Servo" ? .7 : .4))<1e-5,"servo output");
                    var probe=await run.TestBinding(model,b.Id);
                    Check(probe.outputs[b.NodeId]>0,"isolated link");
                    var current=await Send(run,"status");
                    Check(current.tick==frame.tick && current.outputs[b.NodeId]==value,"probe affected live output");
                }
                bool failed=false;
                try { await run.ChangeCollision(null,()=>{ throw new IOException("busy"); }); }
                catch (IOException) { failed=true; }
                var after=await Send(run,"status");
                Check(failed && frame.outputs.All(x=>after.outputs[x.Key]==x.Value),"failed save changed live output");
                await Send(run,"stop");
                Console.WriteLine("PASS real OpMode motor, servo and CRServo outputs, persistent part IDs and isolated probes");
            }
        }
    }
}
