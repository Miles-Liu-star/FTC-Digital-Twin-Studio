using System;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace Studio
{
    internal sealed partial class PlaygroundView
    {
        int mode,captureStep;
        string configuration;
        ComboBox selector;
        RobotModel robot;
        RobotNode chassis;
        RobotNode[] wheels;
        readonly Vector3D up=new Vector3D(0,0,1);
        T Control<T>(string name) where T:class { return (T)window.FindName(name); }

        void InitMecanum(string host)
        {
            foreach (Button button in Control<StackPanel>("DriveTest").Children)
                button.Click+=delegate { client.Post("drive "+button.Tag); };
            selector=Control<ComboBox>("Mode");
            selector.SelectionChanged+=delegate {
                if (selector.SelectedIndex==mode) return;
                Control<TextBox>("Lift").Text="0";
                Control<TextBox>("Spin").Text=selector.SelectedIndex==1 ? "5" : "0";
                LoadScene(host);
            };
            Control<Button>("Rerun").Click+=delegate { LoadScene(host); };
            Control<Button>("Apply").Click+=delegate { LoadScene(host); };
        }

        void LoadScene(string host)
        {
            int next=selector.SelectedIndex;
            string json=null;
            try {
                if (next>0) {
                    double lift=Double.Parse(Control<TextBox>("Lift").Text,NumberStyles.Float,CultureInfo.InvariantCulture);
                    double spin=Double.Parse(Control<TextBox>("Spin").Text,NumberStyles.Float,CultureInfo.InvariantCulture);
                    RobotModel.Require(lift>=0 && lift<=200 && Math.Abs(spin)<=100,"抬高 0–200 mm，初速 ±100 rad/s");
                    var store=MecanumStand.Library();
                    var model=next>=6 ? DefaultRobotTemplate.Create(CancellationToken.None) : store.Load(store.DefaultEntry(),CancellationToken.None);
                    var stand=MecanumStand.Build(model,next==1,lift,spin);
                    json=stand.Json; robot=model; chassis=stand.Body; wheels=stand.Wheels;
                    if (next>=5) {
                        var mounts=wheels.Select((w,i)=>{
                            var link=model.Bindings.SingleOrDefault(b=>b.Enabled && b.Motor && b.NodeId==w.Id);
                            return new { w.Id, Name=link==null ? new[]{"LF","LB","RF","RB"}[i] : link.HardwareName,
                                Direction=link==null ? 1 : link.Direction, Ticks=link==null ? null : link.TicksPerRevolution };
                        }).ToArray();
                        var serializer=new System.Web.Script.Serialization.JavaScriptSerializer();
                        var config=serializer.Deserialize<System.Collections.Generic.Dictionary<string,object>>(json);
                        if (next<=6) config["Mounts"]=mounts;
                        if (next>=6) {
                            double power=Double.Parse(Control<TextBox>("Power").Text,NumberStyles.Float,CultureInfo.InvariantCulture);
                            RobotModel.Require(power>=0 && power<=1,"0 ≤ Power ≤ 1");
                            config["BioTest"]=next-5;
                            config["Power"]=power;
                            config["CaptureStep"]=captureStep;
                        }
                        json=serializer.Serialize(config);
                    }
                }
            } catch (Exception ex) {
                selector.SelectedIndex=mode;
                MessageBox.Show(window,ex.Message,"配置错误",MessageBoxButton.OK,MessageBoxImage.Warning);
                return;
            }
            client.Dispose();
            mode=next; configuration=json;
            last=null; transforms.Clear();
            while (scene.Children.Count>2) scene.Children.RemoveAt(2);
            using (overlay.Open()) { }
            status.Text="连接中"; metrics.Text=readout.Text=clock.Text="";
            Control<TextBlock>("TireData").Text="";
            Control<TextBlock>("DriveData").Text="";
            Control<StackPanel>("DriveTest").Visibility=mode==5 || mode==6 ? Visibility.Visible : Visibility.Collapsed;
            Control<StackPanel>("FlyPower").Visibility=mode>=9 ? Visibility.Visible : Visibility.Collapsed;
            Control<StackPanel>("Inputs").Visibility=mode==0 || mode>=6 ? Visibility.Collapsed : Visibility.Visible;
            Control<TextBlock>("Heading").Text=new[]{"自由落体   /   斜坡滚动   /   刚体碰撞","单轮 · 左前轮","默认机器人 · 四轮底盘",
                "轮地作用力 · 方向性摩擦","安装校验通过 · 俯视","电机驱动 · 0.55 功率",
                "REV Channel · 四轮独立驱动","Intake · 吸入后反转","Transfer · 双球暂存与反转","Flywheel · 4 秒后制动",
                "Shooter · 1.6 秒开闸","BioBuzz · 双球连续发射"}[mode];
            Control<TextBlock>("Subtitle").Text=mode==0 ? "网格间距  0.5 m     ·     Z 轴向上" :
                mode==7 || mode==8 ? "剖视 · 隐藏近侧导板外观，保留碰撞" : mode>=6 ? "BioBuzz   /   机构尺寸与传动参数为估算值" : mode==4 ? "绿色线段沿顶部滚子轴线" : "MECANUM   /   Prototype     ·     Z 轴向上";
            foreach (var box in layers) box.IsChecked=false;
            if (mode==1 || mode==3) layers[0].IsChecked=layers[2].IsChecked=layers[3].IsChecked=true;
            world.Camera=mode==0 ? new OrthographicCamera(new Point3D(6,-16,10),new Vector3D(-6,16,-9),up,12.6) :
                mode==4 ? new OrthographicCamera(new Point3D(0,0,2),-up,new Vector3D(1,0,0),.81) :
                new OrthographicCamera(new Point3D(.74,-1,.64),new Vector3D(-.74,1,-.55),up,mode==1 ? .23 : .8);
            if (mode==7 || mode==8) world.Camera=new OrthographicCamera(new Point3D(0,-1,.18),new Vector3D(0,1,0),up,.87);
            else if (mode>=6) world.Camera=new OrthographicCamera(new Point3D(.52,-1,.57),
                new Vector3D(-.52,1,-.39),up,mode>=10 ? 1.38 : 1.03);
            client=new PhysicsClient(host,json);
        }

        void BuildRig(ShapeFrame[] shapes)
        {
            foreach (var s in shapes) {
                var t=new MatrixTransform3D();
                transforms.Add(s.Id,t);
                var group=new Model3DGroup { Transform=t };
                if (s.Id=="floor") {
                    group.Children.Add(Solid("Box","#263950",s.Size,new Vector3D()));
                    for (int j=-10;j<=10;j++) {
                        double step=mode==1 ? .025 : .05;
                        group.Children.Add(Solid("Box","#314965",new Vector3D(.00045,1,.0002),new Vector3D(j*step,0,.05)));
                        group.Children.Add(Solid("Box","#314965",new Vector3D(1,.00045,.0002),new Vector3D(0,j*step,.05)));
                    }
                } else if (s.Id==chassis.Id) {
                    var model=robot.Copy();
                    foreach (var part in shapes.Where(x=>x.Id!=chassis.Id && x.Id!="floor" && x.Kind!="Sphere"))
                        model.Find(part.Id).Visible=false;
                    // Cut away the near guide in the feed tests, leaving the physical proxy intact.
                    if (mode==7 || mode==8)
                        foreach (var n in model.Nodes.Where(n=>n.Part!=null && n.Part.Key=="R guide")) n.Visible=false;
                    var inverse=model.World(chassis.Id);
                    inverse.Invert();
                    var local=new Model3DGroup { Transform=new MatrixTransform3D(inverse) };
                    local.Children.Add(RobotScene.Visual(model));
                    group.Children.Add(local);
                } else if (s.Kind=="Sphere") {
                    group.Children.Add(Solid("Sphere",s.Id=="piece-1" ? "#FF4162" : "#398BFF",s.Size,new Vector3D()));
                } else {
                    var n=robot.Find(s.Id);
                    if (n.Part!=null) {
                        var copy=robot.Copy();
                        var ids=copy.Branch(n.Id);
                        var root=copy.Root;
                        copy.Nodes.RemoveAll(x=>x!=root && !ids.Contains(x.Id));
                        var part=copy.Find(n.Id);
                        part.Parent=root.Id;
                        part.Position=new double[3];
                        group.Children.Add(RobotScene.Visual(copy));
                        scene.Children.Add(group);
                        continue;
                    }
                    var rotation=robot.World(n.Id);
                    rotation.OffsetX=rotation.OffsetY=rotation.OffsetZ=0;
                    var local=new Model3DGroup { Transform=new MatrixTransform3D(rotation) };
                    n.Wheel.Cad.Draw(local,new DiffuseMaterial(new SolidColorBrush((Color)ColorConverter.ConvertFromString(n.Color))),false);
                    group.Children.Add(local);
                }
                scene.Children.Add(group);
            }
        }

        void UpdateRig(PhysicsFrame f)
        {
            var b=f.Bodies.Single(x=>x.Id==(mode==1 ? wheels[0].Id : chassis.Id));
            var camera=(OrthographicCamera)world.Camera;
            camera.Position=new Point3D(b.Position.X-(mode>=10 ? .17 : 0),b.Position.Y,
                mode==1 ? .052 : mode>=10 ? .28 : mode>=6 ? .18 : .09)-camera.LookDirection;
            readout.Text=String.Format("{0}   z {1:F2} mm    v {2:F3} m/s    ω {3:F2} rad/s",
                mode==1 ? "LF" : "CHASSIS",1000*b.Position.Z,b.LinearVelocity.Length,b.AngularVelocity.Length);
            var data=Control<TextBlock>("TireData");
            data.Text="      N    rad/s   m/s\n"+String.Join("\n",f.Tires.Select((t,i)=>
                String.Format("{0} {1,6:F2} {2,6:F2} {3,6:F3}",new[]{"LF","LR","RF","RR"}[i],t.Load,t.Spin,t.Slip)));
            if ((mode==5 || mode==6) && f.Motors!=null) {
                var forward=new Matrix3D();
                forward.Rotate(b.Rotation);
                data.Text="";
                Control<TextBlock>("DriveData").Text=String.Format("X {0:F2} Y {1:F2} m\nYaw {2:F1}°  M {3:F2} kg\n",
                    b.Position.X,b.Position.Y,Math.Atan2(forward.M12,forward.M11)*180/Math.PI,
                    chassis.Physics.Mass+wheels.Sum(w=>w.Wheel.Mass))+
                    String.Join("\n",f.Motors.Select(m=>m.Describe((int)Math.Round(m.Angle*m.Ticks/(2*Math.PI)),m.Command)));
            }
            if (mode>=7) {
                Control<TextBlock>("DriveData").Text=String.Join("\n",f.Axes.Where(a=>a.Role!="Follower").Select(a=>
                    String.Format("{0}  {1:F0} rpm\n{2:F2} A   {3:F3} Nm",a.Role,a.Rpm,Math.Abs(a.Current),a.Load)))+
                    "\n"+String.Join("\n",f.Pieces.Select(p=>p.Id+"  "+p.State+"\n"+p.Velocity.Length.ToString("F2")+" m/s"))+
                    String.Concat(f.Exits.Select(p=>"\nExit "+p.Key+" "+p.Value.ToString("F2")+" m/s"));
            }
            if (mode==1) data.Text+="\n"+wheels[0].Wheel.Variant+"\n"+wheels[0].Wheel.Count+" rollers";
        }

        void DrawWheel(DrawingContext d,Pen pen,Matrix3D m,Vector3D size)
        {
            Point[] previous=new Point[2];
            for (int j=0;j<=40;j++) {
                double angle=j*Math.PI/20;
                for (int k=0;k<2;k++) {
                    var p=Project(m.Transform(new Point3D(size.X/2*Math.Cos(angle),(k-.5)*size.Y,size.Z/2*Math.Sin(angle))));
                    if (j>0) d.DrawLine(pen,previous[k],p);
                    previous[k]=p;
                }
                if (j%10==0) d.DrawLine(pen,previous[0],previous[1]);
            }
        }

        static void Label(DrawingContext d,string text,Point at,Brush color)
        {
            var label=new FormattedText(text,CultureInfo.InvariantCulture,FlowDirection.LeftToRight,
                new Typeface("Microsoft YaHei UI"),14,color,1);
            d.DrawText(label,at);
        }

        void DrawRig(DrawingContext d,PhysicsFrame f)
        {
            if (mode==4) Label(d,"↑   前方   +X",new Point(world.ActualWidth/2-45,24),Brushes.Aquamarine);
            if (mode==3 || mode==1)
                Label(d,"橙色  高摩擦轴     ·     蓝色  自由滚动方向     ·     末列为滑移速度",new Point(22,world.ActualHeight-74),Brushes.White);
            for (int i=0;i<wheels.Length;i++) {
                var n=wheels[i];
                var matrix=robot.World(n.Id);
                matrix.OffsetX=matrix.OffsetY=matrix.OffsetZ=0;
                matrix.Append(transforms[n.Id].Matrix);
                var p=matrix.Transform(new Point3D());
                if (mode==4) {
                    var a=WheelCad.Upper(n,matrix);
                    var q=Project(p);
                    d.DrawLine(new Pen(Brushes.Aquamarine,4),Project(p-a*.049),Project(p+a*.049));
                    Label(d,new[]{"LF","LR","RF","RR"}[i]+"   "+n.Wheel.Variant,
                        q+new Vector(i<2 ? -190 : 52,-10),Brushes.White);
                }
                if (mode==1) {
                    foreach (var line in n.Wheel.Cad.Axles) {
                        var center=matrix.Transform((Point3D)(WheelCad.Vector(line.Center)/1000));
                        var axis=matrix.Transform(WheelCad.Vector(line.Axis))*.025;
                        d.DrawLine(new Pen(Brushes.LightGreen,1.8),Project(center-axis),Project(center+axis));
                    }
                }
                if ((mode==3 || mode==1) && layers[2].IsChecked==true && f.Tires.Length>i) {
                    var tire=f.Tires[i];
                    if (tire.Load<=0) continue;
                    var length=mode==1 ? .018 : .048;
                    d.DrawLine(new Pen(Brushes.Orange,3),Project(tire.Point-tire.GripAxis*length),Project(tire.Point+tire.GripAxis*length));
                    d.DrawLine(new Pen(Brushes.DeepSkyBlue,3),Project(tire.Point-tire.FreeAxis*length),Project(tire.Point+tire.FreeAxis*length));
                }
            }
        }
    }
}
