using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Xml.Linq;

namespace Studio
{
    internal static partial class ConfigureTest
    {
        static T Field<T>(string name, string panel = "SensorFields") where T : FrameworkElement
        {
            return Descendants<T>(Get<StackPanel>(panel)).Single(x => x.Name == name);
        }

        static void RejectXml(string file, string xml, string reason)
        {
            File.WriteAllText(file,xml);
            try { RobotProfile.ImportXml(file); throw new Exception("Accepted " + reason); }
            catch (FormatException error) { Check(error.Message.Contains(reason),error.Message); }
        }

        static void XmlRoundTrip(RobotProfile profile, string dir)
        {
            var file = Path.Combine(dir,"robot.xml");
            var xml = profile.ExportXml();
            var document = XElement.Parse(xml);
            var portal = document.Element("LynxUsbDevice");
            Check((string)document.Attribute("type") == "FirstInspires-FTC" &&
                (string)portal.Attribute("serialNumber") == "(embedded)" &&
                (int)portal.Attribute("parentModuleAddress") == 173 && portal.Elements().Count() == 2, "FTC XML topology");
            var pod = document.Descendants("goBILDAPinpoint").Single();
            Check((int)pod.Attribute("bus") == 1 && (int)pod.Attribute("port") == 0 &&
                !pod.Attributes("address").Any(), "SDK bus/port encoding");
            File.WriteAllText(file,xml);
            var imported = RobotProfile.ImportXml(file,profile);
            Check(XNode.DeepEquals(document, XElement.Parse(RobotProfile.Parse(imported.Serialize()).ExportXml())),
                "Lossy SDK XML round trip");
            Check(imported.Devices.Single(d => d.Name == "tracking").Details["ticksPerMm"].ToString() == "20",
                "Lost matching pod calibration");
            RejectXml(file,xml.Replace("RevColorSensorV3","MissingDriver"),"MissingDriver");
            RejectXml(file,xml.Replace("bus=\"1\"","bus=\"0\""),"Port 0");
            RejectXml(file,xml.Replace("name=\"light\"","name=\"limit\""),"重复");
            RejectXml(file,xml.Replace("name=\"light\"","name=\"light\" vendor=\"1\""),"vendor");
            File.WriteAllText(file,xml.Replace("LynxEmbeddedIMU","ControlHubImuBHI260AP")
                .Replace("goBILDAPinpoint name=\"tracking\" port=\"0\" bus=\"1\"","goBILDAPinpoint name=\"tracking\" port=\"1\""));
            var legacy = RobotProfile.ImportXml(file);
            Check(legacy.Devices.Single(d => d.Name == "tracking").Port == 1 &&
                SensorCatalog.Model(legacy.Hubs[0]) == "BHI260AP","pre-bus XML");
            Console.WriteLine("PASS FTC XML topology, both IMUs, legacy port fallback, round trip, invalid and unsupported XML");
        }

        static async Task ConfigureSensors(string[] args)
        {
            await Edit();
            Click("NewProfile");
            Get<TextBox>("FileName").Text = "Sensors";
            Click("ConfirmName");
            Click("AddHub");
            Click("Done");

            var ports = Get<ItemsControl>("Ports");
            var port = Get<ComboBox>("DevicePort");
            var name = Get<TextBox>("DeviceName");
            var apply = Get<Button>("Apply");
            var scene = Get<TextBox>("SceneTargets");
            Hub(0);
            Click("EditHub");
            scene.Text = "320 0 -1 #FFFFFF";
            Check(!apply.IsEnabled, "invalid scene target");
            scene.Text = "440 0 130 #F04432\r\n0 450 115 #2972D2\r\n-280 -510 95 #179457";
            Click("Done");
            Hub(0);
            Category(3);
            Check(ports.Items.Count == 8, "digital port count");
            Add(0,"touch",2);
            name.Text = "limit";
            Add(1,"light",3);
            port.SelectedIndex = 0;
            Check(!apply.IsEnabled,"digital collision");
            port.SelectedIndex = 1;
            Add(2,"switch");
            Add(3,"out");
            Field<ComboBox>("SignalMode").SelectedIndex = 1;
            Add(4,"removeMe");
            Click("RemoveDevice");
            Category(4);
            Add(0,"pot");
            Field<TextBox>("initial").Text = "3.31";
            Check(!apply.IsEnabled, "voltage range");
            Field<TextBox>("initial").Text = "0.75";
            Category(5);
            Check(ports.Items.Count == 4,"I2C ports");
            Port(0);
            Check(name.Text == "imu" && !port.IsEnabled && !Get<ComboBox>("DeviceKind").IsEnabled &&
                Get<Button>("RemoveDevice").Visibility == Visibility.Collapsed,"built-in IMU protection");
            name.Text = "heading";
            Field<ComboBox>("ImuModel").SelectedIndex = 1;
            Field<ComboBox>("MountMode").SelectedIndex = 1;
            Field<ComboBox>("usb").SelectedIndex = 0;
            Check(!apply.IsEnabled, "parallel IMU axes");
            Field<ComboBox>("usb").SelectedIndex = 2;
            Add(1,"tracking");
            port.SelectedIndex = 0;
            Check(!apply.IsEnabled,"Pinpoint on reserved port");
            port.SelectedIndex = 1;
            Field<TextBox>("ticksPerMm","PodCalibration").Text = "20";
            Field<TextBox>("xOffsetMm","PodCalibration").Text = "-80.25";
            Field<ComboBox>("yReversed","PodCalibration").SelectedIndex = 1;
            Add(2,"color",2);
            Add(3,"conflict",2);
            Check(!apply.IsEnabled, "same bus/address conflict");
            var issues = Get<ListBox>("Issues");
            issues.SelectedItem = issues.Items.Cast<ProfileIssue>().Single(i => i.Device != null && i.Device.Name == "conflict");
            Check(name.Text == "conflict", "I2C navigation");
            Click("RemoveDevice");
            Add(3,"range",3);
            Add(5,"laser",4);
            UpTo("Hub List");
            Click("AddHub");
            Click("Done");
            Hub(1);
            Category(5);
            Add(0,"temporary",2);
            Click("RemoveDevice");
            Hub(0);
            Category(5);
            Snapshot(Directory.GetParent(Path.GetDirectoryName(args[3])).FullName,"i2c.png");
            Port(1);
            Snapshot(Directory.GetParent(Path.GetDirectoryName(args[3])).FullName,"p1-editor.png");
            Check(apply.IsEnabled, String.Join(" ",issues.Items.Cast<ProfileIssue>()));
            Click("Apply");
            await Wait(() => Get<DockPanel>("Editor").IsEnabled,"sensor apply");
            Check(Get<TextBlock>("Feedback").Text.Contains("已应用"),Get<TextBlock>("Feedback").Text);
            var store = new ProfileStore(args[3]);
            string saved = File.ReadAllText(store.Active);
            XmlRoundTrip(RobotProfile.Parse(saved),Path.GetDirectoryName(args[3]));
            Check(saved == File.ReadAllText(store.Active),"XML failure modified active profile");
            Click("Back");
        }

        static async Task ReopenSensors(string[] args,string folder)
        {
            await Open(args);
            var store = new ProfileStore(args[3]);
            var p = RobotProfile.Parse(File.ReadAllText(store.Active));
            await Edit();
            var original = File.ReadAllText(store.Active);
            try {
                configuration.WriteExport(p, store.Active);
                throw new Exception("Export can overwrite active profile");
            } catch (InvalidOperationException) { }
            foreach (string ext in new[] { "xml", "json" }) {
                string file = Path.Combine(folder, "p1." + ext);
                configuration.WriteExport(p, file);
                configuration.ImportConfiguration(file);
                Check(Get<ItemsControl>("Hubs").Items.Count == 2 && Get<Button>("Save").IsEnabled,
                    "Missing imported draft " + ext);
                Hub(0);
                Category(5);
                Port(1);
                Check(Get<TextBox>("DeviceName").Text == "tracking" && Get<TextBlock>("BusAddress").Text.Contains("0x31")
                    && Field<TextBox>("ticksPerMm","PodCalibration").Text == "20", "Lost Pinpoint metadata on import " + ext);
                accept = true;
                UpTo("Robot Configurations");
                Check(Get<TextBlock>("Active").Text == "Sensors" && File.ReadAllText(store.Active) == original,
                    "Import changed active configuration");
            }
            Profile("Sensors", "Edit");
            Hub(0);
            Category(5);
            Port(1);
            Check(Get<TextBlock>("RegistrationState").Text.Contains("HardwareMap"), "Live I2C registration missing");
            Snapshot(folder, "pinpoint-small.png", 1002, 620);
            Snapshot(folder, "pinpoint.png");
            UpTo("Robot Configurations");
            Click("Back");
            Console.WriteLine("PASS XML and JSON file export/import, active file protection, I2C address and live registration");
            var rows = Get<ItemsControl>("Registry").Items.Cast<Registration>().ToArray();
            Check(p.Hubs.Count == 2 && p.Devices.Count == 10 && rows.Length == p.Devices.Count &&
                p.Devices.All(d => rows.Any(r => r.name == d.Name && r.hub == d.Hub.Name && r.port == d.Port)),
                "sensor restart mismatch");
            Check(rows.Single(d => d.name == "color").address == 0x52 &&
                rows.Single(d => d.name == "range").bus == 1 &&
                rows.Single(d => d.name == "laser").port == 2, "I2C topology lost");
            var modes = Get<ComboBox>("Modes");
            modes.SelectedItem = modes.Items.Cast<Mode>().Single(m => m.className == "fixture.SensorProbe");
            await Wait(() => Get<Button>("StationInit").IsEnabled, "Confirm Java selection");
            Click("StationInit");
            await Wait(() => Get<Button>("StationStart").IsEnabled, "sensor INIT");
            Click("StationStart");
            var tm = Get<TextBox>("StationTelemetry");
            await Wait(() => tm.Text.Contains("V : 0.75"), "initial sensor input");
            var controls = Get<StackPanel>("LiveInputs").Children.OfType<DockPanel>().SelectMany(r => r.Children.Cast<UIElement>());
            controls.OfType<Slider>().Single().Value = 2.5;
            await Wait(() => tm.Text.Contains("V : 2.5") && tm.Text.Contains("LED : true") &&
                Get<TextBlock>("StationSensors").Text.Contains("LED ON") &&
                Get<TextBlock>("Sensors").Text.Contains("LED ON"), "sensor input and LED");
            Snapshot(folder,"p1-station.png");
            Click("OpenStation");
            Check(Get<Image>("SceneImage").Source != null && Get<TextBlock>("Sensors").Text.Contains("130.0 mm") &&
                tm.Text.Contains("range : OUT_OF_RANGE") && tm.Text.Contains("laser : 130"),
                "scene preview or target distance after restart");
            Snapshot(folder,"p1-monitor.png");
            Click("OpenStation");
            Click("StationStop");
            await Wait(() => Get<TextBlock>("StationRuntime").Text == "STOPPED", "sensor STOP");
            Check(Get<TextBlock>("Sensors").Text.Contains("LED OFF"),"STOP output");
            window.Close();
            Console.WriteLine("PASS WPF sensor editor, restart with 10 devices, Java voltage and LED in both views");
        }
    }
}
