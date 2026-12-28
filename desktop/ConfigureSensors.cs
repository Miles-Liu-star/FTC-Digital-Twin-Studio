using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using Json = System.Collections.Generic.Dictionary<string, object>;

namespace Studio
{
    internal sealed partial class ConfigureRobot
    {
        static readonly string[] CategoryTitles = {
            "DC Motors", "Servos", "Continuous Rotation Servos", "Digital Devices", "Analog Devices", "I2C Devices"
        };
        static readonly string[] Banks = { "Motor", "Servo", "Servo", "Digital", "AnalogInput", "I2C" };
        static readonly string[] CategoryHints = {
            "每个 Hub 有四个独立电机端口。点击端口设置名称和方向。",
            "Servo 和 CR Servo 共用六个 PWM 端口。列表同时显示占用这些端口的连续旋转舵机。",
            "CR Servo 和 Servo 共用六个 PWM 端口。列表同时显示占用这些端口的标准舵机。",
            "D0–D7 独立分配。Touch 为输入，LED 为输出。运行中可在虚拟硬件面板改变输入。",
            "A0–A3 支持 0–3.3 V。可手动给定电压或按场景距离采样。",
            "P0–P3 分别连接 Bus 0–3。同总线可添加多个不同地址的设备。Control Hub 的 P0 仅用于内置 IMU。"
        };
        bool BuiltIn { get { return device != null && device.Kind == "IMU"; } }
        static int CategoryOf(RobotDevice d)
        {
            return d.Kind == "CRServo" ? 2 : Array.IndexOf(Banks, d.Bank);
        }

        string[] Kinds()
        {
            switch (bank) {
                case "Servo": return category == 2 ? new[] { "CRServo","Servo" } : new[] { "Servo","CRServo" };
                case "Digital": return SensorCatalog.Digital;
                case "I2C": return SensorCatalog.External;
                default: return new[] { bank };
            }
        }

        void BindSensors()
        {
            var scene = Get<TextBox>("SceneTargets");
            scene.TextChanged += delegate {
                if (syncing) return;
                draft.SceneText = scene.Text;
                Edit(false);
            };
        }

        void Caption(StackPanel group, string text)
        {
            group.Children.Add(new TextBlock { Style = (Style)page.FindResource("Label"), Text = text });
        }

        static object Value(Json fields, string key)
        {
            object value;
            return fields.TryGetValue(key, out value) ? value : null;
        }

        void Choice(StackPanel group, string title, string key, string[] options, int index, Action<int> change)
        {
            Caption(group, title);
            var box = new ComboBox { Name = key, ItemsSource = options, SelectedIndex = index };
            AutomationProperties.SetName(box,title);
            box.SelectionChanged += delegate {
                if (syncing || box.SelectedIndex < 0) return;
                change(box.SelectedIndex);
                Edit(true);
            };
            group.Children.Add(box);
        }

        void Numeric(StackPanel group, string title, string key, bool optional = false)
        {
            Caption(group,title);
            var p = device.Details;
            var box = new TextBox { Name = key, Text = Convert.ToString(Value(p,key),CultureInfo.InvariantCulture) };
            AutomationProperties.SetName(box,title);
            box.TextChanged += delegate {
                if (syncing) return;
                double n;
                if (optional && String.IsNullOrWhiteSpace(box.Text)) p.Remove(key);
                else p[key] = Double.TryParse(box.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out n)
                    && !Double.IsInfinity(n) && !Double.IsNaN(n) ? (object)n : box.Text;
                Edit(false);
            };
            group.Children.Add(box);
        }

        void SensorInspector()
        {
            var panel = Get<StackPanel>("SensorFields");
            panel.Children.Clear();
            var pod = Get<StackPanel>("PodCalibration");
            pod.Children.Clear();
            Get<StackPanel>("PinpointFields").Visibility = Show(device != null && device.Kind == "Pinpoint");
            if (device == null || bank == "Servo") return;
            if (bank == "Motor") {
                Numeric(panel, "每转编码器计数 · ticks/rev（可留空）", "ticksPerRevolution", true);
                Label("InspectorHint").Text = "请使用该电机的实际参数。Java 可在运行时更改电机方向。";
                return;
            }
            var p = device.Details;
            if (BuiltIn) {
                var metadata = hub.Metadata;
                if (hub.Type == "ControlHub") Choice(panel, "Control Hub 硬件版本", "ImuModel",
                    new[] { "Bosch BHI260AP", "Bosch BNO055" }, SensorCatalog.Model(hub) == "BNO055" ? 1 : 0,
                    i => metadata["imuModel"] = i == 0 ? "BHI260AP" : "BNO055");
                var options = SensorCatalog.Directions;
                Choice(panel, "安装方向", "MountMode", new[] { "跟随 Java initialize()", "指定实物朝向" },
                    metadata.ContainsKey("logo") ? 1 : 0, i => {
                        if (i == 0) { metadata.Remove("logo"); metadata.Remove("usb"); }
                        else { metadata["logo"] = "UP"; metadata["usb"] = "FORWARD"; }
                    });
                if (metadata.ContainsKey("logo")) foreach (var key in new[] { "logo", "usb" }) {
                    Choice(panel, key == "logo" ? "REV Logo 朝向" : "USB 朝向", key, options,
                        Array.IndexOf(options,Value(metadata,key) as string), i => metadata[key] = options[i]);
                }
                Label("InspectorHint").Text = "Built-in Device · 固定于 P0。二维平地无俯仰或横滚，坡度来自 drive。";
            } else if (device.Kind == "Pinpoint") {
                var axes = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2 };
                pod.Children.Add(axes);
                foreach (string axis in new[] { "x","y" }) {
                    var column = new StackPanel { Margin = axis == "x" ? new Thickness(0,0,6,0) : new Thickness(6,0,0,0) };
                    axes.Children.Add(column);
                    string key = axis + "Reversed";
                    Choice(column, axis.ToUpperInvariant() + " 编码器方向", key, new[] { "FORWARD", "REVERSED" },
                        Value(p,key) is bool ? ((bool)p[key] ? 1 : 0) : -1, i => p[key] = i == 1);
                    Numeric(column, axis.ToUpperInvariant() + " Pod Offset (mm)", axis + "OffsetMm");
                }
                Numeric(pod,"Encoder Resolution (ticks/mm)", "ticksPerMm");
                if (Object.Equals(Value(p,"unverified"),true)) {
                    var confirmPods = new CheckBox { Content = "已核对 Pod 参数", Margin = new Thickness(0,9,0,0) };
                    confirmPods.Checked += delegate { p.Remove("unverified"); Edit(true); };
                    pod.Children.Add(confirmPods);
                }
                Label("InspectorHint").Text = "Java 可在运行时重写标定。新建时使用虚拟 4-Bar 参数和 0 mm 偏移，请按实车核对。";
            } else if (device.Kind == "HuskyLens") {
                Label("InspectorHint").Text = "只保存设备信息，无法通过 HardwareMap 获取。";
            } else {
                bool led = device.Kind == "LED", analog = bank == "AnalogInput", digital = device.Kind == "DigitalChannel";
                if (digital) {
                    string[] modes = { "INPUT", "OUTPUT" };
                    Choice(panel,"上电模式","SignalMode",modes,Array.IndexOf(modes,Value(p,"mode") as string),
                        i => p["mode"] = modes[i]);
                }
                if (bank != "I2C") {
                    if (!led) Choice(panel, "输入来源", "SignalSource", new[] { "手动输入", "场景联动" },
                        Object.Equals(Value(p,"source"),"SCENE") ? 1 : 0, i => p["source"] = i == 1 ? "SCENE" : "MANUAL");
                    if (analog) Numeric(panel,"手动电压 (0–3.3 V)","initial");
                    else Choice(panel, "初始状态", "initial", digital ? new[] { "LOW", "HIGH" } :
                        led ? new[] { "OFF","ON" } : new[] { "Not Pressed","Pressed" },
                        Convert.ToString(Value(p,"initial")) == "1" ? 1 : 0, i => p["initial"] = i);
                }
                if (bank == "I2C" || Object.Equals(Value(p,"source"),"SCENE")) {
                    Numeric(panel,"前向偏移 (mm)", "forwardMm");
                    Numeric(panel,"左向偏移 (mm)", "leftMm");
                    if (bank == "I2C" || analog) Numeric(panel,"探测朝向 (°，逆时针为正)", "bearingDeg");
                    Label("InspectorHint").Text = analog ? "0 至 2000 mm 线性映射到 3.3 至 0 V。" :
                        bank == "I2C" ? "沿朝向读取最近物体。场景可在 Hub 属性中编辑。" : "探头进入物体时触发。";
                }
            }
        }
    }
}
