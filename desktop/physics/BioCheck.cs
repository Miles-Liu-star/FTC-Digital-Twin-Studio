using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;

namespace Studio
{
    internal static class BioCheck
    {
        static void Capture(RobotModel m,string path,Vector3D dir,Vector3D up)
        {
            var visual=RobotScene.Visual(m);
            var b=visual.Bounds;
            var center=b.Location+new Vector3D(b.SizeX,b.SizeY,b.SizeZ)*.5;
            dir.Normalize();
            var right=Vector3D.CrossProduct(dir,up);
            right.Normalize();
            up=Vector3D.CrossProduct(right,dir);
            Func<Vector3D,double> span=v=>Math.Abs(v.X*b.SizeX)+Math.Abs(v.Y*b.SizeY)+Math.Abs(v.Z*b.SizeZ);
            var view=new Viewport3D { Camera=new OrthographicCamera(center+dir*2,-dir,up,Math.Max(span(right),span(up)*1.25)*1.06) };
            view.Children.Add(new ModelVisual3D { Content=new AmbientLight(Color.FromRgb(140,147,158)) });
            view.Children.Add(new ModelVisual3D { Content=new DirectionalLight(Colors.White,new Vector3D(-.5,.7,-1)) });
            view.Children.Add(new ModelVisual3D { Content=new DirectionalLight(Color.FromRgb(90,85,78),new Vector3D(.3,-1,.2)) });
            view.Children.Add(new ModelVisual3D { Content=visual });
            var grid=new Grid { Background=new SolidColorBrush(Color.FromRgb(225,232,239)) };
            grid.Children.Add(view);
            grid.Measure(new Size(1500,1200)); grid.Arrange(new Rect(0,0,1500,1200)); grid.UpdateLayout();
            var bitmap=new RenderTargetBitmap(1500,1200,96,96,PixelFormats.Pbgra32);
            bitmap.Render(grid);
            var png=new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bitmap));
            using (var file=File.Create(path)) png.Save(file);
        }

        internal static RobotModel Subset(RobotModel m,params string[] names)
        {
            var copy=m.Copy();
            foreach (var n in copy.Nodes.Where(n=>n.Parent==copy.Root.Id)) n.Visible=names.Contains(n.Name);
            return copy;
        }

        // Import a deliberately faceted test flywheel in mm through the editor path.
        internal static RobotModel Swap(RobotModel m,string directory)
        {
            var path=Path.Combine(directory,"flywheel-test.obj");
            using (var writer=new StreamWriter(path)) {
                for (int i=0;i<24;i++) {
                    double a=i*Math.PI/6;
                    writer.WriteLine(String.Format(System.Globalization.CultureInfo.InvariantCulture,
                        "v {0} {1} {2}",38*Math.Cos(a),38*Math.Sin(a),i<12 ? -38 : 38));
                }
                for (int i=1;i<=12;i++) {
                    int j=i%12+1;
                    writer.WriteLine("f {0} {1} {2} {3}",i,j,j+12,i+12);
                    if (i>1 && i<12) {
                        writer.WriteLine("f 1 {0} {1}",j,i);
                        writer.WriteLine("f 13 {0} {1}",i+12,j+12);
                    }
                }
            }
            var part=new CadImport.Session().Parse(path,.001,CancellationToken.None);
            var node=m.Nodes.Single(n=>n.Part!=null && n.Part.Role=="Flywheel");
            m.Selected=node.Id;
            var next=CadImport.Attach(m,part,true,0,false);
            RobotModel.Require(next.Find(node.Id).Kind=="Mesh","flywheel mesh not replaced");
            return next;
        }

        internal static void CheckSwap(RobotModel m,RobotModel reloaded)
        {
            var serialize=new System.Web.Script.Serialization.JavaScriptSerializer();
            RobotModel.Require(serialize.Serialize(m.Bindings)==serialize.Serialize(reloaded.Bindings) &&
                serialize.Serialize(m.Collisions)==serialize.Serialize(reloaded.Collisions) &&
                MecanumStand.Build(m,false,0,0).Json==MecanumStand.Build(reloaded,false,0,0).Json,
                "swap changed bindings, colliders or rig");
            Console.WriteLine("PASS OBJ replacement, IDs, physical rig, bindings and reload");
        }

        internal static void Run(string output)
        {
            Directory.CreateDirectory(output);
            var watch=Stopwatch.StartNew();
            var m=DefaultRobotTemplate.Create(CancellationToken.None);
            Console.WriteLine("Load {0} ms, {1} nodes",watch.ElapsedMilliseconds,m.Nodes.Count);
            RobotModel.Require(m.Nodes.Count(n=>n.Name.StartsWith("REV-41-1762"))==4 &&
                m.Nodes.Where(n=>n.Part!=null).All(n=>m.Collisions.Bodies.Any(c=>c.NodeId==n.Id)),"assembly");
            var stand=MecanumStand.Build(m,false,0,0);
            File.WriteAllText(Path.Combine(output,"rig.json"),stand.Json);
            var loads=RobotModelEditor.ProbeLoads(stand.Json);
            RobotModel.Require(stand.Wheels.All(n=>loads[n.Id]>0),"unloaded wheel");
            Console.WriteLine(String.Join(" ",loads.Values));
            var store=new ProfileStore(null,false,Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"))).Models;
            var reload=store.Load(store.Save("BioBuzz",m.Copy(),null),CancellationToken.None);
            RobotModel.Require(m.Nodes.Select(n=>n.Id).SequenceEqual(reload.Nodes.Select(n=>n.Id)),"round trip");
            var up=new Vector3D(0,0,1);
            var dir=new Vector3D(1,-1.25,1);
            Capture(Subset(m,"Chassis","Drivetrain"),Path.Combine(output,"chassis.png"),dir,up);
            if (m.Nodes.Any(n=>n.Name=="Intake")) {
                Capture(m,Path.Combine(output,"iso.png"),dir,up);
                Capture(m,Path.Combine(output,"front.png"),new Vector3D(1,0,0),up);
                Capture(m,Path.Combine(output,"side.png"),new Vector3D(0,-1,0),up);
                Capture(m,Path.Combine(output,"top.png"),up,new Vector3D(0,1,0));
                Capture(Subset(m,"Intake","Transfer"),Path.Combine(output,"intake.png"),dir,up);
            }
            if (m.Nodes.Any(n=>n.Name=="Shooter"))
                Capture(Subset(m,"Shooter"),Path.Combine(output,"shooter.png"),dir,up);
            Console.WriteLine("PASS model checks and WPF exports");
        }
    }
}
