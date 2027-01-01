using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using UI=Studio.WiringEditorTest;

namespace Studio
{
    internal static class WiringDriveTest
    {
        static readonly string[] names={"lf","lb","rf","rb"};
        const string go="org.firstinspires.ftc.teamcode.teleop.go";

        internal static void AddWheels(RobotModel m,bool bind=true)
        {
            if (bind) m.Drivetrain=new DrivetrainConfig { ChassisId=m.Root.Id,Enabled=true };
            for (int i=0;i<4;i++) {
                var part=RobotNode.Create("Cylinder","W"+i,m.Root.Id);
                part.Size=new[]{96d,96,30};
                part.Rotation[0]=-90;
                part.Position=new[]{i%2==0 ? 160d : -160,i<2 ? 160d : -160,48};
                m.Nodes.Add(part);
                if (!bind) continue;
                var b=Wiring.DefaultBinding(part,"DcMotorEx","DcMotorEx/"+names[i],names[i]);
                b.Direction=i%2==0 ? -1 : 1;
                b.TicksPerRevolution=415;
                m.Bindings.Add(b);
                m.Drivetrain.Wheels[i]=new WheelMount { NodeId=part.Id,BindingId=b.Id,RadiusMm=48 };
            }
            m.Validate();
        }

        static void Toggle(Window editor,string name,bool on)
        {
            var box=UI.Field<CheckBox>(editor,name);
            UI.Check(box.IsEnabled,name);
            box.IsChecked=on;
            box.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
        }

        static async Task<RobotModel> Configure(SimulationRuntime session,Reply frame,string dir)
        {
            var m=RobotModel.New();
            var body=RobotNode.Create("Box","Body",m.Root.Id);
            body.Size=new[]{300d,260,80};
            body.Position[2]=70;
            m.Nodes.Add(body);
            AddWheels(m,false);
            var store=new ProfileStore(null,false,dir).Models;
            var entry=store.Save("Independent Mecanum",m,null);
            var editor=UI.Open(store,entry);
            await UI.Until(()=>UI.Field<Button>(editor,"DriveGeometry").IsEnabled,"wheels load");
            UI.Press(editor,"DriveGeometry");
            UI.Press(editor,"AddDrive");
            UI.Field<ComboBox>(editor,"DriveChassis").SelectedIndex=1;
            for (int i=0;i<4;i++) {
                UI.Field<ComboBox>(editor,"Wheel"+i).SelectedIndex=i+2;
                UI.Field<TextBox>(editor,"Radius"+i).Text="48";
            }
            Toggle(editor,"DriveEnabled",true);
            editor.UpdateLayout();
            var visual=(FrameworkElement)editor.Content;
            var image=new System.Windows.Media.Imaging.RenderTargetBitmap((int)visual.ActualWidth,(int)visual.ActualHeight,
                96,96,System.Windows.Media.PixelFormats.Pbgra32);
            image.Render(visual);
            var png=new System.Windows.Media.Imaging.PngBitmapEncoder();
            png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(image));
            using (var file=File.Create(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"hardware-editor.png"))) png.Save(file);
            entry=await UI.Save(editor);
            m=store.Load(entry,CancellationToken.None);
            var profile=RobotProfile.Parse(File.ReadAllText(Environment.GetEnvironmentVariable("FTC_STAGE3_CONFIG")));
            for(int i=0;i<4;i++) {
                var device=profile.Devices.Single(d=>d.Name==names[i]);
                UI.Check(frame.actuators.Any(a=>a.id==device.Id && a.name==device.Name),"not registered");
                var b=Wiring.Connect(m,device,m.Find(m.Drivetrain.Wheels[i].NodeId));
                b.Direction=i%2==0 ? -1 : 1;
                b.TicksPerRevolution=360;
            }
            var probe=await session.TestBinding(m,m.Bindings[1].Id);
            UI.Check(probe.outputs[m.Drivetrain.Wheels[1].NodeId]>0,"isolated motor");
            m=store.Load(store.Save(entry.Name,m,entry),CancellationToken.None);
            UI.Check(m.Drivetrain.Enabled && m.Bindings.All(b=>b.Wired && b.Motor) && m.Bindings.Count==4,"restore");
            Console.WriteLine("PASS WPF wheel geometry, separate wiring, isolated binding and storage");
            return m;
        }

        static async Task<Reply> RunGo(SimulationRuntime session,RobotModel model)
        {
            await session.ChangeCollision(CollisionScene.Runtime(model),null,WiringProtocol.Encode(model));
            var r=await session.Send("init",new {cmd="init"},null,go);
            UI.Check(r.state=="INIT","go INIT "+r.error);
            await session.Send("start",new {cmd="start"});
            for (int i=0;i<10;i++) {
                r=await session.Send("step",new {cmd="step",gamepad1=new {left_stick_y=-.6}});
                UI.Check(r.state=="RUNNING","go "+r.error);
            }
            await session.Send("stop",new {cmd="stop"});
            return r;
        }

        static async Task CheckDefault(SimulationRuntime session,string dir)
        {
            var actual=MecanumStand.Library();
            var model=actual.Load(actual.DefaultEntry(),CancellationToken.None);
            var run=await RunGo(session,model);
            UI.Check(model.Drivetrain!=null && !model.Drivetrain.Enabled && run.drivetrain=="DISABLED" &&
                model.Bindings.All(b=>run.bindingTargets[b.HardwareName]==b.NodeId && Math.Abs(run.outputs[b.NodeId])>0)
                && run.pose.xMm==0,"preserve disabled drive, CAD binding IDs and outputs");
            Console.WriteLine("PASS go on current default: {0}, CAD outputs {1}",run.drivetrain,
                String.Join(", ",model.Bindings.Select(b=>b.HardwareName+" "+run.outputs[b.NodeId].ToString("F3"))));
            var isolated=new ProfileStore(null,false,dir).Models;
            model.Selected=model.Drivetrain.Wheels[0].NodeId;
            var entry=isolated.Save("Stage2",model,null);
            var editor=UI.Open(isolated,entry);
            await UI.Until(()=>UI.Field<Button>(editor,"DriveGeometry").IsEnabled,"load CAD wheel");
            UI.Check(UI.Field<ComboBox>(editor,"WheelVariant").SelectedIndex==0,"CAD variant");
            UI.Field<ComboBox>(editor,"WheelVariant").SelectedIndex=1;
            UI.Check(ConfigureTest.Descendants<TextBlock>(editor).Any(t=>t.Text.Contains(Ui.Pick("安装方向错误","Check variant"))),"slant validation");
            UI.Field<ComboBox>(editor,"WheelVariant").SelectedIndex=0;
            UI.Field<TextBox>(editor,"WheelMass").Text="0.23";
            UI.Field<TextBox>(editor,"Grip").Text="0.72";
            UI.Press(editor,"ProbeContact");
            await UI.Until(()=>ConfigureTest.Descendants<TextBlock>(editor).Any(t=>t.Text.EndsWith(" N")),"real load sample");
            editor.UpdateLayout();
            var view=(FrameworkElement)editor.Content;
            var bitmap=new System.Windows.Media.Imaging.RenderTargetBitmap((int)view.ActualWidth,(int)view.ActualHeight,
                96,96,System.Windows.Media.PixelFormats.Pbgra32);
            bitmap.Render(view);
            var png=new System.Windows.Media.Imaging.PngBitmapEncoder();
            png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
            using (var output=File.Create(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"wheel-inspector.png"))) png.Save(output);
            var reread=isolated.Load(await UI.Save(editor),CancellationToken.None);
            UI.Check(reread.Find(model.Selected).Wheel.Mass==.23 && reread.Find(model.Selected).Wheel.Grip==.72 &&
                reread.Bindings.Select(b=>b.Id).SequenceEqual(model.Bindings.Select(b=>b.Id)),"Mecanum field round trip");
            Console.WriteLine("PASS CAD editor variant warning, load probe, mass and grip persistence");
        }

        internal static async Task Run(string[] args)
        {
            var project=Environment.GetEnvironmentVariable("FTC_STAGE3_PROJECT");
            var config=Environment.GetEnvironmentVariable("FTC_STAGE3_CONFIG");
            if (String.IsNullOrEmpty(project) || String.IsNullOrEmpty(config)) {
                Console.WriteLine("SKIP external go A/B (FTC_STAGE3_PROJECT and FTC_STAGE3_CONFIG required)");
                return;
            }
            var dir=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"desktop-check","drive-"+Guid.NewGuid().ToString("N"));
            using (var session=new SimulationRuntime(args[0],args[1],project,config,null,null)) {
                var a=await RunGo(session,null);
                UI.Check(a.pose.xMm==0 && a.pose.yMm==0 && a.pose.headingRad==0 && a.outputs==null &&
                    a.bindingTargets.Count==0 && a.drivetrain=="UNCONFIGURED" &&
                    names.All(n=>a.unbound.Contains(n) && a.hardware[n].encoder>0 && a.hardware[n].power>.59),"unbound default");
                Console.WriteLine("PASS A original go, default robot, tick {0}, lf {1:F3} power {2:F3} ticks/s {3} ticks, pose 0 0 0, {4} unbound",
                    a.tick,a.hardware["lf"].power,a.hardware["lf"].velocity,a.hardware["lf"].encoder,a.unbound.Length);
                var reset=await session.Send("reset",new {cmd="reset"});
                var model=await Configure(session,reset,dir);
                var untouched=await session.Send("status",new {cmd="status"});
                UI.Check(untouched.tick==0 && untouched.hardware["lf"].encoder==0 && untouched.outputs==null,"test leaked");
                var b=await RunGo(session,model);
                UI.Check(b.drivetrain=="READY" && b.bindingTargets.Count==4 && b.pose.xMm>0 &&
                    Math.Abs(b.pose.yMm)+Math.Abs(b.pose.headingRad)<1e-8,"drive "+b.drivetrain);
                foreach (var n in names) {
                    var q=b.outputs[b.bindingTargets[n]];
                    UI.Check(Math.Abs(q-b.hardware[n].encoder)<=.51 && b.hardware[n].encoder==a.hardware[n].encoder &&
                        Math.Abs(q*Math.PI/180*48-b.pose.xMm)<1e-6,"wheel "+n);
                }
                Console.WriteLine("PASS B original go, tick {0}, shaft angles {1} deg, pose {2:F6} {3:F6} {4:F6}, encoders {5}",
                    b.tick,String.Join(", ",names.Select(n=>b.outputs[b.bindingTargets[n]].ToString("F4"))),b.pose.xMm,b.pose.yMm,b.pose.headingRad,
                    String.Join(", ",names.Select(n=>b.hardware[n].encoder)));
                if (Environment.GetEnvironmentVariable("FTC_STAGE2_DEFAULT")=="1") await CheckDefault(session,dir);
                var partial=model.Copy();
                partial.Bindings.RemoveAt(3);
                var c=await RunGo(session,partial);
                UI.Check(c.drivetrain=="INCOMPLETE" && !c.outputs.ContainsKey(model.Drivetrain.Wheels[3].NodeId) && c.outputs.Values.Count(q=>q>0)==3 &&
                    c.pose.xMm==0 && c.pose.yMm==0 && c.pose.headingRad==0,"partial");
                model.Bindings[0].EncoderDirection=-1;
                var reverse=await RunGo(session,model);
                UI.Check(reverse.hardware["lf"].encoder==-b.hardware["lf"].encoder && reverse.hardware["lf"].velocity<0 &&
                    reverse.pose.xMm==b.pose.xMm,"encoder reversed drive");
                Console.WriteLine("PASS partial go drives three motors, chassis held, reversed encoder changes feedback only");
            }
        }
    }
}
