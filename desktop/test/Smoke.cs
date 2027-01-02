using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Media.Imaging;

namespace Studio
{
    internal sealed partial class RobotModels
    {
        internal double[][] InstalledGeometry { get { return installed; } }
    }

    // Exercise the real XAML, dispatcher and Java process without showing a window.
    internal static partial class Smoke
    {
        static StudioWindow studio;
        static Window window;
        static T Get<T>(string name) { return (T)window.FindName(name); }
        static string Tick { get { return Get<TextBlock>("Tick").Text; } }
        static string Log { get { return Get<TextBox>("Log").Text; } }
        static string Field(string name)
        {
            var line = Log.Split('\n').FirstOrDefault(x => x.StartsWith(name + " : "));
            return line == null ? null : line.Substring(name.Length + 3).Trim();
        }

        static async Task Probe(ComboBox modes, string folder)
        {
            modes.SelectedItem = modes.Items.Cast<Mode>().Single(m => m.className == "fixture.MotionFeedback");
            await WaitFor(() => Get<Button>("StationInit").IsEnabled);
            Click("Action");
            await WaitFor(() => Get<Button>("Step").IsEnabled);
            Click("Action");
            await WaitFor(() => Field("State") == "RUNNING" && Field("X (mm)") != null && Field("Encoder") != "0");
            var fields = new[] { "Loop", "Time (s)", "Encoder", "Heading", "X (mm)", "Power" };
            var first = fields.Select(Field).ToArray();
            if (first.Any(String.IsNullOrEmpty)) throw new Exception("Missing probe field: " + Log);
            string publication = Get<TextBlock>("TelemetryState").Text;
            await WaitFor(() => fields.Select(Field).Select((a,i)=>a!=null && (i==3 || i==4 ? a==first[i] : a!=first[i])).All(ok=>ok)
                && Int32.Parse(Field("Loop")) > Int32.Parse(first[0]) + 10);
            var rows = Get<ItemsControl>("Registry").Items.Cast<Registration>().ToArray();
            if (Get<Border>("DiagnosticPanel").Visibility != Visibility.Collapsed ||
                Get<TextBlock>("ModeState").Text != "RUNNING" || Get<TextBlock>("TelemetryState").Text == publication ||
                !rows.Any(r => r.type == "GoBildaPinpointDriver" && r.status == "READY") ||
                !rows.Any(r => r.type == "IMU" && r.status == "READY") ||
                Get<ItemsControl>("Servos").Items.Count != rows.Count(r => r.type == "Servo"))
                throw new Exception("Unexpected diagnostics: " + Log);

            Snapshot(folder, "live.png");

            Console.WriteLine("PASS WPF live telemetry: " + String.Join(", ", fields.Select((f,i) => f + " " + first[i] + " -> " + Field(f))));
            Click("Stop");
            await WaitFor(() => Get<TextBlock>("ModeState").Text == "STOPPED" && Field("State") == "STOPPED");
            var last = Log;
            var sequence = Get<TextBlock>("TelemetryState").Text;
            await Task.Delay(150);
            if (Log != last || sequence != Get<TextBlock>("TelemetryState").Text) throw new Exception("Updates after STOP");
            Console.WriteLine("PASS WPF diagnostics, device states, screenshot and stopped telemetry");
        }

        static void Snapshot(string folder, string fileName, int width = 1240, int height = 850)
        {
            var root = (FrameworkElement)window.Content;
            if (window.IsVisible) {
                window.UpdateLayout();
                width = (int)root.ActualWidth;
                height = (int)root.ActualHeight;
            }
            var size = new Size(width, height);
            root.Measure(size);
            root.Arrange(new Rect(size));
            root.UpdateLayout();
            if (Get<DockPanel>("Workspace").Visibility == Visibility.Visible && Get<Grid>("DriverBody").Visibility == Visibility.Visible) {
                if (Get<Grid>("Station").RenderSize != root.RenderSize) throw new Exception("Overlay is not full window");
                foreach (string name in new[] { "Gamepad1", "Gamepad2", "StationReset", "StationTelemetry" }) {
                    var element = Get<FrameworkElement>(name);
                    var bounds = element.TransformToAncestor(root).TransformBounds(new Rect(element.RenderSize));
                    if (bounds.Height < (name.StartsWith("Gamepad") ? 80 : 30) || !new Rect(size).Contains(bounds))
                        throw new Exception(fileName + " clipped " + name + " " + bounds);
                }
            }
            var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(root);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bitmap));
            using (var file = File.Create(Path.Combine(folder, fileName))) png.Save(file);
        }

        static void CheckChassis(ModelVisual3D robot, SensorView.Pose pose)
        {
            // Check the actual acknowledged payload, not the legacy seven-box Java fallback.
            var shapes=studio.Models.InstalledGeometry;
            var visuals=((Model3DGroup)robot.Content).Children;
            var factory=DefaultRobotTemplate.Geometry();
            var active=factory.Collisions.Bodies.Where(x=>x.Enabled).ToArray();
            var wheels=((Model3DGroup)visuals[1]).Children;
            if (shapes==null || shapes.Length!=active.Length || visuals.Count!=7 || wheels.Count!=4 ||
                active.Count(x=>factory.Find(x.NodeId).Name.StartsWith("REV-41-1762"))!=4)
                throw new Exception("Default CAD proxies missing");
            var expected=CollisionScene.Runtime(factory);
            int mount=0;
            for (int i=0;i<shapes.Length;i++) {
                if (!shapes[i].SequenceEqual(expected[i])) throw new Exception("Changed proxy "+i);
                if (factory.Find(active[i].NodeId).Wheel==null) continue;
                var mounted=(Model3DGroup)wheels[mount++];
                // Compare the three CAD material batches. The inboard adapter is a separate child.
                var wheelMesh=new Model3DGroup { Transform=mounted.Transform };
                foreach (var child in mounted.Children.OfType<GeometryModel3D>()) wheelMesh.Children.Add(child);
                if (wheelMesh.Children.Count!=3 || mounted.Children.OfType<Model3DGroup>().Count()!=3)
                    throw new Exception("Missing wheel CAD or adapter");
                var v=wheelMesh.Bounds;
                var b=Rect3D.Empty;
                var points=shapes[i];
                for (int j=0;j<points.Length;j+=3) b.Union(new Point3D(points[j],points[j+1],points[j+2]));
                bool wheel=points.Length==144;
                double tolerance=wheel ? .5 : 1e-6; // submillimeter CAD tessellation vs nominal envelope
                if (wheel && (Math.Abs(b.SizeX-96)>1e-6 || Math.Abs(b.SizeZ-96)>1e-6 ||
                    Math.Abs(b.SizeY-37.2)>.02 || Math.Abs(b.Z)>1e-6 || Math.Abs(Math.Abs(b.X+48)-144)>1e-6 ||
                    Math.Abs(Math.Abs(b.Y+b.SizeY/2)-195)>1e-6)) throw new Exception("Wheel dimensions or mount");
                if (Math.Abs(v.X*1000-b.X)>tolerance || Math.Abs(v.Y*1000-b.Y)>tolerance ||
                    Math.Abs(v.Z*1000-b.Z)>tolerance || Math.Abs(v.SizeX*1000-b.SizeX)>tolerance ||
                    Math.Abs(v.SizeY*1000-b.SizeY)>tolerance || Math.Abs(v.SizeZ*1000-b.SizeZ)>tolerance)
                    throw new Exception("Collision geometry differs from WPF "+i+" "+b+" vs "+v);
            }
            var corner=robot.Transform.Transform(new Point3D(.144,.195,.048));
            double c=Math.Cos(pose.headingRad),s=Math.Sin(pose.headingRad);
            if (Math.Abs(corner.X*1000-pose.xMm-144*c+195*s)>1e-6 ||
                Math.Abs(corner.Y*1000-pose.yMm-144*s-195*c)>1e-6)
                throw new Exception("Chassis pose mismatch");
            Console.WriteLine("PASS WPF REV chassis, all active proxies, four CAD bounds and transformed wheel center vs Java payload");
        }

        static async Task Continuity(string folder)
        {
            var viewport = studio.dashboard.Viewport;
            await WaitFor(() => viewport.Field != null || Get<TextBlock>("FieldError").Text != "");
            var field = viewport.Field;
            var world = Get<Viewport3D>("World");
            var camera = world.Camera as System.Windows.Media.Media3D.PerspectiveCamera;
            var robot = world.Children[1];
            var run = studio.client;
            var recording = run.Recording;
            if (field == null || !field.IsFrozen || Math.Abs(field.Bounds.SizeX - 6.38302) > .0001 ||
                Math.Abs(field.Bounds.SizeY - 3.647124) > .0001 || recording == null)
                throw new Exception("Field failed: " + Get<TextBlock>("FieldError").Text);
            if (studio.HandleTab(Get<TextBox>("StationSearch"),false)) throw new Exception("Intercepted search");
            Click("CameraTop");
            var top = camera.Position;
            viewport.Drag(new Vector(33,-22),false);
            var orbit = camera.Position;
            viewport.Drag(new Vector(8,12),true);
            var pan = camera.Position;
            viewport.Zoom(120);
            if (top == orbit || orbit == pan || pan == camera.Position) throw new Exception("Camera did not move");
            Click("CameraHome");
            var panel = Get<Grid>("Station");
            var monitor = Get<Grid>("Monitor");
            using (var source = new System.Windows.Interop.HwndSource(
                new System.Windows.Interop.HwndSourceParameters("V3 Tab") { WindowStyle = 0 })) {
                Action tab = delegate {
                    var key = new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,
                        source, 0, System.Windows.Input.Key.Tab) {
                            RoutedEvent = System.Windows.Input.Keyboard.PreviewKeyDownEvent
                        };
                    window.RaiseEvent(key);
                    if (!key.Handled) throw new Exception("Tab did not reach overlay");
                };
                tab();
                if (panel.Visibility == Visibility.Visible) throw new Exception("Tab did not hide DS");
                tab();
                if (panel.Visibility != Visibility.Visible) throw new Exception("Tab did not restore DS");
            }
            var initial = Int32.Parse(Tick.Split(' ')[0]);
            var startOfBlock = run.LastCompletedTick;
            var pose = Get<TextBlock>("WorldPose").Text;
            var encoder = Field("Encoder");
            var imu = Field("Heading");
            var x = Field("X (mm)");
            // No dispatcher pumping while the same JVM keeps stepping.
            System.Threading.Thread.Sleep(320);
            var latest = run.Latest;
            if (latest == null || latest.tick < startOfBlock+4 || latest.state != "RUNNING" ||
                Math.Abs(latest.time - latest.tick*.02) > .00001 || latest.pose == null ||
                latest.hardware["lf"].velocity == 0 || latest.hardware["odo"].x == null ||
                latest.hardware["imu"].yaw == null) throw new Exception("Simulation depends on WPF");
            int previous = initial;
            for (int i=0; i<20; i++) {
                var body = Get<Grid>("DriverBody");
                var toggle = Get<Button>("ModeToggle");
                var mode = toggle.Content;
                if (!studio.HandleTab(world,false) || !studio.HandleTab(world,true) ||
                    panel.Visibility == Visibility.Visible || toggle.Content != mode ||
                    !studio.HandleTab(world,false) || panel.Visibility != Visibility.Visible)
                    throw new Exception("Tab changed mode or repeated");
                var root = (FrameworkElement)window.Content;
                var size = new Size(1240,850);
                root.Measure(size);
                root.Arrange(new Rect(size));
                root.UpdateLayout();
                var fieldSize = world.RenderSize;
                var bounds = new Rect(new Point(),size);
                var current = i%2 == 0 ? body : monitor;
                var next = i%2 == 0 ? monitor : body;
                var region = current.TransformToAncestor(root).TransformBounds(new Rect(current.RenderSize));
                Click("ModeToggle");
                root.UpdateLayout();
                if (current.Visibility != Visibility.Collapsed || next.Visibility != Visibility.Visible ||
                    (string)toggle.Content != (next == monitor ? "Output Monitor" : "Driver Station") ||
                    panel.RenderSize != size || region.Width != bounds.Width || world.RenderSize != fieldSize ||
                    next.TransformToAncestor(root).TransformBounds(new Rect(next.RenderSize)) != region)
                    throw new Exception("Overlay geometry or mode mismatch");
                if (next == body) {
                    var left = Get<Grid>("DriverControls");
                    var right = Get<Grid>("DriverTelemetry");
                    if (left.TranslatePoint(new Point(left.ActualWidth,0),body) != right.TranslatePoint(new Point(),body))
                        throw new Exception("Driver Station seam");
                }
                await Task.Delay(42);
                int tick = Int32.Parse(Tick.Split(' ')[0]);
                if (tick < previous || studio.client != run || run.Recording != recording ||
                    world.Children[1] != robot || viewport.Field != field || world.Camera != camera ||
                    Field("State") != "RUNNING" || Get<TextBox>("StationTelemetry").Text != Log)
                    throw new Exception("Runtime or world replaced");
                previous = tick;
                if (i == 0 || i == 1 || i == 3)
                    Snapshot(folder, i==0 ? "output-v3.png" : i==1 ? "driver-v3.png" : "overlay-v3.png");
            }
            if (previous <= initial || pose != Get<TextBlock>("WorldPose").Text || encoder == Field("Encoder") ||
                imu != Field("Heading") || x != Field("X (mm)")) throw new Exception("Unbound chassis moved or stale motor");
            // The render timer drains Latest. Capture one whole frame before using its pose.
            Reply currentFrame=null;
            await WaitFor(()=>(currentFrame=run.Latest)!=null);
            var currentPose = currentFrame.pose;
            viewport.Update(currentPose);
            CheckChassis((ModelVisual3D)robot, currentPose);

            Console.WriteLine("PASS V3 one field, camera, 20 mode switches + Tab round trips + repeats, both modes, blocked WPF " +
                startOfBlock + " -> " + latest.tick + ", end " + previous + ", encoder " + encoder + " -> " +
                Field("Encoder") + ", yaw " + imu + " -> " + Field("Heading") + ", X " + x + " -> " + Field("X (mm)"));
        }

        static async Task Station(ComboBox modes, string folder)
        {
            if (Get<Grid>("Station").Visibility == Visibility.Visible || Get<Grid>("Monitor").Visibility == Visibility.Visible)
                throw new Exception("Expected full-width Driver Station world on startup");
            Click("OpenStation");
            var choices = Get<ListBox>("StationModes");
            var search = Get<TextBox>("StationSearch");
            var picker = Get<Border>("ModePicker");
            foreach (var kind in new[] { "Autonomous", "TeleOp", "Autonomous", "TeleOp" }) {
                Click("Select" + kind);
                var expected = modes.Items.Cast<Mode>().Where(m => m.kind == kind).ToArray();
                if (picker.Visibility != Visibility.Visible || !choices.Items.Cast<Mode>().SequenceEqual(expected) ||
                    Get<TextBlock>("PickerTitle").Text != (kind == "TeleOp" ? "Select TeleOp" : "Select Auto"))
                    throw new Exception("Wrong picker " + kind);
                Snapshot(folder, "picker-" + kind + ".png");
                if (kind == "TeleOp") Snapshot(folder, "picker-small.png", 1002, 620);
                var before = modes.SelectedItem;
                search.Text = "no-such-studio-program";
                if (choices.Items.Count != 0 || modes.SelectedItem != before || Get<Button>("ConfirmMode").IsEnabled)
                    throw new Exception("Search changed INIT target");
                search.Clear();
                if (expected.Length == 0) { Click("ClosePicker"); continue; }
                var label = Get<TextBlock>("StationMode");
                if (choices.SelectedItem != (expected.Contains(before) ? before : null))
                    throw new Exception("Picker retained a previous selection " + kind);
                choices.SelectedItem = expected[0];
                Click("ClosePicker");
                if (modes.SelectedItem != before) throw new Exception("Cancel changed INIT target");
                Click("Select" + kind);
                choices.SelectedItem = expected[0];
                Click("ConfirmMode");
                await WaitFor(() => Get<Button>("StationInit").IsEnabled);
                if (modes.SelectedItem != expected[0] || label.Text != expected[0].name ||
                    Get<TextBlock>("StationKind").Text != kind ||
                    picker.Visibility != Visibility.Collapsed || Get<Button>("StationStart").IsEnabled ||
                    Get<Button>("StationStop").IsEnabled || !Get<Button>("StationInit").IsEnabled)
                    throw new Exception("Bad selection " + kind);
            }
            Snapshot(folder, "driver-station.png");
            var probe = modes.Items.Cast<Mode>().Single(m => m.className == "fixture.MotionFeedback");
            modes.SelectedItem = probe;
            await WaitFor(() => Get<Button>("StationInit").IsEnabled);
            var inputs = Get<ComboBox>("InputModes");
            int original = inputs.SelectedIndex, changed = (original + 1) % inputs.Items.Count;
            inputs.SelectedIndex = changed;
            var telemetry = Get<TextBox>("StationTelemetry");
            var updated = Get<TextBlock>("StationUpdated");
            var runtime = Get<TextBlock>("StationRuntime");
            Click("StationInit");
            await WaitFor(() => Get<Button>("StationStart").IsEnabled && Field("State") == "INIT");
            if (Get<Button>("SelectAutonomous").IsEnabled || Get<Button>("SelectTeleOp").IsEnabled || Get<Button>("StationInit").IsEnabled ||
                !Get<Button>("CancelInit").IsEnabled || telemetry.Text != Log || runtime.Text != "INIT")
                throw new Exception("Invalid INIT controls or telemetry");
            string initTick = Tick;
            await WaitFor(() => Tick != initTick);
            if (Get<TextBlock>("StationTime").Text != "0.00 s")
                throw new Exception("Waiting time counted as running");
            Click("StationStart");
            await WaitFor(() => runtime.Text == "RUNNING" && Field("State") == "RUNNING" && Tick != "0 ticks");
            string first = updated.Text;
            await WaitFor(() => updated.Text != first && telemetry.Text == Log && Field("Encoder") != "0");
            await Continuity(folder);
            Snapshot(folder, "station-small.png", 1002, 620);
            Snapshot(folder, "station.png");
            if (window.FindName("Diagnostics") != null || window.FindName("Export") != null || Get<Button>("EditField").IsEnabled) throw new Exception("Unexpected toolbar during run");
            if (Get<Grid>("Station").Visibility != Visibility.Visible || Get<Border>("InputPanel").Visibility != Visibility.Visible)
                throw new Exception("Gamepads did not return with Driver Station");
            Click("StationStop");
            await WaitFor(() => runtime.Text == "STOPPED" && Field("State") == "STOPPED");
            string duration = Get<TextBlock>("StationTime").Text;
            if (duration == "0.00 s") throw new Exception("Missing runtime duration");
            string stopped = updated.Text;
            await Task.Delay(120);
            if (Get<TextBlock>("StationTime").Text != duration || updated.Text != stopped || telemetry.Text != Log || !studio.CanSaveReplay)
                throw new Exception("Bad STOP publication or replay");
            for (int i = 0; i < 2; i++) {
                if (i == 1) {
                    Click("StationInit");
                    await WaitFor(() => Get<Button>("StationStart").IsEnabled);
                    Click("StationStart");
                    await WaitFor(() => runtime.Text == "RUNNING" && Tick != "0 ticks");
                }
                Click("StationReset");
                await WaitFor(() => runtime.Text == "IDLE" && Get<Button>("StationInit").IsEnabled);
                if (Tick != "0 ticks" || telemetry.Text.Length != 0 || updated.Text.Length != 0 || studio.CanSaveReplay ||
                    modes.SelectedItem != probe || inputs.SelectedIndex != changed || Get<Button>("StationStart").IsEnabled)
                    throw new Exception("Unclean robot reset or lost settings");
            }
            inputs.SelectedIndex = original;
            // A second click during asynchronous compilation must wait for INIT
            // to finish, then stop the new OpMode without losing the connection.
            Click("StationInit");
            Click("StationStop");
            await WaitFor(() => runtime.Text == "STOPPED" && Get<Button>("StationInit").IsEnabled);
            Click("ModeToggle");
            if (Get<Grid>("Monitor").Visibility != Visibility.Visible) throw new Exception("Cannot return to monitor");
            Click("CloseStation");
            Console.WriteLine("PASS Driver Station selection, live telemetry, controls, layouts, navigation and both reset paths");
        }

        // Use an isolated project so negative cases never edit the imported sources or profiles.
        static async Task StationFailures(string[] args, string folder)
        {
            string root = Path.Combine(folder, "station-faults");
            string source = Directory.CreateDirectory(Path.Combine(root, "src", "main", "java")).FullName;
            string profile = Path.Combine(root, "hardware.json");
            File.WriteAllText(profile, "{}");
            string marker = Path.Combine(root, "entered-" + Guid.NewGuid().ToString("N"));
            string trigger = Path.Combine(root, "trigger-" + Guid.NewGuid().ToString("N"));
            File.WriteAllText(Path.Combine(source, "PausedFailure.java"),
                "import com.qualcomm.robotcore.eventloop.opmode.*; @TeleOp public class PausedFailure extends OpMode {" +
                "public void init(){} public void start(){ new Thread(() -> {" +
                "while (!java.nio.file.Files.exists(java.nio.file.Path.of(\"" + trigger.Replace("\\", "/") + "\"))) " +
                "try{Thread.sleep(10);}catch(InterruptedException done){return;}" +
                "throw new IllegalStateException(\"paused child fault\"); }).start(); } public void loop(){} }");
            File.WriteAllText(Path.Combine(source, "Blocked.java"),
                "import com.qualcomm.robotcore.eventloop.opmode.*; @TeleOp public class Blocked extends OpMode {" +
                "public void init() {try {java.nio.file.Files.createFile(java.nio.file.Path.of(\"" +
                marker.Replace("\\", "/") + "\")); Thread.sleep(30000);}" +
                "catch(InterruptedException e){telemetry.addLine(\"interrupted\");}" +
                "catch(java.io.IOException e){throw new RuntimeException(e);} } public void loop(){}" +
                "public void stop(){telemetry.addLine(\"cleaned\");}}");
            foreach (var program in new[] {
                new { name = "InitFailure", init = "throw new IllegalStateException(\"INIT failed\");", loop = "" },
                new { name = "LoopFailure", init = "", loop = "throw new IllegalStateException(\"loop failed\");" },
                new { name = "PublishFailure", init = "", loop = "telemetry.addData(\"bad\", \"%d\", \"text\"); telemetry.update();" }
            }) {
                File.WriteAllText(Path.Combine(source, program.name + ".java"),
                    "import com.qualcomm.robotcore.eventloop.opmode.*; @TeleOp(group=\"Test\") public class " +
                    program.name + " extends OpMode { public void init() {" + program.init +
                    "} public void loop() {" + program.loop + "} }");
            }
            foreach (string id in new[] { "AutoPass1", "Test1", "AutoPass3" }) {
                string kind = id == "Test1" ? "TeleOp" : "Autonomous";
                string display = id.Replace("AutoPass", "Auto Pass ");
                File.WriteAllText(Path.Combine(source, id + ".java"),
                    "import com.qualcomm.robotcore.eventloop.opmode.*; @" + kind + "(name=\"" + display +
                    "\", group=\"Test\") public class " + id + " extends OpMode {" +
                    "public void init() { telemetry.addData(\"Init\", getClass().getSimpleName()); telemetry.update(); }" +
                    "int waits; public void init_loop() {telemetry.addData(\"Init\",getClass().getSimpleName());" +
                    "telemetry.addData(\"Waits\", ++waits); telemetry.update();}" +
                    "public void loop() { telemetry.addData(\"Running\", getClass().getSimpleName()); telemetry.update(); } }");
            }
            var invalid = new StudioWindow(new[] { args[0], args[1], root, profile, profile });
            if (!((TextBox)invalid.Window.FindName("StationErrors")).Text.Contains("Input Error"))
                throw new Exception("Invalid input configuration not reported");
            invalid.Window.Close();
            studio = new StudioWindow(new[] { args[0], args[1], root, profile, args[4] });
            window = studio.Window;
            window.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
            Click("OpenStation");
            var errors = Get<TextBox>("StationErrors");
            await WaitFor(() => Get<Button>("StationInit").IsEnabled);
            if (Get<TextBlock>("StationConfigState").Text != "Configuration Error" || !errors.Text.Contains("Hardware Registration Error") || !errors.Text.Contains("motors"))
                throw new Exception("Bad profile blocked discovery or failed to report its cause");
            Click("ConfigureRobot");
            var editor = (Grid)Get<Grid>("ConfigureHost").Children[0];
            ConfigureTest.RowButton(window, "Profiles", 0, "Edit").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (((TextBlock)editor.FindName("Feedback")).Text.Length == 0 ||
                ((Grid)editor.FindName("DraftFields")).Visibility == Visibility.Visible)
                throw new Exception("Invalid hardware can still be edited");
            File.Copy(args[3], profile, true);
            ConfigureTest.RowButton(window, "Profiles", 0, "Edit").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (((Grid)editor.FindName("DraftFields")).Visibility != Visibility.Visible ||
                !((Button)editor.FindName("Apply")).IsEnabled) throw new Exception("Could not recover after invalid JSON");
            ((Button)editor.FindName("Back")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            ((Button)editor.FindName("Back")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            // Three selections without INIT in between. Run only the last confirmed class.
            foreach (string id in new[] { "AutoPass1", "Test1", "AutoPass3" }) {
                Click(id == "Test1" ? "SelectTeleOp" : "SelectAutonomous");
                var choices = Get<ListBox>("StationModes");
                choices.SelectedItem = choices.Items.Cast<Mode>().Single(m => m.className == id);
                Click("ConfirmMode");
                await WaitFor(() => Get<Button>("StationInit").IsEnabled);
                if (Get<TextBlock>("StationRuntime").Text != "SELECTED" ||
                    Get<TextBlock>("StationMode").Text != id.Replace("AutoPass", "Auto Pass ") ||
                    Get<TextBox>("StationTelemetry").Text.Length != 0) throw new Exception("Unconfirmed selection " + id);
            }
            Burst("StationInit");
            await WaitFor(() => Field("Init") == "AutoPass3" && Field("Waits") != null && Int32.Parse(Field("Waits")) >= 3);
            Burst("StationStart");
            await WaitFor(() => Field("Running") == "AutoPass3");
            Burst("StationStop");
            await WaitFor(() => Get<TextBlock>("StationRuntime").Text == "STOPPED");
            Console.WriteLine("PASS three consecutive WPF selections, only Auto Pass 3 initialized and running");

            foreach (string id in new[] { "AutoPass1", "Test1", "AutoPass3" }) {
                string kind = id == "Test1" ? "TeleOp" : "Autonomous";
                Click("Select" + kind);
                var choices = Get<ListBox>("StationModes");
                if (choices.Items.Cast<Mode>().Any(m => m.kind != kind))
                    throw new Exception("Mixed selector kinds");
                choices.SelectedItem = choices.Items.Cast<Mode>().Single(m => m.className == id);
                Click("ConfirmMode");
                await WaitFor(() => Get<Button>("StationInit").IsEnabled);
                var name = Get<TextBlock>("StationMode");
                if (name.Text != id.Replace("AutoPass", "Auto Pass ") || Get<TextBlock>("StationKind").Text != kind)
                    throw new Exception("Wrong current OpMode " + id);
                Snapshot(folder, "select-" + id + ".png");
                var content = (FrameworkElement)window.Content;
                var center = name.TranslatePoint(new Point(name.ActualWidth / 2, name.ActualHeight / 2), content);
                // The smoke window is rendered off-screen and does not receive OS input.
                DependencyObject hit = null;
                VisualTreeHelper.HitTest(content, item => {
                    var element = item as UIElement;
                    return element != null && (element.Visibility != Visibility.Visible || !element.IsHitTestVisible)
                        ? HitTestFilterBehavior.ContinueSkipSelfAndChildren : HitTestFilterBehavior.Continue;
                }, result => {
                    hit = result.VisualHit;
                    return HitTestResultBehavior.Stop;
                }, new PointHitTestParameters(center));
                if (hit != name) throw new Exception("Unexpected hit at program name: " + hit);
                for (; hit != null; hit = VisualTreeHelper.GetParent(hit))
                    if (hit is Button) throw new Exception("OpMode name opens a selector");
                Click("StationInit");
                await WaitFor(() => Get<Button>("StationStart").IsEnabled && Field("Init") == id);
                Click("StationStart");
                await WaitFor(() => Field("Running") == id && Tick != "0 ticks");
                if (Get<Button>("SelectAutonomous").IsEnabled || Get<Button>("SelectTeleOp").IsEnabled)
                    throw new Exception("Running OpMode can be replaced");
                Click("StationStop");
                await WaitFor(() => Get<TextBlock>("StationRuntime").Text == "STOPPED");
            }
            Console.WriteLine("PASS Auto Pass 1 -> Test1 -> Auto Pass 3: single display, hit test, Java INIT and RUNNING identities");
            foreach (string name in new[] { "InitFailure", "LoopFailure", "PublishFailure" }) {
                var modes = Get<ComboBox>("Modes");
                modes.SelectedItem = modes.Items.Cast<Mode>().Single(m => m.name == name && m.Category == "Test");
                await WaitFor(() => Get<Button>("StationInit").IsEnabled);
                Click("StationInit");
                if (name != "InitFailure") {
                    await WaitFor(() => Get<Button>("StationStart").IsEnabled);
                    Click("StationStart");
                }
                await WaitFor(() => Get<TextBlock>("StationRuntime").Text == "ERROR");
                string title = name == "InitFailure" ? "Runtime Initialization Error" :
                    name == "LoopFailure" ? "OpMode Execution Error" : "Telemetry Error";
                if (!errors.Text.Contains("at " + name + ".") || !errors.Text.Contains(name == "InitFailure" ? "[init]" : "[loop]") ||
                    !errors.Text.Split('\n')[0].Contains(title) || errors.Visibility != Visibility.Visible ||
                    !System.Text.RegularExpressions.Regex.IsMatch(errors.Text, @"^\d\d:\d\d:\d\d\.\d{3}") ||
                    Get<Button>("StationStart").IsEnabled || !Get<Button>("StationInit").IsEnabled)
                    throw new Exception("Invalid error panel or controls: " + errors.Text);
            }
            Snapshot(folder, "station-errors.png");
            Click("ToggleErrors");
            if (errors.Visibility != Visibility.Collapsed) throw new Exception("Error history did not collapse");
            Click("ToggleErrors");
            Click("StationReset");
            await WaitFor(() => Get<TextBlock>("StationRuntime").Text == "IDLE");
            if (Get<TextBox>("RuntimeError").Text != "" || Get<TextBlock>("StationTime").Text != "0.00 s")
                throw new Exception("Active error survived RESET");
            if (!errors.Text.Contains("loop failed") || !errors.Text.Contains("INIT failed"))
                throw new Exception("Missing error detail after reset");
            Console.WriteLine("PASS Driver Station five real error categories, timestamps, history and recovery");
            var all = Get<ComboBox>("Modes");
            all.SelectedItem = all.Items.Cast<Mode>().Single(m => m.name == "Blocked");
            await WaitFor(() => Get<Button>("StationInit").IsEnabled);
            Click("StationInit");
            await WaitFor(() => File.Exists(marker));
            Click("StationStop");
            await WaitFor(() => Get<TextBlock>("StationRuntime").Text == "STOPPED");
            File.Delete(marker);
            if (!Log.Contains("cleaned") || !Get<Button>("StationInit").IsEnabled || studio.CanSaveReplay)
                throw new Exception("Blocked init did not clean up safely");
            Console.WriteLine("PASS WPF STOP interrupts an entered 30s init callback, cleanup runs, connection stays usable");
            all.SelectedItem = all.Items.Cast<Mode>().Single(m => m.name == "PausedFailure");
            await WaitFor(() => Get<Button>("StationInit").IsEnabled);
            Click("StationInit");
            await WaitFor(() => Get<Button>("StationStart").IsEnabled);
            Click("StationStart");
            await WaitFor(() => Get<TextBlock>("StationRuntime").Text == "RUNNING");
            Click("Action");
            await WaitFor(() => Get<Button>("Step").IsEnabled);
            var pausedTick = Tick;
            File.WriteAllText(trigger, "release");
            await WaitFor(() => Get<TextBlock>("StationRuntime").Text == "ERROR");
            File.Delete(trigger);
            if (!errors.Text.Contains("paused child fault") || !errors.Text.Contains("[background]") || Tick != pausedTick ||
                Get<TextBlock>("StationThread").Text != "TERMINATED") throw new Exception("Stale paused state " +
                    pausedTick + " -> " + Tick + ", thread " + Get<TextBlock>("StationThread").Text + " " + errors.Text);
            Console.WriteLine("PASS WPF paused child failure, no clock advance, stopped thread and visible stack");
        }

        static void Burst(string name)
        {
            Click(name);
            var button = Get<Button>(name);
            for (int i = 0; i < 12; i++) button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }

        static async Task Linear(ComboBox modes)
        {
            var auto = modes.Items.Cast<Mode>().FirstOrDefault(m => m.className == "fixture.LinearProbe");
            if (auto == null) throw new Exception("Missing linear fixture");
            modes.SelectedItem = auto;
            await WaitFor(() => Get<Button>("StationInit").IsEnabled);
            Click("Action");
            await WaitFor(() => Log.Contains("waiting") && Tick != "0 ticks");
            if (Get<Button>("Step").IsEnabled || Get<TextBlock>("ModeState").Text != "INIT")
                throw new Exception("LinearOpMode did not wait for START");
            Click("Action");
            await WaitFor(() => Get<TextBlock>("ModeState").Text == "RUNNING");
            string start = Tick;
            await WaitFor(() => Tick != start);
            if (Get<Button>("Action").IsEnabled) throw new Exception("LinearOpMode pause enabled");
            Click("Stop");
            await WaitFor(() => Get<TextBlock>("ModeState").Text == "STOPPED");
            if (studio.CanSaveReplay || Get<TextBlock>("ThreadState").Text != "TERMINATED")
                throw new Exception("LinearOpMode stop or replay policy failed");
            Console.WriteLine("PASS WPF LinearProbe ready, START, live steps, STOP and thread termination");
        }

        static void Click(string name)
        {
            var button = Get<Button>(name);
            if (!button.IsEnabled) throw new Exception("Disabled control: " + name);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }

        static async Task WaitFor(Func<bool> ready)
        {
            for (int i = 0; i < 400; i++) {
                if (ready()) return;
                if (Get<TextBlock>("Status").Text == "出错") break;
                await Task.Delay(25);
            }
            throw new Exception(Get<TextBlock>("Status").Text + " " + Get<TextBox>("Log").Text);
        }

        static async Task EmptyWorkspace(string[] args)
        {
            string root = Directory.GetCurrentDirectory();
            string output = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "desktop-check");
            string dir = Directory.CreateDirectory(Path.Combine(output, "empty-" + Guid.NewGuid().ToString("N"))).FullName;
            string cache = Path.Combine(dir, "config", "workspace.path");
            var legacy = Path.Combine(dir, "workspace.txt");
            string other = Path.GetFullPath("runtime/fixtures/linear");
            string alternate = Path.GetFullPath("runtime/fixtures/configure");
            File.WriteAllText(legacy, other + Environment.NewLine);
            var migration = new WorkspaceHistory(root, cache, legacy);
            if (migration.Restore() != other || File.Exists(cache)) throw new Exception("Legacy restore mutated configuration");
            Parallel.For(0, 12, i => migration.Remember(i%2 == 0 ? other : alternate));
            var winner = migration.Restore();
            if (winner != other && winner != alternate) throw new Exception("Concurrent workspace update corrupted selection");
            using (File.Open(cache, FileMode.Open, FileAccess.Read, FileShare.None)) {
                if (migration.Restore() != null || migration.ReadError == null)
                    throw new Exception("Locked workspace read not reported");
                try {
                    migration.Remember(null);
                    throw new Exception("Unexpected locked write");
                } catch (IOException) { }
            }
            if (migration.Restore() != winner || Directory.GetFiles(Path.GetDirectoryName(cache), "*.tmp").Length != 0)
                throw new Exception("Failed workspace update lost previous selection");
            migration.Remember(null);
            if (migration.Restore() != null || migration.Invalid) throw new Exception("Legacy path resurrected");
            Console.WriteLine("PASS workspace legacy, 12 concurrent writers, exclusive lock, cleanup and explicit reset");
            cache = Path.Combine(dir, "fresh", "workspace.path");
            var history = new WorkspaceHistory(root, cache);
            var clean = (string[])args.Clone();
            clean[2] = history.Restore();
            clean[3] = "";
            clean[4] = Path.Combine(dir, "input.json");
            File.Copy(args[4], clean[4]);
            studio = new StudioWindow(clean, workspace: history);
            window = studio.Window;
            window.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
            await WaitFor(() => Get<TextBlock>("Status").Text == "无程序");
            if (Get<Button>("Action").IsEnabled || Get<ComboBox>("Modes").Items.Count != 0 ||
                Get<TextBlock>("Project").Text != "无项目" || File.Exists(cache) ||
                Get<TextBlock>("StationConfigState").Text != "Not Configured" ||
                Get<ItemsControl>("Registry").Items.Count != 0 || Get<TextBox>("StationErrors").Text != "")
                throw new Exception("Unexpected initial project");
            Snapshot(output, "empty-dashboard.png", 1020, 720);
            var external = Path.Combine(dir, "測試工程");
            var sources = Directory.CreateDirectory(Path.Combine(external, "src", "main", "java")).FullName;
            studio.SelectWorkspace(external);
            await WaitFor(() => Get<Button>("Reload").IsEnabled);
            if (Get<ComboBox>("Modes").Items.Count != 0 || Get<TextBlock>("Project").Text != "測試工程")
                throw new Exception("Injected program or altered project name");
            File.WriteAllText(Path.Combine(sources, "Test.java"),
                "import com.qualcomm.robotcore.eventloop.opmode.*; @TeleOp(name=\"測試 Test\",group=\"Test\") " +
                "public class Test extends OpMode { public void init(){} public void loop(){} }");
            Click("Reload");
            await WaitFor(() => Get<Button>("Reload").IsEnabled);
            if (Get<ComboBox>("Modes").Items.Cast<Mode>().Single().name != "測試 Test" ||
                Get<Button>("Action").IsEnabled || File.Exists(Path.Combine(dir,"default.json")))
                throw new Exception("User Test changed or implicit profile");
            Click("CloseProject");
            await WaitFor(() => Get<TextBlock>("Status").Text == "无程序");
            Console.WriteLine("PASS empty external project, reload user Test and preserve original names without config");
            Click("OpenStation");
            Click("ConfigureRobot");
            var editor = (Grid)Get<Grid>("ConfigureHost").Children[0];
            if (((ItemsControl)editor.FindName("Profiles")).Items.Count != 0 ||
                ((TextBlock)editor.FindName("Editing")).Text != "No Robot Configuration")
                throw new Exception("Startup file appeared as a configured robot");
            Snapshot(output, "empty-library.png");
            studio.Configuration.ImportConfiguration(args[3]);
            ((Button)editor.FindName("ReviewWiring")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            ((Button)editor.FindName("Apply")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitFor(() => ((DockPanel)editor.FindName("Editor")).IsEnabled);
            if (Get<ItemsControl>("Registry").Items.Count != 10) throw new Exception("JSON import failed");
            string export = Path.Combine(output, "roundtrip.json");
            var saved = RobotProfile.Parse(File.ReadAllText(new ProfileStore(null,true,dir).Active));
            studio.Configuration.WriteExport(saved, export);
            if (RobotProfile.Parse(File.ReadAllText(export)).Serialize() != saved.Serialize())
                throw new Exception("JSON export did not round trip");
            ((Button)editor.FindName("Back")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (Get<ItemsControl>("Registry").Items.Count != 10) throw new Exception("Imported hardware lost");
            string project = Path.GetFullPath("runtime/fixtures/configure");
            studio.SelectWorkspace(project);
            await WaitFor(() => Get<Button>("Action").IsEnabled);
            studio.SelectWorkspace(dir);
            if (Get<TextBlock>("Project").Text != "configure" || Get<TextBlock>("WorkspaceNotice").Visibility != Visibility.Visible)
                throw new Exception("Invalid selection replaced current project");
            window.Close();
            history = new WorkspaceHistory(root, cache);
            clean[2] = history.Restore();
            if (clean[2] != project) throw new Exception("Lost last successful selection");
            using (var child = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo {
                FileName = System.Diagnostics.Process.GetCurrentProcess().MainModule.FileName,
                Arguments = "--verify-workspace \"" + cache + "\" \"" + project + "\"",
                WorkingDirectory = dir, UseShellExecute = false, CreateNoWindow = true
            })) {
                if (!child.WaitForExit(10000) || child.ExitCode != 0) throw new Exception("Workspace restart failed");
            }
            Console.WriteLine("PASS new process restored workspace from another working directory");
            studio = new StudioWindow(clean, workspace: history);
            window = studio.Window;
            window.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
            await WaitFor(() => Get<Button>("Action").IsEnabled);
            if (Get<TextBlock>("Project").Text != "configure" ||
                !Get<ComboBox>("Modes").Items.Cast<Mode>().Any(m => m.className == "fixture.ShooterProbe"))
                throw new Exception("Restored workspace did not load TeamCode");
            Click("CloseProject");
            await WaitFor(() => Get<TextBlock>("Status").Text == "无程序");
            if (history.Restore() != null || history.Invalid || Get<ComboBox>("Modes").Items.Count != 0 ||
                Get<TextBlock>("Project").Text != "无项目" || Get<ItemsControl>("Registry").Items.Count != 10)
                throw new Exception("Closing project lost hardware or retained programs");
            window.Close();
            File.WriteAllText(cache, Path.Combine(dir, "missing"));
            clean[2] = history.Restore();
            studio = new StudioWindow(clean, workspace: history);
            window = studio.Window;
            window.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
            await WaitFor(() => Get<TextBlock>("Status").Text == "无程序");
            if (Get<Button>("Action").IsEnabled || Get<ComboBox>("Modes").Items.Count != 0 ||
                Get<TextBlock>("Project").Text != "无项目" ||
                Get<TextBlock>("WorkspaceNotice").Visibility != Visibility.Visible)
                throw new Exception("Missing workspace warning or fallback");
            if (!history.Invalid || File.Exists(Path.Combine(dir, "default.json"))) throw new Exception("Implicit default");
            window.Close();
            Console.WriteLine("PASS WPF empty launch, JSON import/export, user activation, Workspace switch, close and restore");
        }

        static async void Run(string[] args)
        {
            int result = 0;
            try {
                if (args.Length == 6 && args[5] == "--configuration-restart") {
                    await ConfigureTest.Reopen(args.Take(5).ToArray());
                    return;
                }
                if (args.Length == 6 && args[5] == "--robot-reopen") {
                    await RobotModelTest.Reopen(args.Take(5).ToArray());
                    return;
                }
                // Keep WPF's icon decoder on the dispatcher before worker-side Ui.Pick.
                if (Brand.Logo == null) throw new Exception("Missing application icon");
                if (args.Length==6 && args[5]=="--structure") {
                    await WiringEditorTest.Run();
                    return;
                }
                if (args.Length==5 || args[5]=="--default-model" || args[5]=="--default-reopen") {
                    await WiringDefaultTest.Run(args.Take(5).ToArray(),args.Length==6 && args[5]=="--default-reopen");
                    if (args.Length==6) return;
                }
                if (args.Length==5 || args[5]=="--wiring") {
                    await WiringDriveTest.Run(args);
                    await WiringEditorTest.Run();
                    await WiringRuntimeTest.Run(args);
                    if (args.Length==6) return;
                }
                if (args.Length==6 && args[5]=="--field-reopen") {
                    await FieldScenario(args.Take(5).ToArray(),true);
                    return;
                }
                await FieldScenario(args.Take(5).ToArray(),false);
                if (args.Length==6 && args[5]=="--field-editor") return;
                await Task.Run(()=>CollisionRuntimeTest.Run(args));
                if (args.Length == 6 && args[5] == "--collision-runtime") return;
                CollisionGenerationTest.Run();
                await CollisionEditorTest.Run();
                await RobotModelTest.Run(args.Take(5).ToArray());
                if (args.Length == 6 && args[5] == "--robot-model") return;
                await EmptyWorkspace(args);
                // The replay baseline is the explicit -Config file, regardless
                // of which robot the user last selected in their desktop.
                var history = new WorkspaceHistory(Directory.GetCurrentDirectory(),
                    Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "desktop-check", Guid.NewGuid().ToString("N"), "workspace.txt"));
                studio = new StudioWindow(args, restoreSelection: false, workspace: history);
                window = studio.Window;
                if (window.Title != ShellIdentity.Name || window.Icon == null ||
                    Get<Image>("StudioLogo").Source != window.Icon)
                    throw new Exception("Missing Studio window or header branding");
                Console.WriteLine("PASS WPF application title, window icon and header logo");
                window.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
                await WaitFor(() => Get<Button>("Action").IsEnabled);
                var modes = Get<ComboBox>("Modes");
                var mode = modes.Items.Cast<Mode>().First(m => m.className == "fixture.MotorCycle");
                modes.SelectedItem = mode;
                await WaitFor(() => Get<Button>("StationInit").IsEnabled);
                Click("Action");
                await WaitFor(() => Get<Button>("Step").IsEnabled);
                Click("Action");
                await WaitFor(() => Tick != "0 ticks");
                Click("Action"); // Pause, including any in-flight frame.
                await WaitFor(() => Get<Button>("Step").IsEnabled);
                string before = Tick;
                Click("Step");
                await WaitFor(() => Tick != before && Get<Button>("Step").IsEnabled);
                if (studio.CanSaveReplay) throw new Exception("Export offered before stop");

                var content = (FrameworkElement)window.Content;
                var size = new Size(1240, 790);
                content.Measure(size);
                content.Arrange(new Rect(size));
                content.UpdateLayout();
                new RenderTargetBitmap(1240, 790, 96, 96, PixelFormats.Pbgra32).Render(content);
                if (Get<ItemsControl>("Motors").Items.Count == 0 || Get<TextBox>("Log").Text.Length == 0)
                    throw new Exception("Expected motor data and telemetry");

                Click("Stop");
                await WaitFor(() => Get<TextBlock>("Status").Text == "已停止");
                var folder = Directory.CreateDirectory(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "desktop-check"));
                var path = Path.Combine(folder.FullName, "last.jsonl");
                studio.SaveReplay(path);
                var lines = File.ReadAllLines(path);
                if (lines.Length != Int32.Parse(Tick.Split(' ')[0]) + 3 ||
                    !lines.First().Contains(mode.className) || !lines[1].Contains("\"gamepad1\"") ||
                    !lines.Last().Contains("\"STOPPED\"") || lines.Any(line => !line.Contains("\"expected\":{")))
                    throw new Exception("Incomplete WPF replay");
                Console.WriteLine("PASS WPF lifecycle + render + export: " + mode.className);
                await Station(modes, folder.FullName);
                await Probe(modes, folder.FullName);
                studio.SelectWorkspace(Path.GetFullPath("runtime/fixtures/linear"));
                await WaitFor(() => Get<Button>("Action").IsEnabled);
                await Linear(modes);
                window.Close();
                await StationFailures(args, folder.FullName);
                window.Close();
                await ConfigureTest.Run(args, folder.FullName);
            } catch (Exception error) {
                Console.Error.WriteLine(error);
                result = 1;
            } finally { Application.Current.Shutdown(result); }
        }

        // Match StudioWindow.Main: construct before Application.Run, with no
        // DispatcherSynchronizationContext. The old offscreen tests missed this.
        static async void Startup(string[] args)
        {
            try {
                bool rendered = false;
                window.ContentRendered += delegate { rendered = true; };
                window.Show();
                var view = studio.dashboard.Viewport;
                bool expectFailure = args.Length > 5 && args[5] == "--field-error";
                await WaitFor(() => rendered && (view.Field != null || Get<TextBlock>("FieldError").Text.Length > 0));
                if (expectFailure) {
                    if (view.Field != null || Get<Button>("RetryField").Visibility != Visibility.Visible)
                        throw new Exception("Corruption did not enter diagnostics");
                    await WaitFor(() => Get<Button>("Action").IsEnabled);
                    Click("OpenStation");
                    Click("CloseStation");
                    Console.WriteLine("PASS safe error with live controls: " + Get<TextBlock>("FieldError").Text);
                } else {
                    var original = view.Field as System.Windows.Media.Media3D.Model3DGroup;
                    if (original == null || !original.IsFrozen || original.Children.Count != 13 ||
                        Math.Abs(original.Bounds.SizeX-6.38302) > .0001 || FieldAsset.Loads != 1)
                        throw new Exception("Startup failed: " + Get<TextBlock>("FieldError").Text);
                    Console.WriteLine("PASS pre-Run WPF construction, HWND rendered, 13 frozen modules, loads=1");
                    if (args.Length==7 && args[5]=="--stage4") {
                        await WaitFor(()=>Get<Button>("Action").IsEnabled && Get<Button>("CurrentRobotModel").IsEnabled);
                        Click("CurrentRobotModel");
                        var cards=Get<ItemsControl>("ModelsList");
                        await WaitFor(()=>cards.Items.Count==1 && Get<Button>("BioCopy").IsEnabled);
                        Click("BioCopy");
                        await WaitFor(()=>cards.Items.Count==2 || Get<Grid>("ModelsHost").IsEnabled &&
                            Get<TextBlock>("ModelsNotice").Foreground==Brushes.Firebrick);
                        if (cards.Items.Count!=2) throw new Exception(Get<TextBlock>("ModelsNotice").Text);
                        var copy=(RobotModels.Card)cards.Items[1];
                        await WaitFor(()=>copy.Preview!=null);
                        ConfigureTest.Descendants<Button>(cards).Single(b=>b.DataContext==copy && Equals(b.Tag,"Select"))
                            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        await WaitFor(()=>Get<TextBlock>("CurrentModelName").Text==copy.Name);
                        Click("ModelsBack");
                        var modes=Get<ComboBox>("Modes");
                        modes.SelectedItem=modes.Items.Cast<Mode>().Single(m=>m.className=="org.firstinspires.ftc.teamcode.teleop.go");
                        await WaitFor(()=>Get<Button>("StationInit").IsEnabled);
                        Click("Action");
                        await WaitFor(()=>Get<Button>("StationStart").IsEnabled);
                        Click("Action");
                        Reply actual=null;
                        await WaitFor(()=>(actual=studio.client.Latest)!=null && actual.physics!=null && actual.tick>35 &&
                            actual.physics.axes.Single(a=>a.Role=="Flywheel").Rpm>1000);
                        var f=actual.physics;
                        if (f.pieces.All(p=>p.Id!="piece-1") || f.ms!=20*actual.tick) throw new Exception("Stage 4 WPF desync");
                        if (Get<Grid>("Station").Visibility==Visibility.Visible) Click("CloseStation");
                        Get<Expander>("DrivePanel").IsExpanded=true;
                        view.Zoom(800);
                        await WaitFor(()=>Get<TextBlock>("DriveReadings").Text.Contains("Flywheel"));
                        Snapshot(args[6],"official.png");
                        var watch=System.Diagnostics.Stopwatch.StartNew();
                        var before=studio.client.LastCompletedTick;
                        await Task.Delay(5000);
                        var rate=(studio.client.LastCompletedTick-before)/watch.Elapsed.TotalSeconds;
                        Console.WriteLine("PASS WPF BioBuzz card -> go, {0} pieces, {1} axes, {2:F2} Hz",
                            f.pieces.Length,f.axes.Length,rate);
                        Click("Stop");
                        await WaitFor(()=>Get<TextBlock>("ModeState").Text=="STOPPED" && studio.CanSaveReplay);
                        studio.SaveReplay(Path.Combine(Path.GetDirectoryName(args[3]),"bio.jsonl"));
                    }
                    if (args.Length == 7 && args[5] == "--stage3") {
                        await WaitFor(() => Get<Button>("Action").IsEnabled);
                        var modes = Get<ComboBox>("Modes");
                        modes.SelectedItem = modes.Items.Cast<Mode>().Single(m => m.className == "fixture.DriveProbe");
                        await WaitFor(() => Get<Button>("StationInit").IsEnabled);
                        Click("Action");
                        await WaitFor(() => Get<Button>("StationStart").IsEnabled);
                        Click("Action");
                        Reply actual=null;
                        await WaitFor(() => (actual=studio.client.Latest)!=null && actual.physics!=null &&
                            actual.pose.xMm>80 && actual.physics.contacts>=4 && actual.hardware["lf"].encoder>0);
                        if (Get<Grid>("Station").Visibility==Visibility.Visible) Click("CloseStation");
                        Get<Expander>("DrivePanel").IsExpanded=true;
                        view.Zoom(480);
                        await WaitFor(()=>Get<TextBlock>("DriveReadings").Text.Contains("Bepu"));
                        Snapshot(args[6],"official.png");
                        Console.WriteLine("PASS Java/WPF official tick {0} X {1:F2} mm contacts {2}",
                            actual.tick,actual.pose.xMm,actual.physics.contacts);
                        var watch=System.Diagnostics.Stopwatch.StartNew();
                        var before=studio.client.LastCompletedTick;
                        await Task.Delay(5000);
                        var rate=(studio.client.LastCompletedTick-before)/watch.Elapsed.TotalSeconds;
                        Console.WriteLine("WPF live control {0:F2} Hz / physics {1:F2} Hz",rate,rate*4);
                        Click("Stop");
                        await WaitFor(()=>Get<TextBlock>("ModeState").Text=="STOPPED" && studio.CanSaveReplay);
                        studio.SaveReplay(Path.Combine(Path.GetDirectoryName(args[3]),"drive.jsonl"));
                    }
                    if (args.Length > 5 && args[5] == "--field-run") {
                        await WaitFor(() => Get<Button>("Action").IsEnabled);
                        var modes = Get<ComboBox>("Modes");
                        modes.SelectedItem = modes.Items.Cast<Mode>().Single(m => m.className == "fixture.MotionFeedback");
                        await WaitFor(() => Get<Button>("StationInit").IsEnabled);
                        Click("Action");
                        await WaitFor(() => Get<Button>("StationStart").IsEnabled);
                        Click("Action");
                        await WaitFor(() => Field("State") == "RUNNING" && Field("X (mm)") != null);
                        var process = System.Diagnostics.Process.GetCurrentProcess();
                        var client = studio.client;
                        var timer = System.Diagnostics.Stopwatch.StartNew();
                        int next = 0, steps = 0;
                        while (timer.Elapsed.TotalSeconds < Int32.Parse(args[6])) {
                            if (steps++ % 5 == 0) studio.HandleTab(window,false);
                            if (steps % 10 == 0) Click("ModeToggle");
                            view.Drag(new Vector(2,0),false);
                            if (view.Field != original || FieldAsset.Loads != 1 || client != studio.client ||
                                Field("State") != "RUNNING") throw new Exception("Unexpected reload or stop");
                            if (timer.Elapsed.TotalSeconds >= next) {
                                process.Refresh();
                                Console.WriteLine("MEM t={0} ws={1} private={2} managed={3} peak={4} tick={5}",
                                    timer.ElapsedMilliseconds, process.WorkingSet64, process.PrivateMemorySize64,
                                    GC.GetTotalMemory(false), process.PeakWorkingSet64, Tick);
                                next += 5;
                            }
                            await Task.Delay(95);
                        }
                        Click("Stop");
                        await WaitFor(() => Field("State") == "STOPPED");
                        Console.WriteLine("PASS field soak actions=" + steps + " final=" + Tick);
                    }
                }
                window.Close();
                if (args.Length > 5) Application.Current.Shutdown(0);
                else Run(args);
            } catch (Exception error) {
                Console.Error.WriteLine(error);
                window.Close();
                Application.Current.Shutdown(1);
            }
        }

        static async void CheckLanguage(string[] args)
        {
            int result = 1;
            try {
                bool english = args[7] == "en-US";
                string folder = Path.GetDirectoryName(args[6]);
                window.Show();
                await WaitFor(() => Get<TextBlock>("Status").Text == (english ? "No OpModes" : "无程序"));
                await WaitFor(() => studio.dashboard.Viewport.Field != null);
                if (!String.Equals(window.Language.IetfLanguageTag, args[7], StringComparison.OrdinalIgnoreCase) ||
                    System.Globalization.CultureInfo.CurrentUICulture.Name != args[7] ||
                    Get<ComboBox>("Modes").Items.Count != 0 || Get<Button>("Action").IsEnabled ||
                    Get<TextBlock>("Project").Text != (english ? "No project" : "无项目"))
                    throw new Exception("Startup " + window.Language.IetfLanguageTag + " " + System.Globalization.CultureInfo.CurrentUICulture.Name + " " + Get<TextBlock>("Project").Text);
                var client = studio.client;
                if (args[8] == "switch") { Click("LanguageSwitch"); english = !english; }
                string language = english ? "en-US" : "zh-CN";
                if (client != studio.client || !String.Equals(window.Language.IetfLanguageTag, language, StringComparison.OrdinalIgnoreCase) ||
                    Get<TextBlock>("Project").Text != (english ? "No project" : "无项目") ||
                    (string)Get<Button>("Reload").Content != (english ? "Reload" : "重新加载") ||
                    (string)Get<Button>("CloseProject").ToolTip != (english ? "Close project" : "关闭项目") ||
                    (string)Get<Button>("Action").Content != (english ? "Init" : "初始化"))
                    throw new Exception("Main toolbar language mismatch");
                await WaitFor(() => Get<Button>("CurrentRobotModel").IsEnabled);
                window.Width = 1020;
                window.UpdateLayout();
                if (Get<TextBlock>("CurrentModelName").Text != (english ? "Default Robot" : "默认机器人") ||
                    Get<TextBlock>("ModelCaption").Text != (english ? "Current Robot Model" : "当前机器人模型") ||
                    Get<Button>("CurrentRobotModel").ActualWidth < 160) throw new Exception("Current model header");
                Snapshot(folder, language + "-home.png", 1020,720);
                Click("CurrentRobotModel");
                await WaitFor(() => Get<ItemsControl>("ModelsList").Items.Count == 1);
                var card = (RobotModels.Card)Get<ItemsControl>("ModelsList").Items[0];
                await WaitFor(() => card.Preview != null);
                if (card.CurrentLabel != (english ? "CURRENT" : "当前使用") ||
                    (string)Get<Button>("ModelEditor").Content != (english ? "Model Editor →" : "模型编辑器 →") ||
                    Get<TextBlock>("ModelsTitle").Text != (english ? "Robot Models" : "机器人模型") ||
                    !card.Entry.BuiltIn || studio.HandleTab(window, false)) throw new Exception("Robot Models language or Tab");
                Snapshot(folder, language + "-models.png");
                Click("ModelsBack");
                window.Width = 1440;
                window.UpdateLayout();
                if (Get<TextBlock>("Connection").Text != (english ? "Java connected" : "Java 通信正常"))
                    throw new Exception("Diagnostics language mismatch");
                if ((string)Get<Button>("EditField").Content != (english ? "Field Editor" : "场地编辑")) throw new Exception("Editor language");
                Click("OpenStation");
                if (Get<TextBlock>("StationInitState").Text != (english ? "Not initialized" : "未初始化"))
                    throw new Exception("Station language mismatch");
                Snapshot(folder, language + "-station.png");
                Click("ModeToggle");
                if (Get<TextBlock>("Heading").Text != (english ? "Telemetry" : "程序遥测"))
                    throw new Exception("Monitor language mismatch");
                Snapshot(folder, language + "-monitor.png");
                Click("ConfigureRobot");
                var editor = (Grid)Get<Grid>("ConfigureHost").Children[0];
                if ((string)((Button)editor.FindName("Back")).ToolTip != (english ? "Back (Esc)" : "返回上一级 (Esc)") ||
                    ((ItemsControl)editor.FindName("Profiles")).Items.Count != 0)
                    throw new Exception("Configuration language mismatch or implicit profile");
                Snapshot(folder, language + "-settings.png");
                ((Button)editor.FindName("NewProfile")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var name = (TextBox)editor.FindName("FileName");
                name.Text = "測試機器人 / 简体";
                if (name.Text != "測試機器人 / 简体" || System.Windows.Automation.AutomationProperties.GetName(name)
                        != (english ? "Configuration name" : "配置名称")) throw new Exception("Dialog or input language");
                Snapshot(folder, language + "-dialog.png");
                ((Button)editor.FindName("CancelName")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if (File.Exists(Path.Combine(folder, "default.json"))) throw new Exception("Default config recreated");
                Console.WriteLine("PASS language process " + System.Diagnostics.Process.GetCurrentProcess().Id +
                    " host=" + args[9] + " startup=" + args[7] + " final=" + language + " seven views, input intact");
                result = 0;
            } catch (Exception e) { Console.Error.WriteLine(e); }
            finally { window.Close(); Application.Current.Shutdown(result); }
        }

        [STAThread]
        public static int Main(string[] args)
        {
            if (args.Length == 3 && args[0] == "--verify-workspace")
                return new WorkspaceHistory(Directory.GetCurrentDirectory(), args[1]).Restore() == args[2] ? 0 : 1;
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            if (args.Length == 10 && args[5] == "--language") {
                System.Threading.Thread.CurrentThread.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo(args[9]);
                Brand.InitializeLanguage(args[6]);
                args[2] = args[3] = null;
                studio = new StudioWindow(args.Take(5).ToArray(), workspace: new WorkspaceHistory(".", args[6] + ".workspace"));
                window = studio.Window;
                window.WindowStartupLocation = WindowStartupLocation.Manual;
                window.Left = SystemParameters.VirtualScreenLeft - 2000;
                window.ShowActivated = window.ShowInTaskbar = false;
                app.Dispatcher.BeginInvoke(new Action(delegate { CheckLanguage(args); }));
            } else if (args.Length == 6 && (args[5] == "--structure" || args[5] == "--default-model" || args[5] == "--default-reopen" || args[5] == "--wiring" ||
                        args[5] == "--configuration-restart" || args[5] == "--robot-model" ||
                        args[5] == "--robot-reopen" || args[5] == "--field-editor" || args[5] == "--field-reopen" || args[5] == "--collision-runtime")) {
                app.Dispatcher.BeginInvoke(new Action(delegate { Run(args); }));
            } else {
                studio = new StudioWindow(args.Take(5).ToArray(), restoreSelection:false);
                window = studio.Window;
                window.WindowStartupLocation = WindowStartupLocation.Manual;
                window.Left = SystemParameters.VirtualScreenLeft-2000;
                window.ShowActivated = window.ShowInTaskbar = false;
                app.Dispatcher.BeginInvoke(new Action(delegate { Startup(args); }));
            }
            return app.Run();
        }
    }
}
