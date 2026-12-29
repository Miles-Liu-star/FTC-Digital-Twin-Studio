using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Json = System.Collections.Generic.Dictionary<string, object>;

namespace Studio
{
    // Keys match SDK class names where possible. XML tags and fixed 7-bit addresses are
    // from Hardware/RobotCore 12.0.0, not arbitrary per-instance overrides.
    internal static class SensorCatalog
    {
        public static readonly string[] Digital = { "DigitalChannel", "TouchSensor", "LED" };
        public static readonly string[] External = { "Pinpoint", "RevColorSensorV3", "LynxColorSensor", "Rev2mDistanceSensor", "AdafruitColorSensor", "HuskyLens" };
        public static readonly string[] Directions = { "UP", "DOWN", "FORWARD", "BACKWARD", "LEFT", "RIGHT" };
        public static readonly Dictionary<string, int> Addresses = new Dictionary<string, int> {
            { "IMU", 0x28 }, { "Pinpoint", 0x31 }, { "RevColorSensorV3", 0x52 },
            { "LynxColorSensor", 0x39 }, { "Rev2mDistanceSensor", 0x29 }, { "HuskyLens", 0x32 }, { "AdafruitColorSensor", 0x29 }
        };
        public static readonly Dictionary<string, string> Labels = new Dictionary<string, string> {
            { "Motor", "DC Motor" }, { "Servo", "Servo" }, { "CRServo", "Continuous Rotation Servo" },
            { "DigitalChannel", "Digital Channel" }, { "TouchSensor", "REV Touch Sensor" }, { "LED", "LED" },
            { "AnalogInput", "Analog Input" }, { "IMU", "Built-in Device · IMU" },
            { "Pinpoint", "goBILDA Pinpoint" }, { "RevColorSensorV3", "REV Color Sensor V3" },
            { "LynxColorSensor", "REV Color/Range Sensor" }, { "Rev2mDistanceSensor", "REV 2m Distance Sensor" },
            { "AdafruitColorSensor", "Adafruit Color Sensor" }, { "HuskyLens", Ui.Pick("HuskyLens · 仅配置", "HuskyLens · Configuration only") }
        };

        public static string Bank(string kind)
        {
            if (Digital.Contains(kind)) return "Digital";
            if (Addresses.ContainsKey(kind)) return "I2C";
            return kind == "CRServo" ? "Servo" : kind;
        }

        public static int Count(string bank)
        {
            switch (bank) {
                case "Digital": return 8;
                case "Servo": return 6;
                case "Motor": case "AnalogInput": case "I2C": return 4;
                default: return 0;
            }
        }

        public static bool IsProbe(string kind)
        {
            return Digital.Contains(kind) || kind == "AnalogInput" || (External.Contains(kind) && kind != "Pinpoint");
        }

        public static string Support(string kind)
        {
            switch (kind) {
                case "HuskyLens": return "Configuration Only";
                case "DigitalChannel": case "LED": case "AnalogInput": return "Fully Simulated";
                default: return Labels.ContainsKey(kind) ? "Basic Simulation" : "Not Supported";
            }
        }

        public static string Model(RobotHub hub)
        {
            return hub != null && hub.Metadata.ContainsKey("imuModel") ? hub.Metadata["imuModel"] as string :
                hub != null && hub.Type == "ExpansionHub" ? "BNO055" : "BHI260AP";
        }
    }

    internal sealed partial class RobotDevice
    {
        internal void SetPort(int? port)
        {
            Port = port;
            // REV connectors map 1:1 to buses. SDK XML 'port' is an independent list slot.
            if (Bank == "I2C") Wiring["bus"] = port;
        }

        internal void Defaults(string kind)
        {
            Kind = kind;
            Details.Clear();
            Wiring.Remove("xmlTag");
            if (Bank == "I2C") {
                Wiring["address"] = SensorCatalog.Addresses[kind];
                SetPort(Port);
            }
            if (kind == "Pinpoint") {
                Details["xOffsetMm"] = Details["yOffsetMm"] = 0;
                Details["xReversed"] = Details["yReversed"] = false;
                Details["ticksPerMm"] = 19.89436789;
                Details["unverified"] = true;
                if (Name == "") Name = "pinpoint";
            }
            if (SensorCatalog.IsProbe(kind)) {
                Details["forwardMm"] = 180;
                Details["leftMm"] = Details["bearingDeg"] = 0;
                if (Bank != "I2C") {
                    Details["mode"] = kind == "LED" ? "OUTPUT" : "INPUT";
                    Details["source"] = kind == "TouchSensor" ? "SCENE" : "MANUAL";
                    Details["initial"] = 0;
                }
            }
        }

        internal string AddressText {
            get {
                object addr;
                return Wiring.TryGetValue("address", out addr) && addr is int ? "0x" + ((int)addr).ToString("X2") : "—";
            }
        }
    }

    internal sealed partial class RobotProfile
    {
        internal bool Migrated;
        internal readonly List<string> ImportNotes = new List<string>();

        void EnsureImu()
        {
            var control = Hubs.FirstOrDefault(h => h.Type == "ControlHub");
            if (control == null || Devices.Any(d => d.Hub == control && d.Kind == "IMU")) return;
            var imu = RobotDevice.Create("IMU", control, 0, "imu");
            imu.Defaults("IMU");
            Devices.Add(imu);
        }

        void MigrateSensors()
        {
            Migrated = true;
            var control = Hubs.FirstOrDefault(h => h.Type == "ControlHub");
            foreach (var d in Devices.Where(d => d.Bank == "I2C")) {
                d.Hub = d.Hub ?? control;
                if (!d.Port.HasValue) {
                    if (d.Kind == "IMU") d.Port = 0;
                    else d.Port = Enumerable.Range(1, 3).Where(i => !Devices.Any(other =>
                        other.Hub == d.Hub && other.Kind == d.Kind && other.Port == i)).Select(i => (int?)i).FirstOrDefault();
                }
                if (!d.Wiring.ContainsKey("bus")) d.Wiring["bus"] = d.Port;
                if (!d.Wiring.ContainsKey("address")) d.Wiring["address"] = SensorCatalog.Addresses[d.Kind];
                if (d.Kind == "Pinpoint" && !d.Details.ContainsKey("ticksPerMm")) d.Details["ticksPerMm"] = 19.89436789;
            }
            EnsureImu();
        }

        string sceneText;
        internal string SceneText {
            get {
                if (sceneText != null) return sceneText;
                if (!original.ContainsKey("scene")) return "320 0 80 #F04432\r\n0 700 120 #2770E8";
                return String.Join("\r\n", Items(original,"scene").Cast<Json>().Select(t => String.Format(
                    CultureInfo.InvariantCulture, "{0} {1} {2} {3}", Field(t,"xMm"), Field(t,"yMm"), Field(t,"radiusMm"), Field(t,"color"))));
            }
            set {
                sceneText = value;
                var targets = new List<Json>();
                foreach (string line in value.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)) {
                    var parts = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                    double x,y,r;
                    if (parts.Length != 4 || !Double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out x)
                        || !Double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out y)
                        || !Double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out r)) {
                        targets.Add(new Json());
                        continue;
                    }
                    targets.Add(new Json { { "xMm",x }, { "yMm",y }, { "radiusMm",r }, { "color",parts[3] } });
                }
                original["scene"] = targets.ToArray();
            }
        }

        void ValidateSensors(List<ProfileIssue> issues)
        {
            foreach (var item in Items(original, "scene", true)) {
                var t = item as Json;
                if (t == null || !Number(t,"xMm",false) || !Number(t,"yMm",false) || !Number(t,"radiusMm",true) ||
                    !System.Text.RegularExpressions.Regex.IsMatch(Field(t,"color") as string ?? "", "^#[a-fA-F0-9]{6}$"))
                    issues.Add(Error(Ui.Pick("场景格式无效，请输入 X Y 正半径 #RRGGBB。", "Use X Y positive-radius #RRGGBB."), null, Hubs.FirstOrDefault()));
            }
            foreach (string note in ImportNotes) issues.Add(new ProfileIssue { Severity = "Warning", Message = note });
            if (Migrated && !Legacy) issues.Add(new ProfileIssue { Severity = "Warning",
                Message = Ui.Pick("P0 配置已补齐虚拟 IMU 和 I2C 接线，请确认型号和端口。", "Added virtual IMU and I2C wiring. Verify model and ports.") });
            foreach (var h in Hubs) {
                var imus = Devices.Where(d => d.Hub == h && d.Kind == "IMU").ToList();
                if (h.Type == "ControlHub" && imus.Count != 1)
                    issues.Add(Error(Ui.Pick("Control Hub 必须有且仅有一个内置 IMU。", "Control Hub requires one internal IMU."), imus.FirstOrDefault(), h));
                if (imus.Count == 0) continue;
                var model = SensorCatalog.Model(h);
                if (model != "BHI260AP" && model != "BNO055" || h.Type == "ExpansionHub" && model != "BNO055")
                    issues.Add(Error(Ui.Pick("Hub 的 IMU 型号不支持 · ", "Unsupported Hub IMU · ") + h.Name, imus[0]));
                if (h.Metadata.ContainsKey("logo") || h.Metadata.ContainsKey("usb")) {
                    int logo = Array.IndexOf(SensorCatalog.Directions, Field(h.Metadata, "logo") as string);
                    int usb = Array.IndexOf(SensorCatalog.Directions, Field(h.Metadata, "usb") as string);
                    if (logo < 0 || usb < 0 || logo / 2 == usb / 2)
                        issues.Add(Error(Ui.Pick("Logo 和 USB 朝向必须垂直 · ", "Logo and USB must be perpendicular · ") + h.Name, imus[0]));
                }
            }
            foreach (var d in Devices) {
                var p = d.Details;
                if (d.Bank == "I2C") {
                    if (!Object.Equals(Field(d.Wiring, "bus"), d.Port))
                        issues.Add(Error(Ui.Pick("物理接口与 REV 总线不匹配 · ", "REV bus mismatch · ") + d.Name, d));
                    if (!Object.Equals(Field(d.Wiring, "address"), SensorCatalog.Addresses[d.Kind]))
                        issues.Add(Error(Ui.Pick("驱动的 7 位 I2C 地址无效 · ", "Invalid 7-bit address · ") + d.Name, d));
                    if (d.Kind == "IMU" ? d.Port != 0 : d.Hub != null && d.Hub.Type == "ControlHub" && d.Port == 0)
                        issues.Add(Error(Ui.Pick("Control Hub I2C Port 0 保留给内置 IMU · ", "Control Hub I2C P0 reserved for IMU · ") + d.Name, d));
                    if (Devices.Any(o => o != d && o.Bank == "I2C" && o.Hub == d.Hub &&
                        Object.Equals(Field(d.Wiring,"bus"), Field(o.Wiring,"bus")) &&
                        Object.Equals(Field(d.Wiring,"address"), Field(o.Wiring,"address"))))
                        issues.Add(Error(Ui.Pick("同一总线 I2C 地址冲突 · ", "I2C address conflict · ") + d.AddressText + " · " + d.Name, d));
                    if (d.Kind == "Pinpoint" && !Number(p, "ticksPerMm", true))
                        issues.Add(Error(Ui.Pick("Pinpoint 编码器分辨率必须为正数 · ", "Pinpoint resolution must be positive · ") + d.Name, d));
                    if (d.Kind == "Pinpoint" && Object.Equals(Field(p, "unverified"), true))
                        issues.Add(new ProfileIssue { Severity = "Warning", Device = d, Hub = d.Hub,
                            Message = d.Name + Ui.Pick(" · 使用虚拟 Pod 初值，请核对安装方向、偏移和分辨率。", " · Verify virtual Pod orientation, offsets and resolution.") });
                    if (d.Kind == "HuskyLens") issues.Add(new ProfileIssue { Severity = "Warning", Device = d, Hub = d.Hub,
                        Message = d.Name + Ui.Pick(" · Configuration Only · 无模拟驱动，不会注册到 HardwareMap。", " · Configuration only. No simulated driver or HardwareMap entry.") });
                } else if (d.Wiring.ContainsKey("bus") || d.Wiring.ContainsKey("address"))
                    issues.Add(Error(Ui.Pick("非 I2C 设备不能分配总线或地址 · ", "Bus and address require I2C · ") + d.Name, d));
                if (!SensorCatalog.IsProbe(d.Kind) || d.Kind == "HuskyLens") continue;
                if (new[] { "forwardMm", "leftMm", "bearingDeg" }.Any(k => !Number(p,k,false)))
                    issues.Add(Error(Ui.Pick("传感器安装位置或朝向无效 · ", "Invalid sensor mount · ") + d.Name, d));
                if (d.Bank == "I2C") continue;
                string mode = Field(p,"mode") as string, source = Field(p,"source") as string;
                bool analog = d.Kind == "AnalogInput";
                if ((mode != "INPUT" && mode != "OUTPUT") || (d.Kind == "LED" && mode != "OUTPUT")
                    || (analog || d.Kind == "TouchSensor") && mode != "INPUT")
                    issues.Add(Error(Ui.Pick("INPUT / OUTPUT 模式无效 · ", "Invalid INPUT / OUTPUT mode · ") + d.Name, d));
                if (source != "MANUAL" && source != "SCENE" || d.Kind == "LED" && source != "MANUAL")
                    issues.Add(Error(Ui.Pick("信号来源无效 · ", "Invalid signal source · ") + d.Name, d));
                double value = Number(p, "initial", false) ? Convert.ToDouble(p["initial"], CultureInfo.InvariantCulture) : -1;
                if (analog ? value < 0 || value > 3.3 : value != 0 && value != 1)
                    issues.Add(Error((analog ? Ui.Pick("电压必须在 0–3.3 V", "Voltage must be 0–3.3 V") : Ui.Pick("电平必须为 0 或 1", "Level must be 0 or 1")) + " · " + d.Name, d));
            }
        }
    }
}
