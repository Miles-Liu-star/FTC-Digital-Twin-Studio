using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using UI=Studio.WiringEditorTest;

namespace Studio
{
    // Exercise the public card command, actual modal editor and the installed
    // session. No test calls ChangeCollision or injects a model into INIT.
    internal static class WiringDefaultTest
    {
        static readonly string[] names={"lf","lb","rf","rb"};
        static readonly string output=AppDomain.CurrentDomain.BaseDirectory;
        static void Click(Button button)
        {
            UI.Check(button.IsEnabled && button.Visibility==Visibility.Visible,"disabled button "+button.Content);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }

        static void Toggle(Window editor,string name)
        {
            var box=UI.Field<CheckBox>(editor,name);
            UI.Check(box.IsEnabled && box.IsChecked==false,name);
            box.IsChecked=true;
            box.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
        }

        static async Task Wait(Func<bool> test,string stage)
        {
            for (int i=0;i<750;i++) {
                if (test()) return;
                await Task.Delay(20);
            }
            throw new Exception("Default model timeout: "+stage);
        }

        static void Capture(Window window,string file)
        {
            window.UpdateLayout();
            var root=(FrameworkElement)window.Content;
            var bitmap=new RenderTargetBitmap((int)root.ActualWidth,(int)root.ActualHeight,96,96,PixelFormats.Pbgra32);
            bitmap.Render(root);
            var png=new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bitmap));
            using (var stream=File.Create(Path.Combine(output,file+".png"))) png.Save(stream);
        }

        static async Task Edit(Window owner,bool reopen,bool resave=false)
        {
            await Task.Yield();
            try {
                var editor=owner.OwnedWindows.OfType<RobotModelEditor>().Single();
                editor.Left=SystemParameters.VirtualScreenLeft-3000;
                await Wait(()=>UI.Field<Button>(editor,"DriveGeometry").IsEnabled && UI.Field<TextBox>(editor,"ModelName").Text.Length>0,"load built-in draft");
                Func<TreeView> tree=()=>UI.Field<TreeView>(editor,"");
                var root=(TreeViewItem)tree().Items[0];
                UI.Check(root.Items.Count==(reopen ? 11 : 7),"template parts");
                if (reopen) {
                    var body=(TreeViewItem)root.Items[0];
                    body.IsSelected=true;
                    var name=UI.Field<TextBox>(editor,"PartName");
                    if (resave) name.Text="Chassis v2";
                    else UI.Check(name.Text=="Chassis v2","second edit lost on restart");
                    UI.Press(editor,"DriveGeometry");
                    UI.Check(UI.Field<CheckBox>(editor,"DriveEnabled").IsChecked==true,"reopened drive");
                    for (int i=0;i<4;i++) {
                        UI.Check(UI.Field<ComboBox>(editor,"Wheel"+i).SelectedIndex==i+8 &&
                            UI.Field<TextBox>(editor,"Radius"+i).Text=="50","reopened slot");
                    }
                    await Task.Delay(250);
                    Capture(editor,"default-restored-editor");
                    if (resave) UI.Check((await UI.Save(editor)).Customized,"resave as default");
                    else editor.Close();
                    return;
                }
                UI.Check(root.Items.Cast<TreeViewItem>().All(row=>row.Items.Count>0),"expected seven populated BioBuzz groups");
                var ids=new string[4];
                for (int i=0;i<4;i++) {
                    ((TreeViewItem)tree().Items[0]).IsSelected=true;
                    UI.Press(editor,"AddCylinder");
                    ids[i]=(string)((TreeViewItem)tree().SelectedItem).Tag;
                    UI.Field<TextBox>(editor,"PartName").Text="Wheel "+names[i];
                    UI.Field<TextBox>(editor,"PartPositionX").Text=i%2==0 ? "120" : "-120";
                    UI.Field<TextBox>(editor,"PartPositionY").Text=i<2 ? "229" : "-229";
                    UI.Field<TextBox>(editor,"PartPositionZ").Text="50";
                    UI.Field<TextBox>(editor,"PartRotationX").Text="-90";
                    UI.Field<TextBox>(editor,"PartSizeZ").Text="30";
                }
                // Refit the four new cylinders after setting their width.
                Click(ConfigureTest.Descendants<Button>(editor).Single(b=>Equals(b.Content,Ui.Pick("生成碰撞体","Generate Colliders"))));
                await Wait(()=>UI.Field<Button>(editor,"DriveGeometry").IsEnabled,"wheel fits");
                UI.Press(editor,"DriveGeometry");
                UI.Press(editor,"DeleteDrive");
                UI.Press(editor,"AddDifferential");
                UI.Field<ComboBox>(editor,"DriveChassis").SelectedIndex=1;
                for (int i=0;i<2;i++) {
                    UI.Field<ComboBox>(editor,"Wheel"+i).SelectedIndex=2*i+8;
                    UI.Field<TextBox>(editor,"Radius"+i).Text="50";
                }
                Toggle(editor,"DriveEnabled");
                UI.Press(editor,"DeleteDrive");
                UI.Press(editor,"AddDrive");
                UI.Field<ComboBox>(editor,"DriveChassis").SelectedIndex=1;
                for (int i=0;i<4;i++) {
                    UI.Field<ComboBox>(editor,"Wheel"+i).SelectedIndex=i+8;
                    UI.Field<TextBox>(editor,"Radius"+i).Text="50";
                }
                Toggle(editor,"DriveEnabled");
                var entry=await UI.Save(editor);
                UI.Check(entry.Customized && entry.Id==ModelEntry.DefaultId,"save lost identity");
            } catch (Exception error) {
                Console.Error.WriteLine(error);
                Application.Current.Shutdown(1);
                throw;
            }
        }

        static async Task Wire(Window owner)
        {
            await Task.Yield();
            try {
                var wiring=owner.OwnedWindows.OfType<WiringStudio>().Single();
                wiring.Left=SystemParameters.VirtualScreenLeft-3100;
                for (int i=0;i<4;i++) {
                    var model=wiring.Model;
                    var wheel=model.Drivetrain.Wheels[i];
                    var d=wiring.Devices.Single(x=>x.Name==names[i]);
                    var b=Wiring.Connect(model,d,model.Find(wheel.NodeId));
                    wiring.SelectLink(b);
                    UI.Field<ComboBox>(wiring,"LinkDirection").SelectedIndex=i%2==0 ? 1 : 0;
                    UI.Field<TextBox>(wiring,"LinkTicks").Text="360";
                }
                wiring.UpdateLayout();
                UI.Press(wiring,"TestLink");
                await Wait(()=>UI.Field<Button>(wiring,"TestLink").IsEnabled,"isolated test");
                UI.Check(ConfigureTest.Descendants<TextBlock>(wiring).Any(x=>x.Text.Contains("0.2") && x.Text.Contains("°")),"probe result");
                Capture(wiring,"hardware-wiring");
                UI.Press(wiring,"SaveWiring");
                await Wait(()=>!wiring.IsVisible,"save wiring");
            } catch(Exception error) {
                Console.Error.WriteLine(error);
                Application.Current.Shutdown(1);
                throw;
            }
        }

        static async Task Drive(StudioWindow studio,bool external,bool configured,string dir)
        {
            var w=studio.Window;
            Func<string,Button> button=n=>(Button)w.FindName(n);
            var modes=(ComboBox)w.FindName("Modes");
            var mode=modes.Items.Cast<Mode>().Single(m=>m.className==(external ? "org.firstinspires.ftc.teamcode.teleop.go" : "fixture.MotionFeedback"));
            modes.SelectedItem=mode;
            await Wait(()=>button("StationInit").IsEnabled,"select "+mode.name);
            Click(button("Action"));
            await Wait(()=>button("StationStart").IsEnabled,"INIT "+mode.name);
            Click(button("Action"));
            await Wait(()=>((TextBlock)w.FindName("ModeState")).Text=="RUNNING","START");
            var robot=(ModelVisual3D)((Viewport3D)w.FindName("World")).Children[1];
            var wheel=configured ? ((Model3DGroup)robot.Content).Children[7] : null;
            var before=wheel==null ? Matrix3D.Identity : wheel.Transform.Value;
            var source=PresentationSource.FromVisual(w);
            Action<RoutedEvent> key=evt=>{
                var args=new KeyEventArgs(Keyboard.PrimaryDevice,source,0,Key.S) { RoutedEvent=evt };
                w.RaiseEvent(args);
                UI.Check(args.Handled,"keyboard event not routed");
            };
            // The supplied keyboard mapping uses S for negative left_stick_y.
            if (external) key(Keyboard.PreviewKeyDownEvent);
            Reply frame=null;
            await Wait(()=> (frame=studio.client.Latest)!=null && frame.state=="RUNNING" &&
                frame.hardware["lf"].encoder>30 && (!configured || robot.Transform.Value.OffsetX>0 && wheel.Transform.Value!=before),"motor and WPF feedback");
            if (external) key(Keyboard.PreviewKeyUpEvent);
            UI.Check(frame.hardware["lf"].power>0,"motor command");
            if (configured) {
                UI.Check(frame.bindingTargets.Count==4 && frame.drivetrain=="READY" && frame.pose.xMm>0,"configured motion");
                foreach (string n in names) {
                    double q=frame.outputs[frame.bindingTargets[n]];
                    UI.Check(Math.Abs(q-frame.hardware[n].encoder)<=.501 && (!external || q>0),"shaft vs encoder "+n);
                    if (external) UI.Check(Math.Abs(q*Math.PI/180*50-frame.pose.xMm)<1e-6,"travel "+n);
                }
            } else UI.Check(frame.bindingTargets.Count==0 && frame.outputs==null && frame.unbound.Contains("lf") &&
                frame.pose.xMm==0 && frame.pose.yMm==0 && frame.pose.headingRad==0,"unbound motion");
            Console.WriteLine("PASS default card {0} {1} tick {2}, lf power {3:F2}, encoder {4}, X {5:F4} mm, wheels {6}",
                mode.name,frame.drivetrain,frame.tick,frame.hardware["lf"].power,frame.hardware["lf"].encoder,
                frame.pose.xMm,frame.outputs==null ? "none" : String.Join(", ",names.Select(n=>frame.outputs[frame.bindingTargets[n]].ToString("F4"))));
            Click(button("Stop"));
            await Wait(()=>studio.CanSaveReplay,"stop and replay");
            if (configured) studio.SaveReplay(Path.Combine(dir,"default-go.jsonl"));
        }

        internal static async Task Run(string[] args,bool restart)
        {
            string project=Environment.GetEnvironmentVariable("FTC_STAGE3_PROJECT");
            string config=Environment.GetEnvironmentVariable("FTC_STAGE3_CONFIG");
            bool external=!String.IsNullOrEmpty(config) && !String.IsNullOrEmpty(project);
            if (!restart) {
                var folder=Directory.CreateDirectory(Path.Combine(output,"desktop-check","default-"+Guid.NewGuid().ToString("N")));
                var path=Path.Combine(folder.FullName,"robot.json");
                var draft=RobotProfile.Parse(File.ReadAllText(external ? config : args[3]));
                File.WriteAllText(path,draft.Serialize());
                args[3]=path;
                if (external) args[2]=project;
            }
            string dir=Path.GetDirectoryName(args[3]);
            var profiles=new ProfileStore(args[3]);
            var store=profiles.Models;
            bool accept=false;
            var studio=new StudioWindow(args,confirmConfiguration:message=>accept,workspace:new WorkspaceHistory(".",Path.Combine(dir,"workspace.txt")));
            var w=studio.Window;
            w.WindowStartupLocation=WindowStartupLocation.Manual;
            w.Left=SystemParameters.VirtualScreenLeft-3200;
            w.ShowInTaskbar=w.ShowActivated=false;
            w.Show();
            try {
                var page=(Grid)w.FindName("ModelsHost");
                var list=(ItemsControl)w.FindName("ModelsList");
                Func<RobotModels.Card> first=()=>list.Items.Cast<RobotModels.Card>().Single(c=>c.Entry.BuiltIn);
                Func<string,Button> command=tag=>{
                    w.UpdateLayout();
                    var row=list.ItemContainerGenerator.ContainerFromItem(first());
                    return ConfigureTest.Descendants<Button>(row).Single(b=>Equals(b.Tag,tag));
                };
                await Wait(()=>((Button)w.FindName("CurrentRobotModel")).IsEnabled && ((ComboBox)w.FindName("Modes")).Items.Count>0,"load workspace");
                UI.Check(studio.Models.Current.BuiltIn && studio.Models.Current.Customized==restart,"startup default");
                await Drive(studio,external,restart,dir);
                Click((Button)w.FindName("CurrentRobotModel"));
                await Wait(()=>page.IsEnabled && list.Items.Count==1 && first().Preview!=null,"default card");
                UI.Check(command("Edit").IsVisible && !command("Delete").IsVisible,"edit access");
                await Task.Delay(180);
                Capture(w,restart ? "default-card-saved" : "default-card");
                var edit=Edit(w,restart);
                Click(command("Edit"));
                await edit;
                await Wait(()=>page.IsEnabled && list.Items.Count==1 && first().Entry.Customized && first().Preview!=null,"custom card");
                if (!restart) {
                    var wire=Wire(w);
                    Click((Button)w.FindName("HardwareWiring"));
                    await wire;
                    await Wait(()=>page.IsEnabled && first().Preview!=null,"wired card");
                }
                var saved=store.Load(store.Resolve(args[3]),CancellationToken.None);
                UI.Check(saved.Bindings.Count==4 && saved.Drivetrain.Enabled &&
                    saved.Nodes.Count==DefaultRobotTemplate.Geometry().Nodes.Count+4 && saved.Collisions.Bodies.Count==DefaultRobotTemplate.Geometry().Collisions.Bodies.Count+4 &&
                    saved.Nodes.Count(n=>n.Kind=="Mecanum")==4 && saved.Collisions.Bodies.Count(c=>c.Type=="Cylinder")==DefaultRobotTemplate.Geometry().Collisions.Bodies.Count(c=>c.Type=="Cylinder")+4,"stored assembly");
                if (restart) {
                    var previous=store.DefaultEntry();
                    var other=store.Save("Separate project",DefaultRobotTemplate.Create(CancellationToken.None),null);
                    Click((Button)w.FindName("ModelsBack"));
                    Click((Button)w.FindName("CurrentRobotModel"));
                    await Wait(()=>page.IsEnabled && list.Items.Count==2 && list.Items.Cast<RobotModels.Card>().All(c=>c.Preview!=null),"two previews");
                    w.UpdateLayout();
                    var row=list.ItemContainerGenerator.ContainerFromItem(list.Items.Cast<RobotModels.Card>().Single(c=>!c.Entry.BuiltIn));
                    Click(ConfigureTest.Descendants<Button>(row).Single(b=>Equals(b.Tag,"Select")));
                    await Wait(()=>page.IsEnabled && studio.Models.Current.Id==other.Id,"switch away");
                    UI.Check(command("Select").IsVisible,"default selection missing");
                    Click(command("Select"));
                    await Wait(()=>page.IsEnabled && studio.Models.Current.Customized,"select customized default");
                    Click(command("RestoreTemplate"));
                    UI.Check(store.DefaultEntry().Customized,"cancelled restore lost override");
                    accept=true;
                    Click(command("RestoreTemplate"));
                    await Wait(()=>page.IsEnabled && !first().Entry.Customized && !studio.Models.Current.Customized,"restore template");
                    var factory=store.Load(store.DefaultEntry(),CancellationToken.None);
                    UI.Check(factory.Nodes.Count(n=>n.Name.StartsWith("REV-41-1762"))==4 && factory.Nodes.Count(n=>n.Wheel!=null)==4 && factory.Bindings.Count==0 &&
                        !factory.Drivetrain.Enabled,"factory content");
                    UI.Check(store.Entries().Single().Revision==other.Revision,"reset altered other project");
                    bool rejected=false;
                    try { store.Save(previous.Name,saved,previous); } catch (InvalidDataException) { rejected=true; }
                    UI.Check(rejected && !store.DefaultEntry().Customized,"stale editor restored old override");
                    Click((Button)w.FindName("ModelsBack"));
                    await Drive(studio,external,false,dir);
                    Console.WriteLine("PASS new WPF process + JVM restored user default, reopened editor, cancelled then confirmed factory reset");
                } else {
                    UI.Check(studio.Models.Current.Customized,"live save did not publish");
                    var reopen=Edit(w,true,true);
                    Click(command("Edit"));
                    await reopen;
                    await Wait(()=>page.IsEnabled && first().Preview!=null,"same session reopen");
                    var second=store.Load(store.DefaultEntry(),CancellationToken.None);
                    UI.Check(second.Nodes[1].Name=="Chassis v2" && second.Revision!=saved.Revision &&
                        second.Nodes.Select(n=>n.Id).SequenceEqual(saved.Nodes.Select(n=>n.Id)) &&
                        second.Bindings.Select(b=>b.Id).SequenceEqual(saved.Bindings.Select(b=>b.Id)),"repeat save and stable IDs");
                    Click((Button)w.FindName("ModelsBack"));
                    await Drive(studio,external,true,dir);
                    Console.WriteLine("PASS built-in edit -> 4 new cylinders + bindings + Mecanum, REV frame and 4 CAD wheels retained. "+dir);
                }
            } finally { w.Close(); }
            if (restart) return;
            var line=String.Join(" ",args.Take(5).Select(a=>"\""+a+"\""))+" --default-reopen";
            using (var child=Process.Start(new ProcessStartInfo(typeof(WiringDefaultTest).Assembly.Location,line)
                { UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true })) {
                var stdout=child.StandardOutput.ReadToEndAsync();
                var stderr=child.StandardError.ReadToEndAsync();
                if (!await Task.Run(()=>child.WaitForExit(90000))) {
                    child.Kill();
                    throw new Exception("Default restart timed out");
                }
                Console.Write(await stdout);
                if (child.ExitCode!=0) Console.Error.Write(await stderr);
                UI.Check(child.ExitCode==0 && !store.DefaultEntry().Customized,"default restart");
            }
        }
    }
}
