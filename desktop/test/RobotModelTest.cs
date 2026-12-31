using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;

namespace Studio
{
    internal static class RobotModelTest
    {
        static readonly CancellationToken none=CancellationToken.None;
        static void Assert(bool value,string reason)
        {
            if (!value) throw new Exception("Robot model: "+reason);
        }

        static void Reject(Action action)
        {
            try { action(); }
            catch (InvalidDataException) { return; }
            catch (IOException) { return; }
            catch (ArgumentException) { return; }
            throw new Exception("Robot model accepted invalid input");
        }

        static async Task Until(Func<bool> condition,string stage)
        {
            for (int i=0;i<400;i++) {
                if (condition()) return;
                await Task.Delay(25);
            }
            throw new Exception("Robot model timeout: "+stage);
        }

        static byte[] Triangle()
        {
            var data=new byte[44];
            using (var w=new BinaryWriter(new MemoryStream(data))) {
                foreach (float x in new float[]{0,0,0,.1f,0,0,0,.2f,0}) w.Write(x);
                w.Write((ushort)0); w.Write((ushort)1); w.Write((ushort)2);
            }
            return data;
        }

        static RobotModel Fixtures(string dir,RobotModelStore store)
        {
            var session=new CadImport.Session();
            string obj=Path.Combine(dir,"part.obj"), stl=Path.Combine(dir,"part.stl");
            File.WriteAllText(obj,"mtllib part.mtl\no axle\nv 0 0 0\nv 10 0 0\nv 10 20 0\nv 0 20 0\nusemtl metal\nf -4 -3 -2 -1\n");
            File.WriteAllText(Path.Combine(dir,"part.mtl"),"newmtl metal\nKd 1 0 0");
            Reject(()=>session.Parse(obj,0,none));
            var part=session.Parse(obj,.01,none);
            Assert(part.Nodes[1].Color=="#FF0000" && part.Nodes[1].Name=="axle" &&
                part.Assets.First().Value.Batches[0].TriangleIndices.Count==6,"OBJ material/triangulation");
            Assert(part.Assets.First().Value==session.Parse(obj,.01,none).Assets.First().Value,"import cache");
            File.WriteAllText(stl,"solid s\nfacet normal 0 0 1\nouter loop\nvertex 0 0 0\nvertex 100 0 0\nvertex 0 100 0\nendloop\nendfacet\nendsolid s");
            var text=session.Parse(stl,.001,none);
            using (var w=new BinaryWriter(File.Create(stl))) {
                w.Write(new byte[80]); w.Write(1); w.Write(new byte[12]);
                foreach (float f in new float[]{0,0,0,100,0,0,0,100,0}) w.Write(f);
                w.Write((ushort)0);
            }
            var binary=session.Parse(stl,.001,none);
            Assert(text.Nodes[1].Asset==binary.Nodes[1].Asset && RobotScene.Build(binary,null).Bounds.SizeX==.1,"binary and ASCII STL");
            Console.WriteLine("PASS CAD OBJ/MTL negative indices, units, cache and ASCII/binary STL");

            string json=@"{'asset':{'version':'2.0'},'scene':0,'scenes':[{'nodes':[0]}],
              'nodes':[{'name':'arm','translation':[0,0.2,0],'children':[1,2]},
                       {'name':'pin','mesh':0,'matrix':[0,2,0,0,-1,0,0,0,0,0,1,0,0.1,0,0,1]},
                       {'name':'wheel','mesh':0,'rotation':[0,0,0.70710678,0.70710678]}],
              'buffers':[{'byteLength':44@}],'bufferViews':[{'buffer':0,'byteLength':36},{'buffer':0,'byteOffset':36,'byteLength':6}],
              'accessors':[{'bufferView':0,'componentType':5126,'count':3,'type':'VEC3'},{'bufferView':1,'componentType':5123,'count':3,'type':'SCALAR'}],
              'materials':[{'pbrMetallicRoughness':{'baseColorFactor':[0,1,0,1]}}],
              'meshes':[{'primitives':[{'attributes':{'POSITION':0},'indices':1,'material':0}]}]}".Replace('\'','"');
            var data=Triangle();
            string gltf=Path.Combine(dir,"car.gltf"), glb=Path.Combine(dir,"car.glb");
            File.WriteAllBytes(Path.Combine(dir,"data.bin"),data);
            File.WriteAllText(gltf,json.Replace("@",",\"uri\":\"data.bin\""));
            var external=session.Parse(gltf,1,none);
            File.WriteAllText(gltf,json.Replace("@",",\"uri\":\"data:application/octet-stream;base64,"+Convert.ToBase64String(data)+"\""));
            var embedded=session.Parse(gltf,1,none);
            byte[] chunk=Encoding.UTF8.GetBytes(json.Replace("@",""));
            using (var w=new BinaryWriter(File.Create(glb))) {
                int length=(chunk.Length+3)&~3;
                w.Write(0x46546c67); w.Write(2); w.Write(28+length+data.Length);
                w.Write(length); w.Write(0x4e4f534a); w.Write(chunk);
                for (int i=chunk.Length;i<length;i++) w.Write((byte)32);
                w.Write(data.Length); w.Write(0x004e4942); w.Write(data);
            }
            var car=session.Parse(glb,1,none);
            using (var cancel=new CancellationTokenSource()) {
                try {
                    new CadImport.Session().Parse(glb,1,cancel.Token,stage=>cancel.Cancel());
                    throw new Exception("In-flight cancellation ignored");
                } catch (OperationCanceledException) { }
            }
            Assert(car.Assets.Count==1 && car.Nodes[2].Asset==external.Nodes[2].Asset &&
                embedded.Nodes[2].Asset==car.Nodes[2].Asset && car.Nodes[2].Color=="#FF00FF00","glTF buffers or material");
            var m=CadImport.Attach(RobotModel.New(),car,false,1,false);
            var arm=m.Nodes.Single(n=>n.Name=="arm");
            var pin=m.Nodes.Single(n=>n.Name=="pin");
            var wheel=m.Nodes.Single(n=>n.Name=="wheel");
            Assert(pin.Parent==arm.Id && arm.Position[1]==200 && Math.Abs(wheel.Rotation[2]-90)<1e-6,"source hierarchy/TRS");
            Point3D p=new Point3D(.1,0,0);
            for (var n=pin;n!=null;n=n.Parent==null ? null : m.Find(n.Parent)) p=n.Local().Transform(p);
            Assert((p-new Point3D(.1,0,.4)).Length<1e-7,"matrix, unit conversion or Y-up");
            Console.WriteLine("PASS CAD GLB and glTF external/base64, indexed instances, matrix, quaternion, hierarchy, color and axes");

            var box=RobotNode.Create("Box","Frame",m.Root.Id);
            box.Size=new[]{360d,320,120};
            box.Position[2]=80;
            m.Nodes.Add(box);
            var cylinder=RobotNode.Create("Cylinder","Hub",box.Id);
            var ball=RobotNode.Create("Sphere","Tip",cylinder.Id);
            m.Nodes.Add(cylinder); m.Nodes.Add(ball);
            var scene=RobotScene.Build(m,null);
            Assert(scene.IsFrozen && scene.Bounds.SizeX>=.36,"mixed preview");
            m.Selected=cylinder.Id;
            cylinder.Position[0]=45;
            var swapped=CadImport.Attach(m,part,true,0,false);
            var replaced=swapped.Find(cylinder.Id);
            Assert(replaced.Kind=="Mesh" && replaced.Asset==part.Nodes[1].Asset && replaced.Name=="Hub" && replaced.Position[0]==45 &&
                replaced.Parent==box.Id && swapped.Find(ball.Id).Parent==cylinder.Id,"replace identity");
            var cycle=m.Copy();
            cycle.Find(box.Id).Parent=ball.Id;
            Reject(()=>cycle.Validate());
            cycle.Find(box.Id).Parent="missing";
            Reject(()=>cycle.Validate());
            var clone=CadImport.Attach(m,binary,false,0,true);
            clone.Remove(clone.Selected);
            Assert(clone.Nodes.Count==m.Nodes.Count && clone.Assets.Count==m.Assets.Count,"append/delete");
            m.Selected=box.Id;
            arm.Expanded=false;
            wheel.Visible=false;
            var entry=store.Save("车体",m,null);
            var read=store.Load(entry,none);
            Assert(read.Selected==box.Id && !read.Find(arm.Id).Expanded && !read.Find(wheel.Id).Visible &&
                read.Find(cylinder.Id).Position[0]==45 && read.Find(pin.Id).Parent==arm.Id,"round trip");
            Assert(RobotScene.Build(read,null).IsFrozen,"loaded visual");
            Reject(()=>store.Save("车体",m,null));
            Reject(()=>store.Load(new ModelEntry { Key=@"..\outside" },none));
            File.WriteAllText(gltf,json.Replace("@",",\"uri\":\"../data.bin\""));
            Reject(()=>session.Parse(gltf,1,none));
            File.WriteAllText(glb,"broken");
            Reject(()=>session.Parse(glb,1,none));
            File.WriteAllText(obj,"v 1 2 3\nf 1 2 3");
            Reject(()=>session.Parse(obj,.001,none));
            try {
                using (var stream=File.Create(stl)) stream.SetLength(CadMesh.Limit/2+1);
                Reject(()=>session.Parse(stl,.001,none));
            } finally { File.Delete(stl); }
            Reject(()=>CadMesh.Budget(CadMesh.Estimate(int.MaxValue,3)));
            try { session.Parse(stl,1,new CancellationToken(true)); throw new Exception("Cancellation ignored"); }
            catch (OperationCanceledException) { }
            Console.WriteLine("PASS CAD primitives, mixed model, stable replacement, invalid trees, persistence, cancellation, corrupt and oversized input");
            return read;
        }

        static void CheckHitArea(Window window,Button button)
        {
            int misses=0;
            for (int y=0;y<button.ActualHeight;y++)
            for (int x=0;x<button.ActualWidth;x++) {
                var point=button.TranslatePoint(new Point(x+.5,y+.5),window);
                var hit=window.InputHitTest(point) as DependencyObject;
                var parent=hit;
                while (parent!=null && parent!=button) parent=VisualTreeHelper.GetParent(parent);
                if (parent==null) misses++;
            }
            Console.WriteLine("Select {0}x{1}, missed {2} points",button.ActualWidth,button.ActualHeight,misses);
            Assert(misses==0 && button.Cursor==System.Windows.Input.Cursors.Hand,"select hit area or cursor");
        }


        static void Click(Button b)
        {
            Assert(b.IsEnabled,"disabled "+b.Content);
            b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }

        internal static async Task Reopen(string[] args)
        {
            var profiles=new ProfileStore(args[3]);
            var store=profiles.Models;
            var entry=store.Resolve(profiles.Active);
            var model=store.Load(entry,none);
            Assert(model.Collisions.Bodies.Count==6 && model.Collisions.Bodies.Single(c=>c.NodeId==model.Selected).Size[0]==24,
                "restarted process lost collision manifest");
            Assert(model.Find(model.Selected).Name=="新零件" && model.Find(model.Selected).Size[0]==48 &&
                !model.Nodes.Single(n=>n.Name=="arm").Expanded,"restored editor state");
            var studio=new StudioWindow(args,confirmConfiguration:message=>true,workspace:new WorkspaceHistory(".",args[3]+".workspace"));
            var window=studio.Window;
            var robot=(ModelVisual3D)((Viewport3D)window.FindName("World")).Children[1];
            var marker=robot.Content;
            window.WindowStartupLocation=WindowStartupLocation.Manual;
            window.Left=SystemParameters.VirtualScreenLeft-3000;
            window.ShowInTaskbar=window.ShowActivated=false;
            window.Show();
            try {
                await Until(()=>robot.Content!=marker,"startup visual");
                Assert(robot.Content.Bounds==RobotScene.Build(model,null).Bounds && studio.Models.Current.Id==entry.Id
                    && entry.Name=="重命名车体","startup geometry and ID");
                Click((Button)window.FindName("CurrentRobotModel"));
                var list=(ItemsControl)window.FindName("ModelsList");
                await Until(()=>list.Items.Count==2,"reopened list");
                window.UpdateLayout();
                Click(ConfigureTest.Descendants<Button>(list).Single(b=>(string)b.Tag=="Delete" && b.IsVisible));
                await Until(()=>list.Items.Count==1,"delete current");
                Assert(robot.Content==marker && studio.Models.Current.BuiltIn && store.Resolve(profiles.Active).BuiltIn,"fallback");
                Console.WriteLine("PASS delete current restores original marker, persisted fallback");
            } finally { window.Close(); }
        }

        static async Task SaveImported(Window window)
        {
            await Task.Yield();
            try {
                var editor=window.OwnedWindows.OfType<RobotModelEditor>().Single();
                editor.Left=SystemParameters.VirtualScreenLeft-3000;
                editor.UpdateLayout();
                var save=ConfigureTest.Descendants<Button>(editor).Single(b=>Equals(b.Content,"保存"));
                await Until(()=>save.IsEnabled,"load imported");
                Click(save);
                await Until(()=>!editor.IsVisible,"save imported");
            } catch (Exception ex) {
                Console.Error.WriteLine(ex);
                Application.Current.Shutdown(1);
                throw;
            }
        }

        static async Task EditModel(Window window,RobotModelStore store,string dir,bool import)
        {
            await Task.Yield(); // Runs within the real editor's ShowDialog dispatcher.
            try {
                var editor=window.OwnedWindows.OfType<RobotModelEditor>().Single();
                editor.Left=SystemParameters.VirtualScreenLeft-3000;
                editor.UpdateLayout();
                Func<string,Button> control=text=>ConfigureTest.Descendants<Button>(editor).Single(b=>Equals(b.Content,text));
                if (import) {
                    editor.ImportFile(Path.Combine(dir,"wheel.obj"),.001,0,true,false);
                    await Until(()=>control("保存").IsEnabled,"editor import");
                    Assert(store.Entries().Any(e=>e.Imported && e.Name=="wheel"),"missing imported resource");
                    editor.Close();
                    return;
                }
                await Until(()=>control("保存").IsEnabled,"load editor");
                Click(control("+ 球体"));
                editor.UpdateLayout();
                var inputs=ConfigureTest.Descendants<TextBox>(editor).ToList();
                inputs.First(b=>b.Text=="球体").Text="新零件";
                inputs.Last(b=>b.Text=="100").Text="48";
                var properties=inputs.SkipWhile(b=>b.Text!="新零件").Skip(1).ToList();
                properties[2].Text="130";
                properties[5].Text="-30";
                properties[6].Text="1.5";
                Click(control("生成碰撞体"));
                await Until(()=>control("保存").IsEnabled,"fit current model");
                await Task.Delay(150);
                var bitmap=new RenderTargetBitmap((int)editor.ActualWidth,(int)editor.ActualHeight,96,96,PixelFormats.Pbgra32);
                bitmap.Render((Visual)editor.Content);
                var png=new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(bitmap));
                using (var output=File.Create(Path.Combine(dir,"editor.png"))) png.Save(output);
                Click(control("保存"));
                await Until(()=>!editor.IsVisible,"save and return");
                var edited=store.Load(editor.Result,none).Nodes.Single(n=>n.Name=="新零件");
                Assert(editor.Result.Name=="车体" && edited.Size[0]==48 &&
                    edited.Position[2]==130 && edited.Rotation[2]==-30 && edited.Scale[0]==1.5,"editor save");
                Console.WriteLine("PASS WPF editor opens model, selects primitive, renames, sizes, saves and returns: "+dir);
            } catch (Exception ex) {
                Console.Error.WriteLine(ex);
                Application.Current.Shutdown(1);
                throw;
            }
        }

        internal static async Task Run(string[] args)
        {
            string dir=Directory.CreateDirectory(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"desktop-check","model-"+Guid.NewGuid().ToString("N"))).FullName;
            string original=Path.Combine(dir,"motion.json");
            File.Copy(args[3],original);
            args[3]=original;
            var profiles=new ProfileStore(original);
            var store=profiles.Models;
            var model=await Task.Run(()=>Fixtures(dir,store));
            string folder=Path.Combine(profiles.LibraryDirectory,"models");
            string manifest=Path.Combine(folder,model.ModelId+".json");
            var originalJson=File.ReadAllText(original);
            var profile=RobotProfile.Parse(originalJson);
            // Legacy name-based profiles are readable without rewriting the launch file.
            var oldFile=Path.Combine(folder,"旧车.json");
            var serializer=new System.Web.Script.Serialization.JavaScriptSerializer();
            var old=serializer.Deserialize<System.Collections.Generic.Dictionary<string,object>>(File.ReadAllText(manifest));
            foreach (string field in new[]{"ModelId","DisplayName","Imported","Collisions"}) old.Remove(field);
            File.WriteAllText(oldFile,serializer.Serialize(old));
            profile.VisualModel="旧车";
            var path=profiles.Managed("CAD");
            profiles.Save(path,profile.Serialize(),null);
            var legacy=store.Resolve(path);
            Assert(CollisionScene.Runtime(store.Load(legacy,none))==null,"Stage 1 did not use legacy chassis");
            Assert(profiles.Active==original && legacy.Id!=model.ModelId && legacy.Name=="旧车","legacy profile");
            var updated=store.Save("改名",store.Load(legacy,none),legacy);
            Assert(updated.Id==legacy.Id && store.Resolve(path).Id==legacy.Id,"legacy rename");
            Reject(()=>store.Delete(legacy,false));
            var duplicate=store.Save("副本",store.Load(updated,none),null);
            Assert(duplicate.Id!=updated.Id && duplicate.Id!=model.ModelId,"save copy reused ID");
            store.Delete(duplicate,false);
            store.Delete(updated,false);
            Console.WriteLine("PASS pre-ID manifest, profile key, rename, stale revision and independent copy");
            bool accept=false;
            int confirmations=0;
            var studio=new StudioWindow(args,confirmConfiguration:message=>{ confirmations++; return accept; },
                workspace:new WorkspaceHistory(".",Path.Combine(dir,"workspace.path")));
            var window=studio.Window;
            window.WindowStartupLocation=WindowStartupLocation.Manual;
            window.Left=SystemParameters.VirtualScreenLeft-3000;
            window.ShowInTaskbar=window.ShowActivated=false;
            window.Show();
            try {
                Func<string,Button> btn=name=>(Button)window.FindName(name);
                await Until(()=>btn("Action").IsEnabled && btn("CurrentRobotModel").IsEnabled,"startup");
                var world=(Viewport3D)window.FindName("World");
                var robot=(ModelVisual3D)world.Children[1];
                var marker=robot.Content;
                var runtime=studio.client;
                var page=(Grid)window.FindName("ModelsHost");
                var list=(ItemsControl)window.FindName("ModelsList");
                var header=(TextBlock)window.FindName("CurrentModelName");
                var notice=(TextBlock)window.FindName("ModelsNotice");
                var status=(TextBlock)window.FindName("RobotModelStatus");
                Func<string,RobotModels.Card> card=key=>list.Items.Cast<RobotModels.Card>().Single(c=>c.Entry.Id==key);
                Func<string,string,Button> command=(key,tag)=>{
                    window.UpdateLayout();
                    var item=list.ItemContainerGenerator.ContainerFromItem(card(key));
                    var button=ConfigureTest.Descendants<Button>(item).Single(b=>(string)b.Tag==tag);
                    Assert(button.IsVisible && button.ActualWidth>0,"hidden "+tag);
                    return button;
                };
                string built=ModelEntry.DefaultId, id=model.ModelId;
                Assert(studio.Models.Current.BuiltIn && header.Text=="默认机器人" && ((Model3DGroup)marker).Children.Count==7,"default car");
                Assert(((Grid)((Grid)window.FindName("ConfigureHost")).Children[0]).FindName("ModelEditor")==null,"old editor");
                Click(btn("CurrentRobotModel"));
                await Until(()=>page.IsEnabled && list.Items.Count==2 && card(id).Preview!=null,"library");
                CheckHitArea(window,command(id,"Select"));
                Assert(!ConfigureTest.Descendants<TextBlock>(list).Any(t=>t.Text.Contains("碰撞") || t.Text=="系统内置"),"card hints");
                Assert(!studio.HandleTab(page,false) && card(built).Preview!=null && card(built).ManageVisibility==Visibility.Collapsed,"default preview and tab");
                Reject(()=>store.Delete(card(built).Entry,true));
                File.WriteAllText(Path.Combine(dir,"wheel.obj"),"v 0 0 0\nv 75 0 0\nv 0 125 0\nf 1 2 3\n");
                var importing=EditModel(window,store,dir,true);
                Click(btn("ModelEditor"));
                await importing;
                await Until(()=>page.IsEnabled && list.Items.Count==3 && list.Items.Cast<RobotModels.Card>().All(c=>c.Preview!=null),"import card");
                string imported=store.Entries().Single(e=>e.Imported).Id;
                Assert(robot.Content==marker && store.Resolve(original).BuiltIn,"import selected a model");
                await Task.Delay(160);
                window.UpdateLayout();
                var image=new RenderTargetBitmap((int)page.ActualWidth,(int)page.ActualHeight,96,96,PixelFormats.Pbgra32);
                image.Render(page);
                var encoder=new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(image));
                using (var output=File.Create(Path.Combine(dir,"library.png"))) encoder.Save(output);
                using (File.Open(Path.Combine(folder,"write.lock"),FileMode.Open,FileAccess.Write,FileShare.None)) {
                    Click(command(imported,"Select"));
                    await Until(()=>page.IsEnabled && notice.Text.Contains("失败"),"blocked selection write");
                    Assert(robot.Content==marker && header.Text=="默认机器人" && store.Resolve(original).BuiltIn,"failed persistence changed selection");
                }
                Click(command(imported,"Select"));
                await Until(()=>page.IsEnabled && header.Text=="wheel","select imported");
                CheckHitArea(window,command(built,"Select"));
                Assert(store.Resolve(original).Id==imported && robot.Content!=marker,"import selection");
                Click(command(built,"Select"));
                await Until(()=>page.IsEnabled && robot.Content==marker,"default reselect");
                var promote=SaveImported(window);
                Click(command(imported,"Edit"));
                await promote;
                await Until(()=>page.IsEnabled && !card(imported).Entry.Imported,"promote to saved");
                Assert(robot.Content==marker && store.Resolve(original).BuiltIn,"save activated model");
                Click(command(id,"Select"));
                await Until(()=>page.IsEnabled && header.Text=="车体","select saved");
                var before=robot.Content;
                var editing=EditModel(window,store,dir,false);
                Click(command(id,"Edit"));
                await editing;
                await Until(()=>page.IsEnabled && card(id).Preview!=null,"editor return");
                Assert(store.Load(studio.Models.Current,none).Collisions.Bodies.Count(c=>c.Enabled)==6,"current save lost colliders");
                Assert(studio.Models.Current.Id==id && robot.Content!=before && robot.Content.IsFrozen && studio.Models.Open,"current edit");
                Click(command(id,"Rename"));
                window.UpdateLayout();
                var rename=ConfigureTest.Descendants<TextBox>(list).Single(t=>t.IsVisible);
                string longName=new string('车',70);
                rename.Text=longName;
                Click(command(id,"SaveName"));
                await Until(()=>page.IsEnabled && header.Text==longName,"long name");
                Click(btn("ModelsBack"));
                window.Width=1020;
                window.UpdateLayout();
                Assert(header.ActualWidth>0 && header.ActualWidth<=144 && header.TextTrimming==TextTrimming.CharacterEllipsis &&
                    btn("CurrentRobotModel").ToolTip.ToString().Contains(longName),"long name broke header");
                Click(btn("CurrentRobotModel"));
                await Until(()=>page.IsEnabled && list.Items.Count==3,"narrow library");
                Click(command(id,"Rename"));
                window.UpdateLayout();
                rename=ConfigureTest.Descendants<TextBox>(list).Single(t=>t.IsVisible);
                rename.Text="重命名车体";
                Click(command(id,"SaveName"));
                await Until(()=>page.IsEnabled && header.Text=="重命名车体","rename");
                Assert(store.Resolve(original).Id==id && File.ReadAllText(original)==originalJson,"rename changed identity or profile");
                Click(btn("ModelsBack"));
                Assert(!studio.Models.Open && new ProfileStore(original).Active==original,"model selection changed hardware");
                Console.WriteLine("PASS default, previews, independent import/save/select, failed write, edit, long name, navigation and Tab");
                await Until(()=>btn("EditField").IsEnabled,"field edit available");
                var currentVisual=robot.Content;
                Click(btn("EditField"));
                Click(btn("EditPose"));
                ((TextBox)window.FindName("StartX")).Text="80";
                await Until(()=>btn("EditSave").IsEnabled,"custom model pose");
                Assert(robot.Content==currentVisual && Math.Abs(robot.Transform.Value.OffsetX-.08)<1e-8,"custom preview");
                Click(btn("EditSave"));
                Click(btn("EditExit"));
                Assert(studio.Editor.SavedStart[0]==80,"custom start lost");
                var mounted=store.Load(studio.Models.Current,none);
                WiringDriveTest.AddWheels(mounted);
                store.Save(studio.Models.Current.Name,mounted,studio.Models.Current);
                Click(btn("CurrentRobotModel"));
                await Until(()=>page.IsEnabled && list.Items.Count==3,"pose library");
                Click(command(built,"Select"));
                await Until(()=>page.IsEnabled && robot.Content==marker,"default start");
                Assert(studio.Editor.SavedStart[0]==0,"shared start between models");
                Click(command(id,"Select"));
                await Until(()=>page.IsEnabled && studio.Models.Current.Id==id,"reselect model start");
                Click(btn("ModelsBack"));
                Assert(studio.Editor.SavedStart[0]==80,"model start not restored");
                Click(btn("EditField"));
                Click(btn("EditPose"));
                Click(btn("EditDefaults"));
                await Until(()=>btn("EditSave").IsEnabled,"default restored");
                Click(btn("EditSave"));
                Click(btn("EditExit"));
                Console.WriteLine("PASS selected CAD preview and independent model-ID start poses");
                var modes=(ComboBox)window.FindName("Modes");
                modes.SelectedItem=modes.Items.Cast<Mode>().Single(x=>x.className=="fixture.MotionFeedback");
                await Until(()=>btn("StationInit").IsEnabled,"select");
                Click(btn("Action"));
                await Until(()=>btn("StationStart").IsEnabled,"init");
                Click(btn("Action"));
                await Until(()=>runtime.LastCompletedTick>10 && Math.Abs(robot.Transform.Value.OffsetX)>1e-7,"live motion");
                var ticks=runtime.LastCompletedTick;
                var body=robot.Transform;
                Click(btn("CurrentRobotModel"));
                await Until(()=>page.IsEnabled && list.Items.Count==3,"library while running");
                Click(command(built,"Select"));
                await Until(()=>page.IsEnabled && robot.Content==marker,"live default");
                Click(command(id,"Select"));
                await Until(()=>page.IsEnabled && robot.Content!=marker,"live saved");
                Click(btn("ModelsBack"));
                Assert(runtime==studio.client && robot.Transform==body && runtime.LastCompletedTick>=ticks,"live switch reset");
                var visual=robot.Content;
                var transform=robot.Transform.Value;
                await Until(()=>transform!=robot.Transform.Value,"pose changes");
                Thread.Sleep(100);
                var pose=runtime.Latest.pose;
                studio.dashboard.Viewport.Update(pose);
                var origin=robot.Transform.Transform(new Point3D(.1,0,0));
                Assert(Math.Abs(origin.X-pose.xMm/1000-.1*Math.Cos(pose.headingRad))<1e-8 &&
                    Math.Abs(origin.Y-pose.yMm/1000-.1*Math.Sin(pose.headingRad))<1e-8 && Math.Abs(pose.headingRad)>1e-6 &&
                    robot.Content==visual && studio.client==runtime,"field pose");
                Click(btn("Stop"));
                await Until(()=>((TextBlock)window.FindName("ModeState")).Text=="STOPPED","stop");
                string recording=Path.Combine(dir,"switches.jsonl");
                studio.SaveReplay(recording);
                var frames=File.ReadAllLines(recording);
                Assert(frames[0].Contains("\"bodies\":[[") && frames.Count(line=>line.Contains("\"cmd\":\"collisions\""))==2,
                    "current model or live collision switches missing from recording");
                Console.WriteLine("PASS live model swaps with same Java MotionFeedback runtime and transform, XY translation and CCW heading");
                string mesh=Path.Combine(folder,"meshes",model.Assets.First().Key+".rtm");
                var oversize=RobotModel.New();
                var bar=RobotNode.Create("Box","invalid span",oversize.Root.Id);
                bar.Size[0]=4000;
                oversize.Nodes.Add(bar);
                var blocked=store.Save("oversize",CollisionModel.Generate(oversize,"All","Fast",true,none),null);
                Click(btn("CurrentRobotModel"));
                await Until(()=>page.IsEnabled && list.Items.Count==4 && card(imported).Preview!=null && card(id).Preview!=null,"second open");
                Click(command(blocked.Id,"Select"));
                await Until(()=>page.IsEnabled && notice.Text.Contains("重叠"),"reject overlap");
                Assert(studio.Models.Current.Id==id && store.Resolve(original).Id==id && robot.Content==visual,
                    "rejected geometry changed the active model");
                store.Delete(blocked,false);
                Click(btn("ModelsBack"));
                Click(btn("CurrentRobotModel"));
                await Until(()=>page.IsEnabled && list.Items.Count==3,"refresh after rejection");
                Console.WriteLine("PASS Stage 1 compatibility, current edit, Java-bound live switches and overlap rejection with unchanged ID, file and visual");
                var field=studio.dashboard.Viewport.Field;
                var poseMatrix=robot.Transform.Value;
                Click(command(imported,"Select"));
                await Until(()=>page.IsEnabled && studio.Models.Current.Id==imported,"switch after stop");
                var previous=robot.Content;
                File.Move(mesh,mesh+".missing");
                Click(command(id,"Select"));
                await Until(()=>page.IsEnabled && notice.Text.Contains("失败"),"reject missing asset");
                Assert(robot.Content==previous && header.Text=="wheel" && store.Resolve(original).Id==imported,"failed switch");
                File.Copy(mesh+".missing",mesh);
                Click(command(id,"Select"));
                await Until(()=>page.IsEnabled && studio.Models.Current.Id==id,"switch after repair");
                Assert(field!=null && field==studio.dashboard.Viewport.Field && poseMatrix==robot.Transform.Value && studio.client==runtime,"field/pose/runtime reset");
                visual=robot.Content;
                Click(command(imported,"Delete"));
                Assert(confirmations==1 && store.Entries().Length==2,"cancel deletion");
                accept=true;
                Click(command(imported,"Delete"));
                await Until(()=>page.IsEnabled && list.Items.Count==2,"delete inactive");
                Assert(robot.Content==visual,"inactive deletion changed visual");
                Click(btn("ModelsBack"));
                File.Delete(mesh);
                studio.Models.Restore();
                await Until(()=>status.Text.Contains("失败"),"missing mesh diagnostic");
                Assert(robot.Content==visual,"failure replaced robot");
                File.WriteAllText(mesh,"corrupt");
                Reject(()=>store.Load(studio.Models.Current,none));
                var valid=File.ReadAllBytes(manifest);
                File.WriteAllText(manifest,"{\"Version\":999}");
                Reject(()=>store.Load(studio.Models.Current,none));
                File.WriteAllBytes(manifest,valid);
                File.Copy(mesh+".missing",mesh,true);
                Console.WriteLine("PASS fixed pose and field, cancel/delete inactive, missing/corrupt mesh and incompatible version");
            } finally { window.Close(); }
            // The only GLB was deliberately corrupted above. A new process must
            // restore from the portable library with no in-memory import cache.
            string argsLine=String.Join(" ",args.Select(a=>"\""+a+"\""))+" --robot-reopen";
            using (var child=Process.Start(new ProcessStartInfo(typeof(RobotModelTest).Assembly.Location,argsLine)
                { UseShellExecute=false,CreateNoWindow=true })) {
                if (!await Task.Run(()=>child.WaitForExit(25000))) {
                    child.Kill();
                    throw new Exception("Robot model restart timed out");
                }
                Assert(child.ExitCode==0,"restart");
            }
            Console.WriteLine("PASS new desktop process restores selection and transforms without source CAD, delete current restores built-in model");
        }
    }
}
