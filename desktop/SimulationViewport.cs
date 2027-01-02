using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace Studio
{
    internal sealed class SimulationViewport
    {
        readonly PerspectiveCamera camera = new PerspectiveCamera { FieldOfView = 46, NearPlaneDistance = .02, FarPlaneDistance = 90 };
        readonly QuaternionRotation3D attitude = new QuaternionRotation3D(Quaternion.Identity);
        DriveInfo physical;
        readonly TranslateTransform3D offset = new TranslateTransform3D();
        readonly AxisAngleRotation3D heading = new AxisAngleRotation3D(new Vector3D(0,0,1), 0);
        readonly ModelVisual3D field = new ModelVisual3D();
        readonly ModelVisual3D gamePieces = new ModelVisual3D();
        readonly ModelVisual3D robot = new ModelVisual3D();
        readonly Model3D marker = Marker();
        readonly TextBlock modelStatus;
        readonly TextBlock status, error, pose;
        readonly Grid surface;
        bool closed, pan, fit;
        internal FieldEditor Editor;
        SensorView.Pose live;
        internal void Preview(SensorView.Pose value)
        {
            SetPose(value ?? live);
        }
        // Project/unproject in the camera basis, with WPF's horizontal FOV.
        double Focal { get { return Math.Max(1,surface.ActualWidth) / (2*Math.Tan(camera.FieldOfView*Math.PI/360)); } }
        internal Point3D Eye { get { return (Point3D)((Vector3D)camera.Position*1000); } }
        internal Vector3D Ray(Point p)
        {
            var ray = camera.LookDirection + (right*(p.X-surface.ActualWidth/2) + up*(surface.ActualHeight/2-p.Y))/Focal;
            ray.Normalize();
            return ray;
        }
        internal bool Project(Point3D p,out Point screen,out double scale)
        {
            var d=p-Eye;
            double depth=Vector3D.DotProduct(d,camera.LookDirection);
            scale=Focal/Math.Max(20,depth);
            screen=new Point(surface.ActualWidth/2+scale*Vector3D.DotProduct(d,right),
                surface.ActualHeight/2-scale*Vector3D.DotProduct(d,up));
            return depth>20;
        }
        Point last;
        Point3D target;
        double azimuth, elevation, distance;
        Vector3D right, up;
        readonly Button retry;
        readonly Dispatcher dispatcher;
        bool started;
        internal Model3D Field { get; private set; }

        public SimulationViewport(Window window)
        {
            dispatcher = window.Dispatcher;
            retry = (Button)window.FindName("RetryField");
            retry.Click += delegate { BeginLoad(); };
            var view = (Viewport3D)window.FindName("World");
            surface = (Grid)window.FindName("OrbitSurface");
            status = (TextBlock)window.FindName("FieldStatus");
            error = (TextBlock)window.FindName("FieldError");
            pose = (TextBlock)window.FindName("WorldPose");
            modelStatus = (TextBlock)window.FindName("RobotModelStatus");
            view.Camera = camera;
            var lights = new Model3DGroup();
            lights.Children.Add(new AmbientLight(Color.FromRgb(157,164,178)));
            lights.Children.Add(new DirectionalLight(Color.FromRgb(220,218,210), new Vector3D(.4,.6,-1)));
            lights.Children.Add(new DirectionalLight(Color.FromRgb(105,115,140), new Vector3D(-1,-.6,-.4)));
            view.Children.Add(new ModelVisual3D { Content = lights });
            var transform = new Transform3DGroup();
            transform.Children.Add(new RotateTransform3D(attitude));
            transform.Children.Add(offset);
            robot.Content = marker;
            robot.Transform = transform;
            view.Children.Add(robot);
            view.Children.Add(field);
            view.Children.Add(gamePieces);
            ((Button)window.FindName("CameraHome")).Click += delegate { Home(false); };
            ((Button)window.FindName("CameraTop")).Click += delegate { Home(true); };
            surface.SizeChanged += delegate { Camera(); };
            surface.MouseDown += delegate(object sender, MouseButtonEventArgs e) {
                if (e.ChangedButton != MouseButton.Left && e.ChangedButton != MouseButton.Right) return;
                if (surface.IsMouseCaptured) return;
                pan = e.ChangedButton == MouseButton.Right;
                last = e.GetPosition(surface);
                surface.Focus();
                surface.CaptureMouse();
                e.Handled = true;
            };
            surface.MouseUp += delegate(object sender, MouseButtonEventArgs e) {
                if (surface.IsMouseCaptured && e.ChangedButton==(pan ? MouseButton.Right : MouseButton.Left))
                    surface.ReleaseMouseCapture();
            };
            surface.MouseMove += delegate(object sender, MouseEventArgs e) {
                if (!surface.IsMouseCaptured) return;
                Point current = e.GetPosition(surface);
                Drag(current-last, pan);
                last = current;
            };
            surface.MouseWheel += delegate(object sender, MouseWheelEventArgs e) { Zoom(e.Delta); e.Handled = true; };
            window.Closed += delegate {
                closed = true;
                robot.Content = null;
                field.Children.Clear();
                Field = null;
                view.Children.Clear();
            };
            Home(false);
            Update(null);
            // StudioWindow can be constructed before Application.Run installs a
            // DispatcherSynchronizationContext. Never rely on an implicit capture.
            window.Loaded += delegate { if (!started) BeginLoad(); };
        }

        // The runtime supplies the authoritative pose. Only swap the visual content,
        // never the transform, and never attach a stale or partially decoded model.
        internal Model3D DefaultRobot { get { return marker; } }

        internal void ShowRobot(Model3D visual)
        {
            if (closed) return;
            robot.Content = visual;
            modelStatus.Text = "";
        }

        internal void RobotStatus(string message)
        {
            if (!closed) modelStatus.Text = message;
        }

        void BeginLoad()
        {
            dispatcher.VerifyAccess();
            started = true;
            retry.Visibility = Visibility.Collapsed;
            error.Text = "";
            status.Text = Ui.Pick("检查场地资源…", "Checking field assets…");
            Load();
        }

        void Progress(string message)
        {
            if (!dispatcher.HasShutdownStarted)
                dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate {
                    if (!closed && Field == null && error.Text.Length == 0) status.Text = message;
                }));
        }

        async void Load()
        {
            var clock = Stopwatch.StartNew();
            string stage = null;
            Exception failure;
            try {
                var model = await FieldAsset.Acquire(Progress).ConfigureAwait(false);
                // Yield between independent modules. WPF owns actual GPU transfers.
                int count = model.Children.Count;
                for (int i = 0; i < count; i++) {
                    int index = i;
                    stage = Ui.Pick("挂接场地 ", "Attaching field ") + (i+1) + "/" + count;
                    bool attached = await dispatcher.InvokeAsync(delegate {
                        if (closed) return false;
                        var module = new ModelVisual3D();
                        if (Editor==null || !Editor.Attach(index,module)) module.Content=model.Children[index];
                        field.Children.Add(module);
                        status.Text = stage;
                        if (index+1 == count) {
                            Field = model;
                            if (Editor!=null) Editor.Ready();
                            Camera();
                            status.Text = String.Empty;
                            FieldAsset.Log("Ready modules=" + count + " ms=" + clock.ElapsedMilliseconds +
                                " tier=" + (RenderCapability.Tier >> 16) + " loads=" + FieldAsset.Loads);
                        }
                        return true;
                    }, DispatcherPriority.Background).Task.ConfigureAwait(false);
                    if (!attached) return;
                }
                return;
            } catch (Exception ex) { failure = ex; }
            if (dispatcher.HasShutdownStarted) return;
            string failed = stage ?? FieldAsset.Stage ?? Ui.Pick("读取场地", "Reading field");
            FieldAsset.Log("FAILED " + failed + Environment.NewLine + failure);
            // The failure path must marshal too. The dispatcher can be
            // shutting down while an I/O operation completes.
            try {
                await dispatcher.InvokeAsync(delegate {
                    if (closed) return;
                    field.Children.Clear();
                    Field = null;
                    status.Text = Ui.Pick("场地加载失败", "Field load failed");
                    error.Text = failed + " · " + failure.Message + Environment.NewLine + Ui.Pick("日志  ", "Log  ") + FieldAsset.LogPath;
                    retry.Visibility = Visibility.Visible;
                }).Task.ConfigureAwait(false);
            } catch (Exception shutdown) { FieldAsset.Log("Error display: " + shutdown); }
        }

        internal void Update(SensorView.Pose value,DriveInfo frame=null)
        {
            physical=frame;
            live=value;
            if (Editor==null || !Editor.Open) SetPose(value);
        }

        void SetPose(SensorView.Pose value)
        {
            offset.OffsetX = value == null ? 0 : value.xMm / 1000;
            offset.OffsetY = value == null ? 0 : value.yMm / 1000;
            heading.Angle = value == null ? 0 : value.headingRad * 180 / Math.PI;
            bool fromHost = physical!=null && value==live;
            attitude.Quaternion = fromHost ? physical.rotation : new Quaternion(heading.Axis,heading.Angle);
            offset.OffsetZ = fromHost ? physical.position.Z : 0;
            var pieces=fromHost ? physical.pieces : null;
            if (Editor!=null && Editor.Loaded) {
                foreach (var ball in Editor.Balls) ball.Display(pieces==null ? null : pieces.FirstOrDefault(p=>p.Id==ball.Key));
                if (pieces!=null) pieces=pieces.Where(p=>!p.Id.StartsWith("node-")).ToArray();
            }
            int count=pieces==null ? 0 : pieces.Length;
            while (gamePieces.Children.Count>count) gamePieces.Children.RemoveAt(count);
            for (int i=0;i<count;i++) {
                if (i==gamePieces.Children.Count)
                    gamePieces.Children.Add(new ModelVisual3D { Content=new GeometryModel3D(RobotScene.Primitive("Sphere"),
                        new DiffuseMaterial(Brushes.Crimson)),Transform=new MatrixTransform3D() });
                var m=Matrix3D.Identity;
                var diameter=2*pieces[i].Radius;
                m.Scale(new Vector3D(diameter,diameter,diameter));
                m.Translate(pieces[i].Position);
                ((MatrixTransform3D)gamePieces.Children[i].Transform).Matrix=m;
            }
            pose.Text = value == null ? "X  —    Y  —    Heading  —" :
                String.Format("X  {0:F1} mm    Y  {1:F1} mm    Heading  {2:F1}°", value.xMm, value.yMm, heading.Angle);
        }

        void Home(bool top)
        {
            fit = true;
            target = new Point3D(0,0,top ? 0 : .36);
            azimuth = top ? -Math.PI/2 : -1.32;
            elevation = top ? Math.PI/2 : .60;
            Camera();
        }

        internal void Drag(Vector delta, bool translate)
        {
            fit = false;
            if (translate) target += (up * delta.Y - right * delta.X) * (distance * .849 / Math.Max(1,surface.ActualWidth));
            else {
                azimuth -= delta.X * .007;
                elevation = Math.Max(.035, Math.Min(Math.PI/2, elevation + delta.Y*.007));
            }
            Camera();
        }

        internal void Zoom(int delta)
        {
            fit = false;
            distance = Math.Max(.15, Math.Min(45, distance * Math.Pow(.86,delta/120.0)));
            Camera();
        }

        void Camera()
        {
            var eye = new Vector3D(Math.Cos(azimuth)*Math.Cos(elevation),
                Math.Sin(azimuth)*Math.Cos(elevation), Math.Sin(elevation));
            right = new Vector3D(-Math.Sin(azimuth), Math.Cos(azimuth), 0);
            up = Vector3D.CrossProduct(eye,right);
            if (fit) {
                distance = 1;
                var box = Field == null ? new Rect3D(-2,-2,0,4,4,1) : Field.Bounds;
                double aspect = surface.ActualWidth / Math.Max(1,surface.ActualHeight);
                double scale = 1.05 / Math.Tan(camera.FieldOfView * Math.PI / 360);
                for (int i=0; i<8; i++) {
                    var p = new Point3D(box.X+(i%2)*box.SizeX, box.Y+((i/2)%2)*box.SizeY,
                        box.Z+(i/4)*box.SizeZ) - target;
                    distance = Math.Max(distance, Vector3D.DotProduct(p,eye) + scale *
                        Math.Max(Math.Abs(Vector3D.DotProduct(p,right)), aspect*Math.Abs(Vector3D.DotProduct(p,up))));
                }
            }
            camera.Position = target + distance*eye;
            camera.LookDirection = -eye;
            camera.UpDirection = up;
            if (Editor!=null && Editor.Open) Editor.Draw();
        }

        static Model3DGroup Marker()
        {
            return RobotScene.Build(DefaultRobotTemplate.Geometry(),null);
        }
    }
}
