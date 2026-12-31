using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;

namespace Studio
{
    internal sealed partial class WiringStudio
    {
        internal void VerifyHubView(string id,int triangles,int colors)
        {
            var view=LeftView;
            var scene=(Model3DGroup)((ModelVisual3D)view.View.Children.Last()).Content;
            var draws=scene.Children.Cast<GeometryModel3D>().ToArray();
            var rgb=draws.Select(d=>((SolidColorBrush)((DiffuseMaterial)d.Material).Brush).Color).ToArray();
            WiringEditorTest.Check(draws.Sum(d=>((MeshGeometry3D)d.Geometry).TriangleIndices.Count)==triangles*3 &&
                rgb.Distinct().Count()==colors && rgb.All(c=>c.A==255 && c.R+c.G+c.B>0),"Hub materials "+id);
            var before=view.Lens.Position;
            for (int step=0;step<2;step++) {
                if (step==1) {
                    view.Drag(new Vector(-65,-75),false);
                    WiringEditorTest.Check(before!=view.Lens.Position,"orbit");
                    var rotated=view.Lens.Position;
                    view.RaiseEvent(new System.Windows.Input.MouseWheelEventArgs(System.Windows.Input.Mouse.PrimaryDevice,0,-120) {
                        RoutedEvent=System.Windows.Input.Mouse.MouseWheelEvent });
                    WiringEditorTest.Check(rotated!=view.Lens.Position,"zoom");
                }
                UpdateLayout();
                foreach (var port in ports) {
                    var p=view.Project(port.Anchor);
                    WiringEditorTest.Check(Inside(view,p) && PortAt(p)==port,id+" "+port.Label+" pick");
                }
                var bmp=new RenderTargetBitmap((int)view.ActualWidth,(int)view.ActualHeight,96,96,PixelFormats.Pbgra32);
                bmp.Render(view);
                var png=new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(bmp));
                using (var stream=File.Create(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"hub-"+id+"-"+step+".png"))) png.Save(stream);
            }
            view.Drag(new Vector(65,75),false);
            Console.WriteLine("PASS WPF {0}, {1} triangles, {2} opaque colors, {3} projected ports before and after orbit/zoom",id,triangles,colors,ports.Count);
        }
    }

    internal static class WiringEditorTest
    {
        internal static void Check(bool ok,string reason)
        {
            if (!ok) throw new Exception("Wiring editor: "+reason);
        }

        internal static async Task Until(Func<bool> ready,string reason)
        {
            for (int i=0;i<300;i++) {
                if (ready()) return;
                await Task.Delay(20);
            }
            throw new Exception("Wiring editor timeout: "+reason);
        }

        internal static T Field<T>(Window editor,string name) where T: FrameworkElement
        {
            editor.UpdateLayout();
            return ConfigureTest.Descendants<T>(editor).Single(c=>c.Name==name);
        }

        internal static void Press(Window editor,string name)
        {
            var button=Field<Button>(editor,name);
            Check(button.IsEnabled && button.IsVisible,"disabled "+name);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }

        internal static RobotModelEditor Open(RobotModelStore store,ModelEntry entry)
        {
            Grid page;
            using (var stream=typeof(WiringEditorTest).Assembly.GetManifestResourceStream("ConfigureRobot.xaml"))
                page=(Grid)XamlReader.Load(stream);
            var editor=new RobotModelEditor(null,page.Resources,store,ModelEntry.DefaultId,entry,store.Entries()) {
                WindowStartupLocation=WindowStartupLocation.Manual, Left=SystemParameters.VirtualScreenLeft-3000,
                ShowInTaskbar=false, ShowActivated=false
            };
            editor.Show();
            editor.UpdateLayout();
            return editor;
        }

        internal static async Task<ModelEntry> Save(RobotModelEditor editor)
        {
            ConfigureTest.Descendants<Button>(editor).Single(b=>Equals(b.Content,Ui.Pick("保存","Save")))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Until(()=>!editor.IsVisible,"save");
            return editor.Result;
        }

        static void Migration(string dir,RobotModelStore store)
        {
            var model=RobotModel.New();
            var node=RobotNode.Create("Box","Part",model.Root.Id);
            node.Position[0]=67;
            node.Rotation[2]=21;
            model.Nodes.Add(node);
            var entry=store.Save("Legacy",model,null);
            var path=Path.Combine(dir,"robots","default","models",entry.Key+".json");
            var json=new System.Web.Script.Serialization.JavaScriptSerializer();
            var source=json.Deserialize<System.Collections.Generic.Dictionary<string,object>>(File.ReadAllText(path));
            source["Joints"]=new[]{new {Id="old",ChildId=node.Id,ParentId=node.Parent,Type="Revolute",Initial=0,Offset=0}};
            source["Bindings"]=new[]{new {Id="link",JointId="old",DeviceId="device",HardwareName="lf",DeviceType="DcMotorEx",Wired=true}};
            var bytes=CadImport.Utf8.GetBytes(json.Serialize(source));
            File.WriteAllBytes(path,bytes);
            entry=store.Reload(entry,CancellationToken.None);
            var migrated=store.Load(entry,CancellationToken.None);
            Check(migrated.Bindings.Single().NodeId==node.Id && migrated.Find(node.Id).Local()==node.Local(),"legacy target/transform");
            Check(bytes.SequenceEqual(File.ReadAllBytes(path)),"load must be read only");
            entry=store.Save(entry.Name,migrated,entry);
            var backup=Path.Combine(Path.GetDirectoryName(path),FieldAsset.Hash(bytes)+".bak");
            Check(bytes.SequenceEqual(File.ReadAllBytes(backup)) && !File.ReadAllText(path).Contains("Joint"),"backup and cleanup");
            var invalid=json.Serialize(source).Replace("\"JointId\":\"old\"","\"JointId\":\"missing\"");
            File.WriteAllText(path,invalid);
            Check(store.Entries().Single(e=>e.Key==entry.Key).Error!=null && File.ReadAllText(path)==invalid,"ambiguous target overwritten");
            Console.WriteLine("PASS legacy part remap, read-only open, verified original backup and unresolved target rejection");
        }

        static void DirectLinks(string dir)
        {
            var profiles=new ProfileStore(null,false,dir);
            var config=RobotProfile.Create();
            var device=RobotDevice.Create("Motor",config.AddHub(),0,"left");
            config.Devices.Add(device);
            device.Direction="REVERSE";
            device.Details["ticksPerRevolution"]=537.7;
            var model=RobotModel.New();
            var part=RobotNode.Create("Cylinder","wheel",model.Root.Id);
            model.Nodes.Add(part);
            var b=Wiring.Connect(model,device,part);
            Wiring.Resolve(model,config);
            Check(b.Direction==-1 && b.TicksPerRevolution==537.7,"repeated migration");
            var entry=profiles.Models.Save("Direct",model,null);
            var path=profiles.Managed("profile1");
            var copy=profiles.Managed("profile2");
            var original=config.Serialize();
            profiles.Save(path,original,null);
            profiles.Save(copy,original,null);
            device.Name="renamed";
            part.Name="renamed part";
            Check(Wiring.Resolve(model,config)==0 && b.HardwareName==device.Name && b.NodeId==part.Id,"stable IDs");
            device.Id=Guid.NewGuid().ToString("N");
            Check(Wiring.Resolve(model.Copy(),config)==1,"same name accepted as same device");
            model.Remove(part.Id);
            Check(model.Bindings.Count==0,"orphaned binding");
            config.Devices.Remove(device);
            profiles.Save(path,config.Serialize(),original);
            Check(profiles.Models.Load(entry,CancellationToken.None).Bindings.Count==1,"shared device retired");
            profiles.Save(copy,config.Serialize(),original);
            entry=profiles.Models.Reload(entry,CancellationToken.None);
            Check(profiles.Models.Load(entry,CancellationToken.None).Bindings.Count==0,"deleted device left a binding");
            Console.WriteLine("PASS stable part/device IDs, rename, replacement, shared profiles, removal, REVERSE and 537.7 ticks");
        }

        internal static async Task Run()
        {
            var dir=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"desktop-check","wiring-"+Guid.NewGuid().ToString("N"));
            var store=new ProfileStore(null,false,dir).Models;
            Migration(dir,store);
            DirectLinks(dir);
            var profile=RobotProfile.Create();
            profile.AddHub();
            profile.AddHub();
            profile.Devices.Add(RobotDevice.Create("Motor",profile.Hubs[0],0,"LeftFront"));
            var model=RobotModel.New();
            var parent=RobotNode.Create("Group","Mount",model.Root.Id);
            parent.Position[0]=50;
            parent.Rotation[2]=30;
            model.Nodes.Add(parent);
            model.Nodes.Add(RobotNode.Create("Box","Arm",parent.Id));
            var wiring=new WiringStudio(null,new ResourceDictionary(),profile,model) {
                WindowStartupLocation=WindowStartupLocation.Manual,Left=-3000,ShowInTaskbar=false,ShowActivated=false };
            wiring.Show();
            wiring.UpdateLayout();
            var camera=wiring.RightView.Lens.Position;
            wiring.VerifyHubView("1595",55226,11);
            wiring.Hubs.SelectedIndex=1;
            wiring.VerifyHubView("1153",50156,7);
            Check(camera==wiring.RightView.Lens.Position && wiring.LeftView.Lens!=wiring.RightView.Lens,"independent cameras");
            wiring.Hubs.SelectedIndex=0;
            var portPoint=wiring.LeftView.Project(new Point3D(-.064,.016,.0185));
            var armId=wiring.Model.Nodes.Single(n=>n.Name=="Arm").Id;
            var armPoint=wiring.Anchor(armId);
            Check(wiring.PartAt(armPoint)==armId,"3D mesh pick "+wiring.PartAt(armPoint));
            wiring.Pick(wiring.LeftView,portPoint,false);
            wiring.Pick(wiring.LeftView,portPoint,true);
            wiring.Pick(wiring.RightView,new Point(1,1),true);
            Check(!wiring.Model.Bindings.Any(),"blank target");
            wiring.Pick(wiring.LeftView,portPoint,true);
            wiring.Pick(wiring.RightView,armPoint,true);
            Check(wiring.Model.Bindings.Single().HardwareName=="LeftFront","port click");
            wiring.UpdateLayout();
            Check(ConfigureTest.Descendants<System.Windows.Shapes.Line>(wiring).Any(),"projected link");
            Field<ComboBox>(wiring,"LinkDirection").SelectedIndex=1;
            var ticks=Field<TextBox>(wiring,"LinkTicks");
            foreach(var value in new[]{"NaN","-1","0","Infinity","foo"}) {
                ticks.Text=value;
                Check(!Field<Button>(wiring,"SaveWiring").IsEnabled,"accepted "+value);
            }
            ticks.Text="";
            Check(wiring.Selected.TicksPerRevolution==null,"empty ticks");
            ticks.Text="537.7";
            var savedWire=store.Save("Wiring test",wiring.Model,null);
            var restored=store.Load(savedWire,CancellationToken.None).Bindings.Single();
            Check(restored.NodeId==armId && restored.Wired && restored.Direction==-1 && restored.TicksPerRevolution==537.7,"link settings");
            var line=ConfigureTest.Descendants<System.Windows.Shapes.Line>(wiring).Single();
            double x1=line.X1,x2=line.X2;
            var rightBefore=wiring.RightView.Lens.Position;
            var leftBefore=wiring.LeftView.Lens.Position;
            wiring.LeftView.RaiseEvent(new System.Windows.Input.MouseWheelEventArgs(System.Windows.Input.Mouse.PrimaryDevice,0,120) {
                RoutedEvent=System.Windows.Input.Mouse.MouseWheelEvent });
            wiring.UpdateLayout();
            line=ConfigureTest.Descendants<System.Windows.Shapes.Line>(wiring).Single();
            Check(leftBefore!=wiring.LeftView.Lens.Position && rightBefore==wiring.RightView.Lens.Position &&
                Math.Abs(line.X1-x1)>1 && Math.Abs(line.X2-x2)<1e-6,"camera isolation on wheel zoom");
            var anchor=wiring.LeftView.Project(new Point3D(-.064,.016,.0185));
            Check(wiring.PortAt(anchor).Key==profile.Hubs[0].Id+"/Motor/0" &&
                (line.TranslatePoint(new Point(line.X1,line.Y1),wiring.LeftView)-anchor).Length<.1,"zoom anchor");
            var leftZoomed=wiring.LeftView.Lens.Position;
            wiring.RightView.RaiseEvent(new System.Windows.Input.MouseWheelEventArgs(System.Windows.Input.Mouse.PrimaryDevice,0,-120) {
                RoutedEvent=System.Windows.Input.Mouse.MouseWheelEvent });
            wiring.UpdateLayout();
            Check(leftZoomed==wiring.LeftView.Lens.Position && rightBefore!=wiring.RightView.Lens.Position &&
                wiring.PartAt(wiring.Anchor(armId))==armId,"robot zoom / mesh hit");
            Console.WriteLine("PASS WPF wheel zoom on both sides, independent camera positions, line reprojection and hit targets");
            var selection=wiring.Selected;
            wiring.SelectLink(null);
            Check(Field<ScrollViewer>(wiring,"LinkInspector").Visibility==Visibility.Collapsed,"deselect");
            line=ConfigureTest.Descendants<System.Windows.Shapes.Line>(wiring).Single();
            var midpoint=line.TranslatePoint(new Point((line.X1+line.X2)/2,(line.Y1+line.Y2)/2),wiring.RightView);
            wiring.Pick(wiring.RightView,midpoint,true);
            Check(wiring.Selected==selection,"line pick");
            Press(wiring,"Disconnect");
            Check(wiring.Model.Bindings.Count==0 && Field<ScrollViewer>(wiring,"LinkInspector").Visibility==Visibility.Collapsed,"delete");
            Console.WriteLine("PASS link inspector, validation, optional resolution, save / reload, line selection and removal");
            wiring.Dirty=false;
            wiring.Close();
            Console.WriteLine("PASS projected motor port, live robot mesh hit, direct part binding and line");
            Console.WriteLine("PASS embedded control/expansion STEP meshes, hub switch and independent WPF cameras");
            await Task.Yield();
        }
    }
}
