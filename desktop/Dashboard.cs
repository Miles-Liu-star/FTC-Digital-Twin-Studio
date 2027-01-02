using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows.Automation;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Studio
{
    internal sealed class DeviceRow : INotifyPropertyChanged
    {
        Device reading;
        public string Name { get; private set; }
        public string Direction { get { return reading.direction == "REVERSE" ? Ui.Pick("反", "Rev") : Ui.Pick("正", "Fwd"); } }
        public double Power { get { return reading.power; } }
        public string PowerText { get { return Power.ToString("F2"); } }
        public Brush Color { get { return Power < 0 ? Brushes.Coral : Brushes.RoyalBlue; } }
        public string Velocity { get { return reading.velocity.ToString("F1"); } }
        public int Encoder { get { return reading.encoder; } }
        public double Position { get { return reading.position ?? 0; } }
        public string PositionText { get { return reading.position.HasValue ? Position.ToString("F3") : "—"; } }

        public DeviceRow(string name, Device device) { Name = name; reading = device; }

        public event PropertyChangedEventHandler PropertyChanged;
        public void Update(Device value)
        {
            reading = value;
            if (PropertyChanged != null) PropertyChanged(this, new PropertyChangedEventArgs(null));
        }
    }

    internal sealed class Dashboard
    {
        readonly Expander drivePanel;
        readonly TextBlock driveReadings;
        readonly TextBlock sensors, stationSensors, time, tick, heading, source;
        readonly StackPanel empty, liveInputs;
        readonly SensorView scene;
        internal readonly SimulationViewport Viewport;
        readonly Dictionary<string,FrameworkElement> inputRows = new Dictionary<string,FrameworkElement>();
        readonly object inputLock = new object();
        Dictionary<string,object> inputs = new Dictionary<string,object>();
        readonly TextBox log;
        readonly ScrollViewer hardware;
        readonly ItemsControl motors, servos;
        readonly Dictionary<string, DeviceRow> rows = new Dictionary<string, DeviceRow>();

        public Dashboard(Window window)
        {
            drivePanel=(Expander)window.FindName("DrivePanel");
            driveReadings=(TextBlock)window.FindName("DriveReadings");
            Viewport = new SimulationViewport(window);
            scene = new SensorView(window);
            sensors = (TextBlock)window.FindName("Sensors");
            stationSensors = (TextBlock)window.FindName("StationSensors");
            liveInputs = (StackPanel)window.FindName("LiveInputs");
            empty = (StackPanel)window.FindName("Empty");
            time = (TextBlock)window.FindName("Time");
            tick = (TextBlock)window.FindName("Tick");
            heading = (TextBlock)window.FindName("Heading");
            source = (TextBlock)window.FindName("Source");
            log = (TextBox)window.FindName("Log");
            hardware = (ScrollViewer)window.FindName("Hardware");
            motors = (ItemsControl)window.FindName("Motors");
            servos = (ItemsControl)window.FindName("Servos");
            Clear();
        }

        public void Clear()
        {
            drivePanel.Visibility=Visibility.Collapsed;
            hardware.Visibility = Visibility.Collapsed;
            empty.Visibility = Visibility.Visible;
            sensors.Text = stationSensors.Text = "";
            scene.Clear();
            Viewport.Update(null);
            liveInputs.Children.Clear();
            inputRows.Clear();
            lock (inputLock) inputs.Clear();
            time.Text = "0.00 s";
            tick.Text = "0 ticks";
            motors.Items.Clear();
            servos.Items.Clear();
            rows.Clear();
        }

        public void Display(string message, bool error = false)
        {
            heading.Text = error ? Ui.Pick("运行错误", "Runtime error") : Ui.Pick("程序遥测", "Telemetry");
            heading.Foreground = error ? Brushes.LightSalmon : Brushes.White;
            if (log.Text == message) return;
            var scroll = error ? 0 : log.VerticalOffset;
            log.Text = message;
            log.ScrollToVerticalOffset(scroll);
        }

        public void Select(Mode mode)
        {
            Clear();
            source.Text = mode == null ? "" : mode.name;
            source.ToolTip = mode == null ? "" : mode.className;
            Describe(mode);
        }

        internal void Describe(Mode mode)
        {
            if (mode == null) Display(Ui.Pick("未找到可用的 OpMode。请检查 FTC 项目目录。", "No available OpModes. Check your project directory."));
            else if (mode.supported == false) Display(Ui.Pick("当前版本暂不支持该程序。\n\n", "Unsupported OpMode.\n\n") + mode.reason);
            else Display(Ui.Pick("点击「初始化」编译所选程序并加载虚拟硬件。\n", "Click Init to compile and load virtual hardware.\n")
                         + Ui.Pick("迭代式 OpMode 可暂停和单步。LinearOpMode 在独立线程中运行。\n\n", "Iterative OpModes support pause and step. LinearOpMode runs independently.\n\n")
                         + Ui.Pick("请仅运行受信任的项目。程序将在本机 Java 进程中执行。", "Run only trusted projects. Code executes in a local Java process."));
        }

        public void Render(Reply reply)
        {
            drivePanel.Visibility=reply.physics==null ? Visibility.Collapsed : Visibility.Visible;
            if (reply.physics!=null && drivePanel.IsExpanded) driveReadings.Text=reply.physics.Describe(reply);
            Viewport.Update(reply.pose,reply.physics);
            time.Text = reply.time.ToString("F2") + " s";
            tick.Text = reply.tick + " ticks";
            if (reply.telemetry != null)
                Display(String.Join(Environment.NewLine, reply.telemetry));
            if (reply.hardware == null || reply.hardware.Count == 0) return;
            hardware.Visibility = Visibility.Visible;
            empty.Visibility = Visibility.Collapsed;
            scene.Render(reply);
            var readings = new List<string>();
            foreach (var pair in reply.hardware) {
                var data = pair.Value;
                if (data.type == "crservo") {
                    readings.Add(String.Format(Ui.Pick("CR Servo / {0}   功率 {1:F2}   {2}", "CR Servo / {0}   Power {1:F2}   {2}"), pair.Key, data.power, data.direction));
                    continue;
                }
                if (data.type == "imu") {
                    readings.Add(String.Format(Ui.Pick("{0}   航向 {1}°   俯仰 {2}°   横滚 {3}°   Z 轴 {4}°/s", "{0}   Yaw {1}°   Pitch {2}°   Roll {3}°   Z {4}°/s"),
                        pair.Key + " · " + data.model, Number(data.yaw), Number(data.pitch), Number(data.roll), Number(data.yawRate)));
                    continue;
                }
                if (data.type == "pinpoint") {
                    readings.Add(String.Format(Ui.Pick("Pinpoint / {0}   {1}   X {2}   Y {3} mm   航向 {4}°", "Pinpoint / {0}   {1}   X {2}   Y {3} mm   Heading {4}°"),
                        pair.Key, data.status, Number(data.x), Number(data.y), Number(data.heading)));
                    continue;
                }
                if (data.type != "motor" && data.type != "servo") {
                    string text = SensorReading(data);
                    if (text != null) readings.Add(pair.Key + "   " + text);
                    if (data.type == "analog" || data.type == "touch" || data.type == "digital")
                        InputRow(pair.Key, data, reply.state == "RUNNING" || reply.state == "INIT");
                    continue;
                }
                DeviceRow row;
                if (!rows.TryGetValue(pair.Key, out row)) {
                    rows.Add(pair.Key, row = new DeviceRow(pair.Key, data));
                    (data.type == "motor" ? motors : servos).Items.Add(row);
                } else row.Update(data);
            }
            sensors.Text = String.Join(Environment.NewLine, readings);
            stationSensors.Text = reply.hardware.Values.Any(d => SensorReading(d) != null) ? sensors.Text : "";
        }

        static string SensorReading(Device d)
        {
            switch (d.type) {
                case "analog": return d.voltage.ToString("F2") + " V";
                case "touch": return d.pressed ? "● Pressed" : "○ Not Pressed";
                case "digital": return d.mode + (d.high ? " · HIGH" : " · LOW");
                case "led": return d.lit ? "● LED ON" : "○ LED OFF";
                case "color":
                case "distance":
                    string range = !d.hasRange ? "" : d.distanceMm.HasValue ? Number(d.distanceMm) + " mm" : Ui.Pick("超出量程", "Out of range");
                    return d.type == "distance" ? range : String.Format(Ui.Pick("RGBA {0}/{1}/{2}/{3}   色号 {4}   {5}", "RGBA {0}/{1}/{2}/{3}   Color {4}   {5}"),
                        d.red,d.green,d.blue,d.alpha,d.colorNumber,range);
                default: return null;
            }
        }

        public Dictionary<string,object> TakeInputs()
        {
            lock (inputLock) {
                if (inputs.Count == 0) return null;
                var frame = inputs;
                inputs = new Dictionary<string,object>();
                return frame;
            }
        }

        void InputRow(string name, Device data, bool active)
        {
            FrameworkElement row;
            bool analog = data.type == "analog";
            if (!inputRows.TryGetValue(name, out row)) {
                var panel = new DockPanel { Margin = new Thickness(0,3,0,3) };
                panel.Children.Add(new TextBlock { Text = name, Width = 88, ToolTip = name,
                    TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
                FrameworkElement control;
                if (analog) {
                    var slider = new Slider { Minimum = 0, Maximum = 3.3, TickFrequency = 0.01, IsSnapToTickEnabled = true,
                        AutoToolTipPlacement = System.Windows.Controls.Primitives.AutoToolTipPlacement.TopLeft,
                        AutoToolTipPrecision = 2, Value = data.voltage, VerticalAlignment = VerticalAlignment.Center };
                    slider.ValueChanged += delegate { lock (inputLock) inputs[name] = slider.Value; };
                    control = slider;
                } else {
                    var toggle = new CheckBox { Foreground = Brushes.White, Content = data.type == "touch" ? "Pressed" : "HIGH",
                        IsChecked = data.type == "touch" ? data.pressed : data.high, VerticalAlignment = VerticalAlignment.Center };
                    toggle.Click += delegate { lock (inputLock) inputs[name] = toggle.IsChecked == true; };
                    control = toggle;
                }
                AutomationProperties.SetName(control,name);
                if (data.source == "SCENE") {
                    var follow = new CheckBox { Foreground = Brushes.White, Content = Ui.Pick("跟随场景", "Follow scene"), IsChecked = true, Margin = new Thickness(10,0,0,0),
                        VerticalAlignment = VerticalAlignment.Center };
                    control.IsEnabled = false;
                    follow.Click += delegate {
                        control.IsEnabled = follow.IsChecked != true;
                        lock (inputLock) inputs[name] = !control.IsEnabled ? null : analog ? (object)((Slider)control).Value : ((CheckBox)control).IsChecked;
                    };
                    DockPanel.SetDock(follow,Dock.Right);
                    panel.Children.Add(follow);
                }
                panel.Children.Add(control);
                liveInputs.Children.Add(panel);
                inputRows.Add(name, row = panel);
            }
            row.Visibility = data.mode == "OUTPUT" ? Visibility.Collapsed : Visibility.Visible;
            row.IsEnabled = active && data.mode != "OUTPUT";
            if (!row.IsEnabled) lock (inputLock) inputs.Remove(name);
        }

        static string Number(double? value) { return value.HasValue ? value.Value.ToString("F1") : "—"; }
    }
}
