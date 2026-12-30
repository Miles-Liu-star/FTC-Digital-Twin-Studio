using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;

namespace Studio
{
    // Real WPF controls, dispatcher, meshes and manifest store. Use an isolated
    // model library so these edits cannot change the user's active robot.
    internal static class CollisionEditorTest
    {
        static void Check(bool condition,string reason)
        {
            if (!condition) throw new Exception("Collision editor: "+reason);
        }

        static async Task Wait(Func<bool> ready,string reason)
        {
            for (int i=0;i<400;i++) {
                if (ready()) return;
                await Task.Delay(25);
            }
            throw new Exception("Collision editor timeout: "+reason);
        }

        static IEnumerable<TreeViewItem> Rows(ItemsControl parent)
        {
            foreach (var child in parent.Items.Cast<TreeViewItem>()) {
                yield return child;
                foreach (var item in Rows(child)) yield return item;
            }
        }

        static void Click(ButtonBase button)
        {
            Check(button.IsEnabled && button.IsVisible,"inaccessible "+button.Content);
            var toggle=button as CheckBox;
            if (toggle!=null) toggle.IsChecked=!toggle.IsChecked;
            button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        }

        static RobotModelEditor Open(RobotModelStore store,ModelEntry entry)
        {
            Grid page;
            using (var stream=typeof(CollisionEditorTest).Assembly.GetManifestResourceStream("ConfigureRobot.xaml"))
                page=(Grid)XamlReader.Load(stream);
            var editor=new RobotModelEditor(null,page.Resources,store,ModelEntry.DefaultId,entry,store.Entries()) {
                WindowStartupLocation=WindowStartupLocation.Manual, Left=SystemParameters.VirtualScreenLeft-3000,
                ShowInTaskbar=false, ShowActivated=false
            };
            editor.Show();
            editor.UpdateLayout();
            return editor;
        }

        static Button Button(RobotModelEditor editor,string label)
        {
            return ConfigureTest.Descendants<Button>(editor).Single(b=>Equals(b.Content,label));
        }

        static async Task Generate(RobotModelEditor editor,int scope)
        {
            var choice=ConfigureTest.Descendants<ComboBox>(editor).Single(x=>x.Name=="GenerateScope");
            choice.SelectedIndex=scope;
            var button=Button(editor,"生成碰撞体");
            Click(button);
            await Wait(()=>button.IsEnabled,"generate scope "+scope);
            editor.UpdateLayout();
        }

        static RobotModel LargeModel()
        {
            var model=RobotModel.New();
            var group=RobotNode.Create("Group","parts",model.Root.Id);
            group.Expanded=false;
            model.Nodes.Add(group);
            for (int i=0;i<=CollisionModel.MaxBodies;i++)
                model.Nodes.Add(RobotNode.Create("Box","part "+i,group.Id));
            const int width=257;
            var vertices=new List<Point3D>();
            var faces=new List<int>();
            for (int y=0;y<width;y++) for (int x=0;x<width;x++) {
                int i=vertices.Count;
                vertices.Add(new Point3D(.001*x,.001*y,.002*Math.Sin(.1*x)*Math.Cos(.1*y)));
                if (x>0 && y>0) faces.AddRange(new[]{i-width-1,i-width,i,i-width-1,i,i-1});
            }
            var mesh=CadMesh.Encode(vertices,faces,0,CancellationToken.None);
            var node=RobotNode.Create("Mesh","panel",model.Root.Id);
            node.Asset=mesh.Key;
            model.Assets.Add(mesh.Key,mesh);
            model.Nodes.Add(node);
            model.Selected=node.Id;
            var keep=Collider.Create(model.Root.Id,"Box","keep");
            keep.Source=CollisionModel.Source(model,model.Root.Id);
            model.Collisions.Bodies.Add(keep);
            return model;
        }

        internal static async Task Run()
        {
            string dir=Directory.CreateDirectory(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "desktop-check","colliders-"+Guid.NewGuid().ToString("N"))).FullName;
            var store=new ProfileStore(null,false,dir).Models;
            var model=RobotModel.New();
            var group=RobotNode.Create("Group","frame",model.Root.Id);
            var box=RobotNode.Create("Box","same",group.Id);
            var ball=RobotNode.Create("Sphere","same",group.Id);
            var wheel=RobotNode.Create("Cylinder","wheel",model.Root.Id);
            ball.Position[1]=180; wheel.Position[0]=-180;
            model.Nodes.AddRange(new[]{group,box,ball,wheel});
            model.Selected=box.Id;
            var editor=Open(store,store.Save("Fitting",model,null));
            var save=Button(editor,"保存");
            var summary=ConfigureTest.Descendants<TextBlock>(editor).Single(x=>x.Name=="CollisionStatus");
            await Wait(()=>save.IsEnabled && summary.Text.Contains("尚未配置"),"legacy status");
            var tree=ConfigureTest.Descendants<TreeView>(editor).Single();
            Func<IEnumerable<TreeViewItem>> bodies=()=>Rows(tree).Where(item=>item.Tag is Collider);
            Func<string,ComboBox> choice=name=>ConfigureTest.Descendants<ComboBox>(editor).Single(x=>x.Name==name);
            var view=choice("CollisionView");
            var layers=ConfigureTest.Descendants<Viewport3D>(editor).ToArray();
            Check(layers.Length==3 && layers.All(v=>v.Camera==layers[0].Camera),"layers do not share a camera");
            Func<int,Model3DGroup> scene=i=>(Model3DGroup)((ModelVisual3D)layers[i].Children.Last()).Content;
            Check(view.SelectedIndex==0 && choice("GenerateMode").SelectedIndex==1,"initial view or mode");
            await Generate(editor,1);
            Check(bodies().Count()==1 && ((Collider)bodies().Single().Tag).NodeId==box.Id,"selected node by ID");
            await Wait(()=>view.SelectedIndex==2 && !scene(0).Bounds.IsEmpty && scene(1).Children.Count==2,"combined view");
            view.SelectedIndex=1;
            await Wait(()=>scene(0).Bounds.IsEmpty && scene(1).Children.Count==2,"collider fill + outline");
            bodies().Single().IsSelected=true;
            editor.UpdateLayout();
            var fitted=(Collider)bodies().Single().Tag;
            var fields=ConfigureTest.Descendants<TextBox>(editor).SkipWhile(b=>b.Text!=fitted.Name).Take(10).ToList();
            fields[0].Text="front rail";
            fields[1].Text="90";
            fields[6].Text="90";
            fields[7].Text="-1";
            Check(fields[7].Background==Brushes.MistyRose && fitted.Size[0]>0,"invalid size changed draft");
            fields[7].Text="150";
            await Wait(()=>scene(2).Children.Count==2 && Math.Abs(scene(2).Children[0].Bounds.SizeY-.15)<1e-6 &&
                Math.Abs(scene(2).Children[0].Bounds.X-.04)<1e-6,"live rotation, size and position");
            var fill=(DiffuseMaterial)((GeometryModel3D)scene(2).Children[0]).Material;
            var color=((SolidColorBrush)fill.Brush).Color;
            Check(color.A<255 && color.R>color.B,"selected translucent highlight");
            var visible=ConfigureTest.Descendants<CheckBox>(editor).Single(b=>b.Name=="ColliderVisible");
            Click(visible);
            await Wait(()=>scene(2).Bounds.IsEmpty,"hidden preview");
            Check(fitted.Enabled && !fitted.Visible,"visibility changed collision state");
            Click(visible);
            view.SelectedIndex=0;
            await Wait(()=>!scene(0).Bounds.IsEmpty && scene(0).Bounds.SizeX>.25 && scene(1).Bounds.IsEmpty,"visual view");
            await Generate(editor,2);
            Check(bodies().Count()==2 && bodies().Any(b=>((Collider)b.Tag).NodeId==ball.Id),"selected group");
            await Generate(editor,3);
            Check(bodies().Count()==3 && bodies().Any(b=>((Collider)b.Tag).NodeId==wheel.Id),"unconfigured nodes");
            choice("ColliderType").SelectedIndex=3;
            Click(Button(editor,"添加碰撞体"));
            editor.UpdateLayout();
            Check(((Collider)((TreeViewItem)tree.SelectedItem).Tag).Type=="Capsule","capsule creation");
            Click(Button(editor,"删除所选碰撞体"));
            Check(bodies().Count()==3,"collider deletion");
            choice("ColliderType").SelectedIndex=4;
            Click(Button(editor,"添加碰撞体"));
            editor.UpdateLayout();
            Click(ConfigureTest.Descendants<CheckBox>(editor).Single(b=>b.Name=="ColliderEnabled"));
            var manual=(Collider)((TreeViewItem)tree.SelectedItem).Tag;
            Check(!manual.Enabled && manual.Visible,"enable changed visibility");
            var vertices=ConfigureTest.Descendants<Expander>(editor).Single();
            vertices.IsExpanded=true;
            editor.UpdateLayout();
            var hull=ConfigureTest.Descendants<TextBox>(editor).Single(t=>t.Name=="HullVertices");
            var before=manual.Hull;
            hull.Text="0 0 0\n0 10 0\n10 10 0\n10 0 0";
            Click(save);
            Check(hull.Background==Brushes.MistyRose && manual.Hull==before && editor.IsVisible && save.IsEnabled,
                "planar hull accepted or lost previous data");
            hull.Text="-40 -40 -40\n40 -40 -40\n40 40 -40\n-40 40 -40\n0 0 60";
            Check(manual.Hull.Last()==60 && manual.Hull[0]==-40,"valid hull rejected");
            choice("GenerateMode").SelectedIndex=2;
            await Generate(editor,0);
            Check(bodies().Count()==4 && bodies().Any(item=>((Collider)item.Tag).Id==manual.Id),"manual fit lost or duplicate");
            await Wait(()=>scene(1).Children.Count==6 && scene(2).Children.Count==2 && summary.Text.Contains("3/4"),"compound view");
            editor.UpdateLayout();
            var bitmap=new RenderTargetBitmap((int)editor.ActualWidth,(int)editor.ActualHeight,96,96,PixelFormats.Pbgra32);
            bitmap.Render((Visual)editor.Content);
            var png=new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bitmap));
            using (var file=File.Create(Path.Combine(dir,"collision-editor.png"))) png.Save(file);
            Click(save);
            await Wait(()=>!editor.IsVisible,"save");
            var saved=new ProfileStore(null,false,dir).Models.Load(editor.Result,CancellationToken.None);
            var edited=saved.Collisions.Bodies.Single(c=>c.Id==fitted.Id);
            Check(edited.Edited && edited.Name=="front rail" && edited.Size[0]==150 && edited.Position[0]==90 &&
                edited.Rotation[2]==90 && edited.NodeId==box.Id && saved.Collisions.Mode=="Accurate","edited fit overwritten");
            Check(saved.Collisions.Bodies.Single(c=>c.Id==manual.Id).Hull.SequenceEqual(manual.Hull) &&
                CollisionScene.Runtime(saved).Length==3,"hull or enabled state lost");
            editor=Open(store,editor.Result);
            tree=ConfigureTest.Descendants<TreeView>(editor).Single();
            await Wait(()=>Button(editor,"保存").IsEnabled && bodies().Count()==4,"reopen edited set");
            var replaceEdited=ConfigureTest.Descendants<CheckBox>(editor).Single(c=>c.Name=="OverwriteEdited");
            Click(replaceEdited);
            await Generate(editor,0);
            var fresh=bodies().Select(row=>(Collider)row.Tag).ToList();
            Check(fresh.Count==4 && fresh.Single(c=>c.Id==fitted.Id).Size[0]==100 &&
                fresh.Single(c=>c.Id==manual.Id).Hull.SequenceEqual(manual.Hull) &&
                replaceEdited.IsChecked==false,"explicit overwrite or manual preservation");
            Click(Button(editor,"保存"));
            await Wait(()=>!editor.IsVisible,"save explicit refit");
            Console.WriteLine("PASS WPF collision editor, four scopes, three views, live fitting, independent visibility, manual edit/save/reload: "+dir);

            editor=Open(store,null);
            string obj=Path.Combine(dir,"solid.obj");
            File.WriteAllText(obj,"v 0 0 0\nv 0 100 0\nv 100 0 0\nv 0 0 100\nf 1 2 3\nf 1 4 2\nf 1 3 4\nf 2 4 3\n");
            editor.ImportFile(obj,.001,0,true,false);
            await Wait(()=>Button(editor,"保存").IsEnabled,"automatic import");
            var imported=store.Load(store.Entries().Single(e=>e.Imported),CancellationToken.None);
            Check(imported.Collisions.Bodies.Count>0 && imported.Collisions.Bodies.All(c=>c.Method=="Auto"),"import missing fit");
            editor.Close();

            editor=Open(store,null);
            tree=ConfigureTest.Descendants<TreeView>(editor).Single();
            summary=ConfigureTest.Descendants<TextBlock>(editor).Single(t=>t.Name=="CollisionStatus");
            ConfigureTest.Descendants<TextBox>(editor).Single(t=>t.Name=="ModelName").Text="primitive";
            Click(Button(editor,"+ 长方体"));
            await Wait(()=>summary.Text.Contains("1/1"),"new primitive collider");
            editor.UpdateLayout();
            var generated=(Collider)bodies().Single().Tag;
            Check(generated.Type=="Box" && generated.Method=="Auto" && generated.Source!=null,"primitive method or source");
            ConfigureTest.Descendants<TextBox>(editor).First(t=>t.Text=="100").Text="143";
            await Wait(()=>summary.Text.Contains("已变更"),"size change notification");
            var overwrite=ConfigureTest.Descendants<CheckBox>(editor).Single(t=>t.Name=="OverwriteAuto");
            Click(overwrite);
            await Generate(editor,0);
            Check(((Collider)bodies().Single().Tag).Size[0]==100,"unchecked overwrite ignored");
            Click(overwrite);
            await Generate(editor,0);
            Check(((Collider)bodies().Single().Tag).Size[0]==143,"stale size after regeneration");
            Click(Button(editor,"保存"));
            await Wait(()=>!editor.IsVisible,"save generated primitive");

            var large=await Task.Run(()=>LargeModel());
            var keep=large.Collisions.Bodies.Single();
            editor=Open(store,await Task.Run(()=>store.Save("Limit",large,null)));
            save=Button(editor,"保存");
            await Wait(()=>save.IsEnabled && ConfigureTest.Descendants<TextBlock>(editor)
                .Any(t=>t.Name=="CollisionStatus" && t.Text.Contains("1/1")),"large assembly");
            tree=ConfigureTest.Descendants<TreeView>(editor).Single();
            choice("GenerateScope").SelectedIndex=1;
            Click(Button(editor,"生成碰撞体"));
            await Task.Delay(5); // Resume via dispatcher while the worker is processing the mesh.
            Check(!save.IsEnabled,"generation did not leave UI thread");
            Click(Button(editor,"取消操作"));
            await Wait(()=>save.IsEnabled && ConfigureTest.Descendants<TextBlock>(editor).Any(t=>t.Text.Contains("已取消")),"cancel");
            Check(((Collider)bodies().Single().Tag).Id==keep.Id,"cancel replaced valid collider");
            await Generate(editor,0);
            Check(((Collider)bodies().Single().Tag).Id==keep.Id &&
                ConfigureTest.Descendants<TextBlock>(editor).Any(t=>t.Text.Contains("失败")),"over-budget generation exposed partial result");
            editor.Close();
            Console.WriteLine("PASS OBJ and primitive auto-fit, stale dimensions, overwrite toggle, responsive WPF cancellation on 131072 triangles, 513-box failure rollback");
        }
    }
}
