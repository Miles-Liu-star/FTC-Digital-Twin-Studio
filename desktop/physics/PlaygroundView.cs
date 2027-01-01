using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace Studio
{
    internal sealed partial class PlaygroundView
    {
        readonly Window window;
        PhysicsClient client;
        readonly Model3DGroup scene = new Model3DGroup();
        readonly Dictionary<string,MatrixTransform3D> transforms = new Dictionary<string,MatrixTransform3D>();
        readonly TextBlock status, metrics, clock, readout;
        readonly Button play;
        PhysicsAdapter.Sample last;

        internal PlaygroundView(string host)
        {
            using (var stream = typeof(PlaygroundView).Assembly.GetManifestResourceStream("Playground.xaml"))
                window = (Window)XamlReader.Load(stream);
            var viewport = (Viewport3D)window.FindName("World");
            viewport.Camera = new OrthographicCamera(new Point3D(6,-16,10),new Vector3D(-6,16,-9),new Vector3D(0,0,1),12.6);
            viewport.Children.Add(new ModelVisual3D { Content=scene });
            scene.Children.Add(new AmbientLight(Color.FromRgb(107,123,152)));
            scene.Children.Add(new DirectionalLight(Color.FromRgb(244,246,250),new Vector3D(.5,.7,-1)));
            status = (TextBlock)window.FindName("Status");
            status.Text = "正在连接 PhysicsHost";
            metrics = (TextBlock)window.FindName("Metrics");
            clock = (TextBlock)window.FindName("Clock");
            readout = (TextBlock)window.FindName("Readout");
            play = (Button)window.FindName("Play");
            InitLayers(viewport);
            client = new PhysicsClient(host);
            InitMecanum(host);
            play.Click += delegate { client.Post(last != null && last.Current.Paused ? "run" : "pause"); };
            ((Button)window.FindName("Reset")).Click += delegate {
                if (client.Error != null)
                {
                    client.Dispose();
                    last = null;
                    status.Text = "正在重新连接";
                    client = new PhysicsClient(host,configuration);
                }
                client.Post("reset");
            };
            ((Button)window.FindName("Step")).Click += delegate { client.Post("step"); };
            CompositionTarget.Rendering += Render;
            window.Closed += delegate { CompositionTarget.Rendering -= Render; client.Dispose(); };
        }

        internal int Run() { return new Application().Run(window); }

        static GeometryModel3D Solid(string kind, string color, Vector3D scale, Vector3D offset, bool glow=false)
        {
            var m = Matrix3D.Identity;
            m.Scale(scale);
            m.Translate(offset);
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
            Material material = glow ? (Material)new EmissiveMaterial(brush) : new DiffuseMaterial(brush);
            var model = new GeometryModel3D(RobotScene.Primitive(kind),material) { Transform=new MatrixTransform3D(m) };
            model.Freeze();
            return model;
        }

        void Build(ShapeFrame[] shapes)
        {
            if (mode>0) { BuildRig(shapes); return; }
            var colors = new Dictionary<string,string> { {"floor","#405773"},{"rail","#849AB4"},{"ramp","#24B899"},
                {"ball","#FFAF32"},{"drop","#FFD359"},{"red","#F46457"},{"blue","#659DFF"},
                {"tower0","#3273CF"},{"tower1","#5295ED"},{"tower2","#82B7FF"} };
            foreach (var shape in shapes)
            {
                var transform = new MatrixTransform3D();
                transforms.Add(shape.Id,transform);
                var group = new Model3DGroup { Transform=transform };
                group.Children.Add(Solid(shape.Kind,colors[shape.Id],shape.Size,new Vector3D()));
                if (shape.Id == "ball")
                {
                    // Fixed local marks make Bepu's rotation visible even on a sphere.
                    for (int j=0;j<4;j++)
                        group.Children.Add(Solid("Sphere","#613F29",new Vector3D(.12,.12,.12),
                            new Vector3D(.29*Math.Cos(j*Math.PI/2),-.266,.29*Math.Sin(j*Math.PI/2))));
                }
                if (shape.Id == "floor")
                {
                    for (int j=-9;j<=9;j++) group.Children.Add(Solid("Box","#536C88",new Vector3D(.012,6,.003),new Vector3D(j*.5,0,.14)));
                    for (int j=-5;j<=5;j++) group.Children.Add(Solid("Box","#536C88",new Vector3D(10,.012,.003),new Vector3D(0,j*.5,.14)));
                }
                if (shape.Id == "ramp")
                    for (int j=-3;j<=3;j++) group.Children.Add(Solid("Box","#68E0BB",new Vector3D(.018,1.9,.003),new Vector3D(j*.5,0,.11)));
                scene.Children.Add(group);
            }
        }

        void Render(object sender, EventArgs args)
        {
            if (client.Error != null)
            {
                status.Text = "宿主异常 · 点击重置重新连接";
                status.ToolTip = client.Error;
                return;
            }
            var sample = client.Adapter.Latest;
            if (sample == null) return;
            if (transforms.Count == 0) Build(sample.Current.Shapes);
            var frame = sample.Current;
            double age = (Stopwatch.GetTimestamp()-sample.Received)/(double)Stopwatch.Frequency;
            PhysicsAdapter.Apply(sample,transforms,sample.Duration > 0 ? age/sample.Duration : 1);
            if (last == sample) { if ((mode>0 || layers[0].IsChecked == true) && !frame.Paused) Draw(); return; }
            last = sample;
            status.ToolTip = null;
            status.Text = frame.Paused ? "●   已暂停" : "●   运行中";
            play.Content = frame.Paused ? "继续" : "暂停";
            clock.Text = string.Format("T  {0:F3} s     STEP  {1:D5}",frame.Steps*frame.Dt,frame.Steps);
            if (mode>0) UpdateRig(frame);
            else {
                var ball = frame.Bodies.Single(b => b.Id == "ball");
                readout.Text = string.Format("BALL    z {0:F3} m     v {1:F2} m/s     w {2:F2} rad/s",
                    ball.Center.Z,ball.LinearVelocity.Length,ball.AngularVelocity.Length);
            }
            var d = frame.Debug;
            metrics.Text = string.Format("刚体    {0}       静态体    {1}\n碰撞体    {2}     接触点    {3}\n更新频率     {4}\n单步耗时     {5:F3} ms\n进程 CPU    {6}\n{7}",
                d.BodyCount,d.StaticCount,d.ColliderCount,d.Contacts.Length,
                d.Hz > 0 ? d.Hz.ToString("F1") + " Hz" : "采样中",d.StepMs,
                d.Hz > 0 ? d.CpuMsPerSecond.ToString("F1") + " ms/s" : "采样中",
                frame.Paused ? "已暂停 · 保留上次采样" : "BepuPhysics  2.4.0");
            Draw();
        }
    }
}
