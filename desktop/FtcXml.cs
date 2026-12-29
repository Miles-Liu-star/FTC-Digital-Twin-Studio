using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Json = System.Collections.Generic.Dictionary<string, object>;

namespace Studio
{
    // FTC 12 WriteXMLFileHandler / LynxI2cDeviceConfiguration. Only emit SDK
    // attributes. Keep calibration, mounting, drive and virtual inputs in JSON.
    internal sealed partial class RobotProfile
    {
        const string Embedded = "(embedded)";
        static readonly Dictionary<string,string> Tags = new Dictionary<string,string> {
            { "Motor", "Motor" }, { "Servo", "Servo" }, { "CRServo", "ContinuousRotationServo" },
            { "AnalogInput", "AnalogInput" }, { "DigitalChannel", "DigitalDevice" },
            { "TouchSensor", "RevTouchSensor" }, { "LED", "Led" }, { "Pinpoint", "goBILDAPinpoint" },
            { "RevColorSensorV3", "RevColorSensorV3" }, { "LynxColorSensor", "LynxColorSensor" },
            { "Rev2mDistanceSensor", "REV_VL53L0X_RANGE_SENSOR" }, { "HuskyLens", "HuskyLens" },
            { "AdafruitColorSensor", "AdafruitColorSensor" }
        };
        static readonly string[] MotorTags = { "goBILDA5201SeriesMotor", "goBILDA5202SeriesMotor", "Matrix12vMotor",
            "NeveRest20Gearmotor", "NeveRest3.7v1Gearmotor", "NeveRest40Gearmotor", "NeveRest60Gearmotor",
            "RevRobotics20HDHexMotor", "RevRobotics40HDHexMotor", "RevRoboticsCoreHexMotor",
            "RevRoboticsUltraplanetaryHDHexMotor", "StudicaMaverick", "TetrixMotor" };

        static string KindFromXml(string tag)
        {
            if (tag == "LynxEmbeddedIMU" || tag == "ControlHubImuBHI260AP") return "IMU";
            if (tag == "ServoFullRange") return "Servo";
            if (MotorTags.Contains(tag)) return "Motor";
            return Tags.FirstOrDefault(e => e.Value == tag).Key;
        }

        static string Attr(XElement el, string key)
        {
            string value = (string)el.Attribute(key);
            if (String.IsNullOrWhiteSpace(value)) throw new FormatException(el.Name + Ui.Pick(" 缺少 ", " missing ") + key);
            return value;
        }

        static int Index(XElement el, string key)
        {
            int result;
            if (!Int32.TryParse(Attr(el,key), NumberStyles.None, CultureInfo.InvariantCulture, out result))
                throw new FormatException(el.Name + Ui.Pick(" 的 ", " of ") + key + Ui.Pick(" 必须为非负整数。", " must be nonnegative."));
            return result;
        }

        static void Expect(XElement el, string name, params string[] keys)
        {
            if (el == null || el.Name != name || el.Nodes().OfType<XText>().Any(t => !String.IsNullOrWhiteSpace(t.Value)))
                throw new FormatException(Ui.Pick("Not Supported · 需要 ", "Requires ") + name + Ui.Pick("，收到 ", ", received ") + (el == null ? Ui.Pick("空 XML", "Empty XML") : el.Name.ToString()));
            foreach (var a in el.Attributes())
                if (!keys.Contains(a.Name.ToString())) throw new FormatException("Not Supported · " + name + Ui.Pick(" 属性 ", " attribute ") + a.Name);
        }

        internal static RobotProfile ImportXml(string path, RobotProfile previous = null)
        {
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null,
                MaxCharactersInDocument = 4 * 1024 * 1024 };
            XElement root;
            using (var reader = XmlReader.Create(path, settings)) root = XDocument.Load(reader).Root;
            Expect(root, "Robot", "type", "name");
            if (root.Attribute("type") != null && Attr(root, "type") != "FirstInspires-FTC")
                throw new FormatException(Ui.Pick("需要 FTC Robot Configuration XML。", "Expected FTC configuration XML."));
            var result = new RobotProfile(new Json { { "testBench", SyntheticBench() } });
            if (root.Attribute("name") != null) result.original["xmlName"] = Attr(root, "name");
            var serials = new HashSet<string>();
            foreach (var portal in root.Elements()) {
                Expect(portal, "LynxUsbDevice", "name", "serialNumber", "parentModuleAddress");
                string serial = Attr(portal,"serialNumber");
                if (!serials.Add(serial)) throw new FormatException(Ui.Pick("重复的 LynxUsbDevice ", "Duplicate LynxUsbDevice ") + serial);
                int parent = portal.Attribute("parentModuleAddress") == null ?
                    (serial == Embedded ? 173 : 1) : Index(portal,"parentModuleAddress");
                var addresses = new HashSet<int>();
                foreach (var module in portal.Elements()) {
                    Expect(module, "LynxModule", "name", "port");
                    int address = Index(module, "port");
                    bool control = serial == Embedded && parent == address;
                    if (!addresses.Add(address) || address < 1 || address > 254 || !control && address == 173)
                        throw new FormatException(Ui.Pick("重复或无效的 LynxModule 地址 ", "Invalid or duplicate LynxModule address ") + address);
                    var hub = RobotHub.Create(control, Attr(module, "name"));
                    hub.Metadata["portal"] = Attr(portal, "name");
                    hub.Metadata["serialNumber"] = serial;
                    hub.Metadata["parentModuleAddress"] = parent;
                    hub.Metadata["moduleAddress"] = address;
                    result.Hubs.Add(hub);
                    foreach (var element in module.Elements()) {
                        string tag = element.Name.ToString(), kind = KindFromXml(tag);
                        if (kind == null || element.HasElements)
                            throw new FormatException(Ui.Pick("Not Supported · 缺少设备驱动或存在子设备 ", "Unsupported driver or child devices ") + tag + " / " + element.Attribute("name"));
                        bool i2c = SensorCatalog.Bank(kind) == "I2C";
                        Expect(element, tag, i2c ? new[] { "name","port","bus" } : new[] { "name","port" });
                        int port = Index(element, "port");
                        int connector = element.Attribute("bus") == null ? port : Index(element,"bus");
                        var d = RobotDevice.Create(kind, hub, connector, Attr(element, "name"));
                        d.Defaults(kind);
                        d.Wiring["xmlTag"] = tag;
                        if (i2c) d.Wiring["xmlPort"] = port;
                        if (kind == "IMU") hub.Metadata["imuModel"] = tag == "LynxEmbeddedIMU" ? "BNO055" : "BHI260AP";
                        result.Devices.Add(d);
                    }
                }
                if (!addresses.Contains(parent)) throw new FormatException(Ui.Pick("找不到父 LynxModule ", "Missing parent LynxModule ") + parent);
            }
            if (!serials.Contains(Embedded)) throw new FormatException(Ui.Pick("此配置需要含内置 Control Hub 的 LynxUsbDevice。", "Expected LynxUsbDevice with internal Control Hub."));
            int before = result.Devices.Count;
            result.EnsureImu();
            if (before != result.Devices.Count) result.ImportNotes.Add(Ui.Pick("XML 未声明内置 IMU，已按虚拟 BHI260AP 添加 imu。", "Missing internal IMU. Added virtual BHI260AP."));
            result.ImportNotes.Add(Ui.Pick("FTC XML 仅包含接线。请核对安装、输入初值及 Pod 标定。", "XML contains wiring only. Verify mounts, inputs and calibration."));
            if (previous != null && !previous.Validate().Any(i => i.Severity == "Error")) {
                // Keep matching mechanics separate from the wiring file. Never infer a wheel order.
                var old = Parse(previous.Serialize());
                foreach (var d in result.Devices) {
                    var matched = old.Devices.FirstOrDefault(o => o.Kind == d.Kind && o.Name == d.Name);
                    if (matched == null) continue;
                    d.Details = matched.Details;
                    d.Direction = matched.Direction;
                    if (d.Kind == "IMU") foreach (string k in new[] { "logo","usb" })
                        if (matched.Hub.Metadata.ContainsKey(k)) d.Hub.Metadata[k] = matched.Hub.Metadata[k];
                }
                if (old.wheels.Count == 4 && old.wheels.Values.All(w => result.Devices.Any(d => d.Name == w.Name && d.Kind == "Motor"))) {
                    result.original["drive"] = old.original["drive"];
                    foreach (var wheel in old.wheels)
                        result.wheels[wheel.Key] = result.Devices.Single(d => d.Name == wheel.Value.Name && d.Kind == "Motor");
                }
                result.original["testBench"] = old.original["testBench"];
                if (old.original.ContainsKey("scene")) result.original["scene"] = old.original["scene"];
                result.ImportNotes.Add(Ui.Pick("已沿用当前配置中同名同类型设备的仿真参数。", "Reused matching device settings."));
            }
            if (result.wheels.Count == 0) result.ImportNotes.Add(Ui.Pick("无匹配的四轮 drive，底盘静止。", "No matching drive. Chassis stationary."));
            var errors = result.Validate().Where(i => i.Severity == "Error").ToArray();
            if (errors.Length > 0) throw new FormatException(String.Join(" · ", errors.Select(i => i.Message)));
            return result;
        }

        internal string ExportXml()
        {
            var error = Validate().FirstOrDefault(i => i.Severity == "Error");
            if (error != null) throw new InvalidOperationException(error.Message);
            var root = new XElement("Robot", new XAttribute("type", "FirstInspires-FTC"));
            if (original.ContainsKey("xmlName")) root.SetAttributeValue("name", original["xmlName"]);
            foreach (var group in Hubs.GroupBy(h => (string)Field(h.Metadata,"serialNumber") ?? Embedded)) {
                var info = group.First().Metadata;
                int parent = (int)(Field(info,"parentModuleAddress") ?? 173);
                var portal = new XElement("LynxUsbDevice", new XAttribute("name", Field(info,"portal") ?? "Control Hub Portal"),
                    new XAttribute("serialNumber", group.Key), new XAttribute("parentModuleAddress", parent));
                root.Add(portal);
                var used = new HashSet<int>(group.Where(h => h.Metadata.ContainsKey("moduleAddress"))
                    .Select(h => (int)h.Metadata["moduleAddress"]));
                used.Add(173);
                bool foundParent = false;
                foreach (var hub in group) {
                    int address = (int)(Field(hub.Metadata,"moduleAddress") ??
                        (hub.Type == "ControlHub" ? 173 : Enumerable.Range(1,254).First(n => !used.Contains(n))));
                    used.Add(address);
                    if (address == parent) foundParent = true;
                    var module = new XElement("LynxModule", new XAttribute("name", hub.Name), new XAttribute("port", address));
                    portal.Add(module);
                    var slots = new Dictionary<int,int>();
                    foreach (var d in Devices.Where(d => d.Hub == hub)) {
                        string tag = Field(d.Wiring,"xmlTag") as string;
                        if (d.Kind == "IMU") tag = SensorCatalog.Model(hub) == "BNO055" ? "LynxEmbeddedIMU" : "ControlHubImuBHI260AP";
                        else if (KindFromXml(tag) != d.Kind) tag = Tags[d.Kind];
                        int port = d.Port.Value;
                        var el = new XElement(tag, new XAttribute("name", d.Name));
                        if (d.Bank == "I2C") {
                            int index;
                            slots.TryGetValue(port, out index);
                            slots[port] = index + 1;
                            el.SetAttributeValue("port", Field(d.Wiring,"xmlPort") ?? index);
                            el.SetAttributeValue("bus", d.Wiring["bus"]);
                        } else el.SetAttributeValue("port", port);
                        module.Add(el);
                    }
                }
                if (!foundParent) throw new InvalidOperationException(Ui.Pick("缺少父 LynxModule ", "Missing parent LynxModule ") + parent);
            }
            return "<?xml version=\"1.0\" encoding=\"utf-8\" standalone=\"yes\"?>\n" + root;
        }
    }
}
