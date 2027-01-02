using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;

namespace Studio
{
    internal static class MecanumCheck
    {
        static void Capture(RobotModel m,string path)
        {
            var view=new Viewport3D { Camera=new OrthographicCamera(new Point3D(.76,-1,.62),
                new Vector3D(-.76,1,-.54),new Vector3D(0,0,1),.71) };
            view.Children.Add(new ModelVisual3D { Content=new AmbientLight(Color.FromRgb(125,137,153)) });
            view.Children.Add(new ModelVisual3D { Content=new DirectionalLight(Colors.White,new Vector3D(-.4,.5,-1)) });
            view.Children.Add(new ModelVisual3D { Content=RobotScene.Visual(m) });
            var grid=new Grid { Background=new SolidColorBrush(Color.FromRgb(25,37,53)) };
            grid.Children.Add(view);
            grid.Measure(new Size(1200,800)); grid.Arrange(new Rect(0,0,1200,800)); grid.UpdateLayout();
            var bitmap=new RenderTargetBitmap(1200,800,96,96,PixelFormats.Pbgra32);
            bitmap.Render(grid);
            var png=new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bitmap));
            using (var file=File.Create(path)) png.Save(file);
        }

        internal static void Check(string original,string output)
        {
            Directory.CreateDirectory(output);
            var serializer=new JavaScriptSerializer();
            var old=serializer.Deserialize<RobotModel>(File.ReadAllText(original));
            var store=MecanumStand.Library();
            var model=store.Load(store.DefaultEntry(),CancellationToken.None);
            var factory=DefaultRobotTemplate.Create(CancellationToken.None);
            foreach (var m in new[]{model,factory}) {
                var wheels=m.Nodes.Where(n=>n.Kind=="Mecanum").ToList();
                RobotModel.Require(wheels.Count==4 && (m==factory ? m.Nodes.Count(n=>n.Name.StartsWith("REV-41-1762"))==4 : m.Nodes.Count==8 && m.Collisions.Bodies.Count==7),"Unexpected template");
                int wrong=0;
                foreach (var n in wheels) {
                    var matrix=m.World(n.Id);
                    var axis=WheelCad.Upper(n,matrix);
                    RobotModel.Require(MecanumInstall.Correct(m,n) && Math.Abs(matrix.OffsetZ-.048)<1e-6 &&
                        Math.Abs(matrix.OffsetY)-n.Wheel.Width/2000>.155 &&
                        m.Collisions.Bodies.Single(c=>c.NodeId==n.Id).Type=="Cylinder","Bad mounting");
                    Console.WriteLine("{0} {1} {2} {3}",n.Id,n.Wheel.Variant,matrix.Transform(new Point3D()),axis);
                    var trial=n.Copy();
                    trial.Wheel.Set(trial,matrix.OffsetY>0 ? WheelCad.Left : WheelCad.Right);
                    if (!MecanumInstall.Correct(m,trial)) wrong++;
                }
                RobotModel.Require(wrong==2,"Expected same-side assignment to fail on both rear wheels");
            }
            foreach (var n in old.Nodes) {
                var now=model.Find(n.Id).Copy();
                now.Physics=n.Physics;
                RobotModel.Require(now.Parent==n.Parent && (now.Wheel!=null ?
                    n.Position.Take(2).SequenceEqual(now.Position.Take(2)) :
                    serializer.Serialize(n)==serializer.Serialize(now)),"Part drift "+n.Name);
            }
            RobotModel.Require(serializer.Serialize(old.Bindings)==serializer.Serialize(model.Bindings),"Bindings changed");
            var animated=new WheelVisual(model,RobotScene.Build(model,null));
            var body=(Model3DGroup)animated.Root.Children[0];
            var outputs=model.Bindings.ToDictionary(b=>b.NodeId,b=>0d);
            var wheelNodes=model.Nodes.Where(n=>n.Wheel!=null).ToList();
            foreach (var n in wheelNodes) {
                outputs[n.Id]=31;
                animated.Update(outputs);
                for (int i=0;i<4;i++) {
                    var actual=body.Children[i+1].Transform.Value;
                    var baseline=wheelNodes[i].Local();
                    RobotModel.Require((actual!=baseline)==(n==wheelNodes[i]) &&
                        (actual.Transform(new Point3D())-baseline.Transform(new Point3D())).Length<1e-8,"Independent spin");
                }
                outputs[n.Id]=0;
            }
            Console.WriteLine("PASS H independent WPF rotation on all four existing binding targets");
            var copy=new ProfileStore(null,false,Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"))).Models;
            var entry=copy.Save(copy.Default.Name,model.Copy(),null);
            var reload=copy.Load(entry,CancellationToken.None);
            RobotModel.Require(serializer.Serialize(reload.Nodes)==serializer.Serialize(model.Nodes) &&
                serializer.Serialize(reload.Bindings)==serializer.Serialize(model.Bindings),"Persistence");
            var loads=RobotModelEditor.ProbeLoads(MecanumStand.Build(reload,false,0,0).Json);
            RobotModel.Require(loads.Count==4 && wheelNodes.All(n=>loads[n.Id]>0),"Editor probe");
            Console.WriteLine("PASS editor contact probe "+String.Join(", ",loads.Values));
            Capture(old,Path.Combine(output,"before.png"));
            Capture(model,Path.Combine(output,"after.png"));
            Console.WriteLine("PASS CAD installation, negative layout, node identity, binding identity and disk round trip");
        }
    }
}
