using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Web.Script.Serialization;
using Json = System.Collections.Generic.Dictionary<string, object>;

namespace Studio
{
    internal sealed class RobotHub
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Type { get; set; }
        internal Json Metadata = new Json();

        public static RobotHub Create(bool control, string name)
        {
            return new RobotHub { Id = "virtual-" + Guid.NewGuid().ToString("N"), Name = name,
                Type = control ? "ControlHub" : "ExpansionHub" };
        }

        public override string ToString() { return Name; }
    }

    internal sealed partial class RobotDevice
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Kind { get; set; }
        public RobotHub Hub { get; set; }
        public int? Port { get; set; }
        public string Direction { get; set; }
        internal Json Details = new Json(), Wiring = new Json();

        public RobotDevice() { Direction = "FORWARD"; }

        public static RobotDevice Create(string kind, RobotHub hub, int? port, string name)
        {
            return new RobotDevice { Id = "device-" + Guid.NewGuid().ToString("N"), Name = name,
                Kind = kind, Hub = hub, Port = port };
        }

        internal string Bank { get { return SensorCatalog.Bank(Kind); } }
        internal int PortCount { get { return SensorCatalog.Count(Bank); } }
    }

    internal sealed class ProfileIssue
    {
        public string Severity { get; set; }
        public string Message { get; set; }
        public RobotDevice Device { get; set; }
        public RobotHub Hub { get; set; }

        public override string ToString() { return Severity + "  ·  " + Message; }
    }

    // Editable view of the runtime profile. References follow the device or hub
    // object through renames, and only become name-based when writing JSON.
    internal sealed partial class RobotProfile
    {
        public List<RobotHub> Hubs = new List<RobotHub>();
        public List<RobotDevice> Devices = new List<RobotDevice>();
        public bool Legacy;
        // Legacy migration may suggest additional virtual Hubs. Only show them
        // after the operator explicitly opens the proposed wiring.
        internal int DeclaredHubCount { get { return Legacy ? Items(original, "hubs", true).Count : Hubs.Count; } }
        readonly Json original;
        readonly Dictionary<string, RobotDevice> wheels = new Dictionary<string, RobotDevice>();
        static readonly string[] WheelKeys = { "frontLeft", "backLeft", "frontRight", "backRight" };

        RobotProfile(Json document) { original = document; }

        // Legacy hardware files may contain a model file key. Resolving it must
        // not require any particular device layout or activate a pending edit.
        internal static string LegacyModelKey(string json)
        {
            var data = new JavaScriptSerializer().DeserializeObject(json) as Json;
            return data == null ? null : new RobotProfile(data).VisualModel;
        }

        internal string VisualModel {
            get {
                if (!original.ContainsKey("visualModel")) return null;
                var name = original["visualModel"] as string;
                ProfileStore.ValidateName(name);
                return name;
            }
            set {
                if (value == null) original.Remove("visualModel");
                else { ProfileStore.ValidateName(value); original["visualModel"] = value; }
            }
        }

        static Json SyntheticBench()
        {
            // Generic software-test dynamics, not a calibration of any real motor.
            return new Json { { "maxTicksPerSecond", 2800 }, { "responseSeconds", 0.10 },
                              { "brakeSeconds", 0.025 }, { "coastSeconds", 0.40 } };
        }

        public static RobotProfile Create()
        {
            return new RobotProfile(new Json {
                { "model", "Uncalibrated virtual bench for software tests." }, { "testBench", SyntheticBench() }
            });
        }

        public bool IsEmpty { get { return Hubs.Count == 0 && Devices.Count == 0; } }

        public RobotHub AddHub()
        {
            bool control = !Hubs.Any(h => h.Type == "ControlHub");
            string name = "Control Hub";
            if (!control) {
                int n = 1;
                do { name = "Expansion Hub " + n++; }
                while (Hubs.Any(h => h.Name == name) || Devices.Any(d => d.Name == name));
            }
            var hub = RobotHub.Create(control, name);
            Hubs.Add(hub);
            if (control) EnsureImu();
            return hub;
        }

        static object Field(Json data, string key)
        {
            object value;
            return data.TryGetValue(key, out value) ? value : null;
        }

        static Json ObjectField(Json data, string key)
        {
            var value = Field(data, key);
            if (value == null) return new Json();
            if (!(value is Json)) throw new FormatException(key + Ui.Pick(" 需要 JSON 对象。", " requires JSON object."));
            return (Json)value;
        }

        static IList Items(Json data, string key, bool optional = false)
        {
            var value = Field(data, key);
            if (value == null && optional) return new object[0];
            if (!(value is IList)) throw new FormatException(key + Ui.Pick(" 需要 JSON 数组。", " requires JSON array."));
            return (IList)value;
        }

        public static RobotProfile Parse(string json)
        {
            var data = new JavaScriptSerializer().DeserializeObject(json) as Json;
            if (data == null) throw new FormatException(Ui.Pick("机器人配置需要 JSON 对象。", "Expected robot JSON object."));
            var version = Field(data, "studioVersion");
            if (data.ContainsKey("studioVersion") && !Object.Equals(version, 2))
                throw new FormatException(Ui.Pick("不支持的 studioVersion ", "Unsupported studioVersion ") + version);
            var result = new RobotProfile(data) { Legacy = version == null };
            var info = ObjectField(data, "hubInfo");
            foreach (var item in Items(data, "hubs", result.Legacy)) {
                var name = item as string ?? "";
                var hub = RobotHub.Create(result.Hubs.Count == 0, name);
                hub.Metadata = ObjectField(info, name);
                if (!result.Legacy || info.ContainsKey(name)) {
                    hub.Id = Field(hub.Metadata, "id") as string;
                    hub.Type = Field(hub.Metadata, "type") as string;
                }
                result.Hubs.Add(hub);
            }
            foreach (var key in info.Keys)
                if (!result.Hubs.Any(h => h.Name == key)) throw new FormatException(Ui.Pick("hubInfo 包含未声明的 Hub ", "Unknown Hub in hubInfo ") + key);
            var wires = ObjectField(data, "connections");
            result.ReadDevices("Motor", Items(data, "motors"), wires);
            result.ReadDevices("Servo", Items(data, "servos"), wires);
            result.ReadDevices("CRServo", Items(data, "crServos", true), wires);
            result.ReadDevices("IMU", Items(data, "imus"), wires);
            result.ReadDevices("Pinpoint", Items(data, "pinpoints", true), wires);
            if (data.ContainsKey("sensorVersion") && !Object.Equals(data["sensorVersion"], 1))
                throw new FormatException(Ui.Pick("不支持的传感器配置版本。", "Unsupported sensor version."));
            foreach (var item in Items(data, "sensors", true)) {
                var spec = item as Json;
                if (spec == null) throw new FormatException(Ui.Pick("传感器记录必须为对象。", "Expected sensor object."));
                string kind = Field(spec, "kind") as string;
                if (!SensorCatalog.IsProbe(kind)) throw new FormatException(Ui.Pick("Not Supported · 缺少驱动 ", "Missing driver ") + kind);
                result.ReadDevices(kind, new object[] { item }, wires);
            }
            foreach (var key in wires.Keys)
                if (!result.Devices.Any(d => d.Name == key)) throw new FormatException(Ui.Pick("connections 包含未注册设备 ", "Unregistered device in connections ") + key);
            if (result.Legacy && !result.IsEmpty) result.SuggestWiring();
            if (!result.IsEmpty && !data.ContainsKey("sensorVersion") && !data.ContainsKey("sensors")) result.MigrateSensors();
            if (Field(data, "testBench") == null && !result.Devices.Any(d => d.Kind == "Motor"))
                data["testBench"] = SyntheticBench();
            if (Field(data, "drive") != null) {
                var drive = ObjectField(data, "drive");
                foreach (var key in WheelKeys) {
                    string motor = Field(ObjectField(drive, key), "name") as string;
                    result.wheels[key] = result.Devices.FirstOrDefault(d => d.Kind == "Motor" && d.Name == motor);
                }
            }
            return result;
        }

        void ReadDevices(string kind, IList records, Json wires)
        {
            foreach (var item in records) {
                bool structured = kind == "Motor" || kind == "Pinpoint" || SensorCatalog.IsProbe(kind);
                if (structured ? !(item is Json) : !(item is string))
                    throw new FormatException(Ui.Pick("无效的 ", "Invalid ") + kind + Ui.Pick(" 设备记录。", " device record."));
                var details = item as Json ?? new Json();
                string name = structured ? Field(details, "name") as string ?? "" : (string)item;
                var wire = ObjectField(wires, name);
                var hubName = Field(wire, "hub");
                var hub = Hubs.FirstOrDefault(h => h.Name == hubName as string);
                if (hubName != null && hub == null)
                    throw new FormatException(name + Ui.Pick(" 引用了未声明的 Hub ", " references unknown Hub ") + hubName);
                var port = Field(wire, "port");
                if (port != null && !(port is int)) throw new FormatException(name + Ui.Pick(" 的端口必须是整数。", " requires integer port."));
                var device = RobotDevice.Create(kind, hub, (int?)port, name);
                device.Details = details;
                device.Wiring = wire;
                if (wire.ContainsKey("id")) device.Id = wire["id"] as string;
                if (details.ContainsKey("direction")) device.Direction = details["direction"] as string;
                Devices.Add(device);
            }
        }

        // The legacy format has no required cabling. Reserve every explicit
        // assignment first and suggest virtual ports only for unwired outputs.
        void SuggestWiring()
        {
            if (Hubs.Count == 0) Hubs.Add(RobotHub.Create(true, "Control Hub"));
            int suffix = 1;
            foreach (var device in Devices.Where(d => (d.Bank == "Motor" || d.Bank == "Servo") && d.Port == null)) {
                foreach (var hub in Hubs) {
                    if (device.Hub != null && hub != device.Hub) continue;
                    var free = Enumerable.Range(0, device.PortCount).Where(p =>
                        !Devices.Any(d => d.Hub == hub && d.Bank == device.Bank && d.Port == p));
                    device.Port = free.Select(p => (int?)p).FirstOrDefault();
                    if (device.Port.HasValue) { device.Hub = hub; break; }
                }
                if (device.Hub != null) continue;
                string name;
                do { name = "Expansion Hub " + suffix++; } while (Hubs.Any(h => h.Name == name));
                device.Hub = RobotHub.Create(false, name);
                Hubs.Add(device.Hub);
                device.Port = 0;
            }
        }

        static bool ValidName(string name)
        {
            // JavaScriptSerializer reserves __type inside objects such as connections.
            return !String.IsNullOrWhiteSpace(name) && name != "__type" && name.Trim() == name &&
                !name.Any(c => Char.IsControl(c) || "/\\:*?\"<>|".Contains(c));
        }

        static bool Number(Json data, string key, bool positive)
        {
            object value = Field(data, key);
            if (!(value is int || value is long || value is decimal || value is double)) return false;
            double n = Convert.ToDouble(value, CultureInfo.InvariantCulture);
            return !Double.IsInfinity(n) && !Double.IsNaN(n) && (!positive || n > 0);
        }

        static ProfileIssue Error(string message, RobotDevice device = null, RobotHub hub = null)
        {
            return new ProfileIssue { Severity = "Error", Message = message, Device = device,
                Hub = device != null ? device.Hub : hub };
        }

        bool DriveRemoved { get { return wheels.Values.Any(d => d != null && !Devices.Contains(d)); } }

        public List<ProfileIssue> Validate()
        {
            var issues = new List<ProfileIssue>();
            if (!IsEmpty && Hubs.Count(h => h.Type == "ControlHub") != 1)
                issues.Add(Error(Ui.Pick("配置必须包含一个 Control Hub。", "One Control Hub required.")));
            var ids = new HashSet<string>();
            foreach (var hub in Hubs) {
                if (!ValidName(hub.Name) || Hubs.Count(h => h.Name == hub.Name) > 1)
                    issues.Add(Error(Ui.Pick("Hub 名称为空、非法或重复 · ", "Invalid or duplicate Hub · ") + hub.Name, null, hub));
                if (hub.Type != "ControlHub" && hub.Type != "ExpansionHub")
                    issues.Add(Error(Ui.Pick("无效的 Hub 类型 · ", "Invalid Hub type · ") + hub.Name, null, hub));
                if (String.IsNullOrWhiteSpace(hub.Id) || !hub.Id.StartsWith("virtual-", StringComparison.Ordinal)
                    || hub.Id.Length == "virtual-".Length || hub.Id != hub.Id.Trim() || !ids.Add(hub.Id))
                    issues.Add(Error(Ui.Pick("虚拟 Hub 标识无效或重复 · ", "Invalid or duplicate Hub ID · ") + hub.Name, null, hub));
            }
            ids.Clear();
            // Both rows need an actionable error, even when the edited row is first.
            var duplicates = new HashSet<string>(Devices.GroupBy(d => d.Name)
                .Where(group => group.Count() > 1).Select(group => group.Key));
            foreach (var d in Devices) {
                if (!ValidName(d.Name)) issues.Add(Error(Ui.Pick("设备名不能为空、首尾带空格或包含非法字符 · ", "Invalid device name · ") + d.Name, d));
                else if (duplicates.Contains(d.Name) || Hubs.Any(h => h.Name == d.Name)) issues.Add(Error(Ui.Pick("重复的设备名称 · ", "Duplicate device name · ") + d.Name, d));
                if (String.IsNullOrWhiteSpace(d.Id) || d.Id != d.Id.Trim() || !ids.Add(d.Id))
                    issues.Add(Error(Ui.Pick("设备标识无效或重复 · ", "Invalid or duplicate device ID · ") + d.Name, d));
                if (d.PortCount == 0)
                    issues.Add(Error(Ui.Pick("不支持的设备类型 · ", "Unsupported device · ") + d.Kind, d));
                if ((d.PortCount > 0 || d.Hub != null || d.Port.HasValue) && !Hubs.Contains(d.Hub))
                    issues.Add(Error(Ui.Pick("未分配有效 Hub · ", "Invalid Hub assignment · ") + d.Name, d));
                if ((d.PortCount > 0 && (!d.Port.HasValue || d.Port >= d.PortCount)) || d.Port < 0)
                    issues.Add(Error(Ui.Pick("端口超出范围 · ", "Port out of range · ") + d.Name, d));
                if (d.Bank != "I2C" && d.Port.HasValue && d.Hub != null && Devices.Any(other => d != other &&
                    d.Hub == other.Hub && d.Bank == other.Bank && d.Port == other.Port))
                    issues.Add(Error(Ui.Pick("端口冲突 · ", "Port conflict · ") + d.Hub.Name + " / " + d.Bank + " " + d.Port + " · " + d.Name, d));
                if (d.Kind == "Motor") {
                    if (d.Direction != "FORWARD" && d.Direction != "REVERSE") issues.Add(Error(Ui.Pick("电机方向无效 · ", "Invalid motor direction · ") + d.Name, d));
                    if (Field(d.Details, "ticksPerRevolution") != null && !Number(d.Details, "ticksPerRevolution", true))
                        issues.Add(Error(Ui.Pick("每转编码器计数必须为正数 · ", "Ticks/rev must be positive · ") + d.Name, d));
                }
                if (d.Kind == "Pinpoint" && (!Number(d.Details, "xOffsetMm", false) || !Number(d.Details, "yOffsetMm", false)
                    || !(Field(d.Details, "xReversed") is bool) || !(Field(d.Details, "yReversed") is bool)))
                    issues.Add(Error(Ui.Pick("Pinpoint 缺少有效偏移量或方向 · ", "Invalid Pinpoint offsets or direction · ") + d.Name, d));
            }
            ValidateSensors(issues);
            var bench = Field(original, "testBench") as Json;
            if (bench == null || new[] { "maxTicksPerSecond", "responseSeconds", "brakeSeconds", "coastSeconds" }
                .Any(key => !Number(bench, key, true))) issues.Add(Error(Ui.Pick("testBench 缺少有效的虚拟电机运动参数。", "Invalid testBench motor parameters.")));
            if (wheels.Count != 0) {
                var drive = ObjectField(original, "drive");
                if (wheels.Values.Any(d => d == null || d.Kind != "Motor") || wheels.Values.Distinct().Count() != 4)
                    issues.Add(Error(Ui.Pick("drive 需要四个不同的已配置电机。", "Drive requires four distinct motors.")));
                else if (DriveRemoved)
                    issues.Add(new ProfileIssue { Severity = "Warning", Message = Ui.Pick("已移除底盘电机，保存时将移除 drive 运动模型。", "Drive removed on save because a motor was removed.") });
                else if (!Number(drive, "forwardInchesPerSecond", true) || !Number(drive, "strafeInchesPerSecond", true)
                    || new[] { "gradeX", "gradeY" }.Any(key => drive.ContainsKey(key) && !Number(drive, key, false)))
                    issues.Add(Error(Ui.Pick("drive 的运动速度或坡度无效。", "Invalid drive speed or slope.")));
            }
            if (Legacy && !IsEmpty) issues.Add(new ProfileIssue { Severity = "Warning",
                Message = Ui.Pick("旧配置中缺少的接线已按虚拟端口建议分配，保存前请核对。此分配不代表实车接线。", "Verify suggested ports against your robot before saving.") });
            if (!issues.Any(i => i.Severity == "Error"))
                issues.Add(new ProfileIssue { Severity = "Info", Message = Hubs.Count + Ui.Pick(" 个 Hub · ", " Hubs · ") + Devices.Count + Ui.Pick(" 个设备 · 验证通过", " devices · Valid") });
            return issues;
        }

        public string Serialize()
        {
            var error = Validate().FirstOrDefault(i => i.Severity == "Error");
            if (error != null) throw new InvalidOperationException(error.Message);
            var result = new Json(original);
            result["studioVersion"] = 2;
            result["hubs"] = Hubs.Select(h => h.Name).ToArray();
            var info = new Json();
            foreach (var h in Hubs) {
                var metadata = new Json(h.Metadata);
                metadata["id"] = h.Id;
                metadata["type"] = h.Type;
                info.Add(h.Name, metadata);
            }
            result["hubInfo"] = info;
            var wires = new Json();
            var motors = new List<Json>();
            var pinpoints = new List<Json>();
            var sensors = new List<Json>();
            foreach (var d in Devices) {
                var wire = new Json(d.Wiring);
                wire["id"] = d.Id;
                if (d.Hub != null) wire["hub"] = d.Hub.Name; else wire.Remove("hub");
                if (d.Port.HasValue) wire["port"] = d.Port; else wire.Remove("port");
                wires.Add(d.Name, wire);
                var details = new Json(d.Details);
                details["name"] = d.Name;
                if (d.Kind == "Motor") {
                    details["direction"] = d.Direction;
                    motors.Add(details);
                } else if (d.Kind == "Pinpoint") pinpoints.Add(details);
                else if (SensorCatalog.IsProbe(d.Kind)) { details["kind"] = d.Kind; sensors.Add(details); }
            }
            result["connections"] = wires;
            result["motors"] = motors;
            result["servos"] = Devices.Where(d => d.Kind == "Servo").Select(d => d.Name).ToArray();
            result["crServos"] = Devices.Where(d => d.Kind == "CRServo").Select(d => d.Name).ToArray();
            result["imus"] = Devices.Where(d => d.Kind == "IMU").Select(d => d.Name).ToArray();
            result["pinpoints"] = pinpoints;
            result["sensorVersion"] = 1;
            result["sensors"] = sensors;
            if (DriveRemoved) result.Remove("drive");
            else if (wheels.Count != 0) {
                var drive = new Json(ObjectField(original, "drive"));
                foreach (var wheel in wheels) {
                    var entry = new Json(ObjectField(drive, wheel.Key));
                    entry["name"] = wheel.Value.Name;
                    drive[wheel.Key] = entry;
                }
                result["drive"] = drive;
            }
            return new JavaScriptSerializer().Serialize(result);
        }
    }
}
