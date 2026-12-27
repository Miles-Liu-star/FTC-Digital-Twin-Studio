using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Studio
{
    internal sealed class DeviceRow : INotifyPropertyChanged
    {
        Device reading;
        public string Name { get; private set; }
        public string Direction { get { return reading.direction == "REVERSE" ? "反" : "正"; } }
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
        readonly TextBlock sensors, time, tick, heading, source;
        readonly StackPanel empty;
        readonly TextBox log;
        readonly ScrollViewer hardware;
        readonly ItemsControl motors, servos;
        readonly Dictionary<string, DeviceRow> rows = new Dictionary<string, DeviceRow>();

        public Dashboard(Window window)
        {
            sensors = (TextBlock)window.FindName("Sensors");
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
            hardware.Visibility = Visibility.Collapsed;
            empty.Visibility = Visibility.Visible;
            sensors.Text = "";
            time.Text = "0.00 s";
            tick.Text = "0 ticks";
            motors.Items.Clear();
            servos.Items.Clear();
            rows.Clear();
        }

        public void Display(string message, bool error = false)
        {
            heading.Text = error ? "运行错误" : "程序遥测";
            heading.Foreground = error ? Brushes.Firebrick : Brushes.MidnightBlue;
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
            if (mode == null) Display("未找到可用的 OpMode。请检查 FTC 项目目录。");
            else if (mode.supported == false) Display("当前版本暂不支持该程序。\n\n" + mode.reason);
            else Display("点击「初始化」编译所选程序并加载虚拟硬件。\n"
                         + "迭代式 OpMode 可暂停和单步。LinearOpMode 在独立线程中运行。\n\n"
                         + "请仅运行受信任的项目。程序将在本机 Java 进程中执行。");
        }

        public void Render(Reply reply)
        {
            time.Text = reply.time.ToString("F2") + " s";
            tick.Text = reply.tick + " ticks";
            if (reply.telemetry != null)
                Display(String.Join(Environment.NewLine, reply.telemetry));
            if (reply.hardware == null) return;
            hardware.Visibility = Visibility.Visible;
            empty.Visibility = Visibility.Collapsed;
            var readings = new List<string>();
            foreach (var pair in reply.hardware) {
                var data = pair.Value;
                if (data.type == "crservo") {
                    readings.Add(String.Format("CR Servo / {0}   功率 {1:F2}   {2}", pair.Key, data.power, data.direction));
                    continue;
                }
                if (data.type == "imu") {
                    readings.Add(String.Format("{0}   航向 {1}°   俯仰 {2}°   横滚 {3}°   Z 轴 {4}°/s",
                        pair.Key, Number(data.yaw), Number(data.pitch), Number(data.roll), Number(data.yawRate)));
                    continue;
                }
                if (data.type == "pinpoint") {
                    readings.Add(String.Format("Pinpoint / {0}   {1}   X {2}   Y {3} mm   航向 {4}°",
                        pair.Key, data.status, Number(data.x), Number(data.y), Number(data.heading)));
                    continue;
                }
                if (data.type != "motor" && data.type != "servo") continue;
                DeviceRow row;
                if (!rows.TryGetValue(pair.Key, out row)) {
                    rows.Add(pair.Key, row = new DeviceRow(pair.Key, data));
                    (data.type == "motor" ? motors : servos).Items.Add(row);
                } else row.Update(data);
            }
            sensors.Text = String.Join(Environment.NewLine, readings);
        }

        static string Number(double? value) { return value.HasValue ? value.Value.ToString("F1") : "—"; }
    }
}
