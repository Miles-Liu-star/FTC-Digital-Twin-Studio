using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Studio
{
    // Exercise the real editor, profile store, WPF dispatcher and Java process.
    internal static partial class ConfigureTest
    {
        static Window window;
        static Grid page;
        static ConfigureRobot configuration;
        static bool accept;
        static int confirmations;
        static T Get<T>(string name) { return (T)(window.FindName(name) ?? page.FindName(name)); }
        static void Check(bool ok, string message) { if (!ok) throw new Exception("Configure Robot: " + message); }

        static void Click(string name)
        {
            var button = Get<Button>(name);
            Check(button.IsEnabled, name + " disabled");
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }

        static async Task Wait(Func<bool> ready, string operation)
        {
            for (int i = 0; i < 500; i++) {
                if (ready()) return;
                if (Get<TextBlock>("StationRuntime").Text == "ERROR") break;
                await Task.Delay(25);
            }
            throw new Exception(operation + " failed: " + Get<TextBox>("StationErrors").Text +
                (page == null ? "" : Get<TextBlock>("Feedback").Text));
        }

        static async Task Open(string[] args)
        {
            page = null;
            var studio = new StudioWindow(args, false, message => { confirmations++; return accept; });
            configuration = studio.Configuration;
            window = studio.Window;
            window.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
            await Wait(() => Get<Button>("Action").IsEnabled, "Load project");
            Click("OpenStation");
        }

        static async Task Edit()
        {
            var host = Get<Grid>("ConfigureHost");
            Click("ConfigureRobot");
            await Wait(() => host.Visibility == Visibility.Visible && host.Children.Count > 0, "Open editor");
            page = (Grid)host.Children[0];
            var files = Get<ItemsControl>("Profiles");
            Check(Get<TextBlock>("PageTitle").Text == "Robot Configurations" && files.Visibility == Visibility.Visible,
                "Configure Robot skipped the library");
            var active = files.Items.Cast<ConfigureRobot.ProfileRow>().Single(r => r.Status.StartsWith("Active"));
            Check(!active.CanDelete && !RowButton(window, "Profiles", files.Items.IndexOf(active), "Delete").IsEnabled,
                "Active robot can be deleted");
        }

        internal static System.Collections.Generic.IEnumerable<T> Descendants<T>(DependencyObject parent) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++) {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is T) yield return (T)child;
                foreach (var item in Descendants<T>(child)) yield return item;
            }
        }

        internal static Button RowButton(Window target, string list, int index, string command)
        {
            var root = (FrameworkElement)target.Content;
            var area = new Size(1240, 850);
            root.Measure(area);
            root.Arrange(new Rect(area));
            root.UpdateLayout();
            var panel = (Grid)((Grid)target.FindName("ConfigureHost")).Children[0];
            var rows = (ItemsControl)panel.FindName(list);
            var row = rows.ItemContainerGenerator.ContainerFromIndex(index);
            Check(row != null && rows.Visibility == Visibility.Visible, "Missing row " + list + " " + index);
            var button = Descendants<Button>(row).Single(b => (string)b.Tag == command);
            Check(button.ActualHeight > 20 && button.ActualWidth > 20, "No layout for " + command);
            return button;
        }

        static void Row(string list, int index, string command)
        {
            var button = RowButton(window, list, index, command);
            Check(button.IsEnabled, "Disabled row " + command);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }

        static void Profile(string name, string action)
        {
            var profiles = Get<ItemsControl>("Profiles");
            var row = profiles.Items.Cast<ConfigureRobot.ProfileRow>().Single(r => r.File.Name == name);
            int index = profiles.Items.IndexOf(row);
            Row("Profiles", index, action);
        }

        static void UpTo(string title)
        {
            for (int i = 0; i < 5 && Get<TextBlock>("PageTitle").Text != title; i++) Click("Back");
            Check(Get<TextBlock>("PageTitle").Text == title, "Cannot return to " + title);
        }

        static void Hub(int index)
        {
            UpTo("Hub List");
            Row("Hubs", index, "Hub");
            Check(Get<ItemsControl>("Categories").Items.Count == 6 &&
                Get<StackPanel>("PortList").Visibility == Visibility.Collapsed, "Expected six categories before ports");
        }

        static void Category(int index)
        {
            UpTo("Device Categories");
            Row("Categories", index, "Category");
            Check(Get<StackPanel>("PortList").Visibility == Visibility.Visible, "Ports missing");
        }

        static void Port(int row)
        {
            if (Get<TextBlock>("PageTitle").Text == "Device Settings") Click("Done");
            Row("Ports", row, "Port");
            Check(Get<TextBlock>("PageTitle").Text == "Device Settings", "Missing device settings");
        }

        static void Add(int row, string name, int kind = 1)
        {
            Port(row);
            Get<ComboBox>("DeviceKind").SelectedIndex = kind;
            Get<TextBox>("DeviceName").Text = name;
        }

        static void Snapshot(string folder, string file, int width = 1240, int height = 850)
        {
            var root = (FrameworkElement)window.Content;
            var size = new Size(width, height);
            root.Measure(size);
            root.Arrange(new Rect(size));
            root.UpdateLayout();
            var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(root);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bitmap));
            using (var stream = File.Create(Path.Combine(folder, file))) png.Save(stream);
        }

        static void VerifyApplied(string motor)
        {
            var summary = Get<TextBlock>("StationConfigState").Text;
            Check(summary == "Configured · 2 Hub" &&
                Get<TextBlock>("DiagnosticConfig").Text.EndsWith("Wiring.json") && Get<TextBlock>("StationHardware").Text.Contains("6"), summary);
            var rows = Get<ItemsControl>("Registry").Items.Cast<Registration>().ToArray();
            Check(rows.Length == 6 && rows.Any(r => r.name == "imu" && r.port == 0 && r.address == 0x28) && rows.Any(r => r.name == motor && r.port == 0) &&
                rows.Any(r => r.name == "roller" && r.type == "CRServo" && r.port == 1) &&
                rows.Any(r => r.name == "grip" && r.type == "Servo" && r.port == 0) &&
                rows.Any(r => r.name == "shooter1" && r.port == 1) &&
                rows.Any(r => r.name == "shooter2" && r.port == 0 && r.hub != rows.Single(d => d.name == motor).hub),
                "Unexpected live SDK registry for " + motor);
        }

        static async Task Apply(string motor)
        {
            Click("Save");
            UpTo("Robot Configurations");
            Click("Back");
            Check(!Get<Button>("StationInit").IsEnabled && Get<TextBlock>("StationConfigState").Text.Contains("未应用"),
                "A saved change must block INIT until applied");
            await Edit();
            Profile("Wiring", "Activate");
            await Wait(() => Get<DockPanel>("Editor").IsEnabled, "Apply profile");
            Click("Back");
            VerifyApplied(motor);
        }

        static async Task RunProbe(string probe, string name, double power)
        {
            var modes = Get<ComboBox>("Modes");
            modes.SelectedItem = modes.Items.Cast<Mode>().Single(m => m.className == "fixture." + probe);
            await Wait(() => Get<Button>("StationInit").IsEnabled, "Confirm Java selection");
            Click("StationInit");
            await Wait(() => Get<Button>("StationStart").IsEnabled, "INIT " + probe);
            if (name == "Flywheel")
                Check(Get<TextBox>("StationTelemetry").Text.Contains("Direction : REVERSE"), "Lost direction");
            Click("StationStart");
            await Wait(() => Get<TextBox>("StationTelemetry").Text.Contains(name + " : ") &&
                Get<ItemsControl>("Motors").Items.Cast<DeviceRow>().Any(m =>
                    m.Name == name && m.Power == power && m.Encoder > 0), "Run " + probe);
        }

        static async Task CheckMigration(string[] args)
        {
            await Open(args);
            var modes = Get<ComboBox>("Modes");
            var op = modes.Items.Cast<Mode>().First(m => m.className == "example.EncoderBench");
            var registry = Get<ItemsControl>("Registry");
            var names = registry.Items.Cast<Registration>().Select(d => d.name).OrderBy(n => n).ToArray();
            await Edit();
            Profile("base", "Edit");
            Check(Get<ItemsControl>("Hubs").Items.Count == 0, "Missing wiring was rendered as installed Hubs");
            Check(Get<ListBox>("Issues").Items.Cast<ProfileIssue>().Any(i => i.Severity == "Warning"),
                "Original wiring must not appear verified");
            Click("ReviewWiring");
            Check(Get<ItemsControl>("Hubs").Items.Count == 2, "Migration preview");
            Click("SaveAs");
            Get<TextBox>("FileName").Text = "迁移样机";
            Click("ConfirmName");
            Click("Apply");
            await Wait(() => Get<DockPanel>("Editor").IsEnabled, "Apply migrated wiring");
            Click("Back");
            Check(Get<TextBlock>("DiagnosticConfig").Text.EndsWith("迁移样机.json") &&
                registry.Items.Cast<Registration>().Select(d => d.name).OrderBy(n => n).SequenceEqual(names),
                "Migrated registry did not match the original");
            modes.SelectedItem = op;
            await Wait(() => Get<Button>("StationInit").IsEnabled, "Confirm Java selection");
            Click("StationInit");
            await Wait(() => Get<Button>("StationStart").IsEnabled, "INIT migrated wiring");
            Click("StationStart");
            await Wait(() => Get<TextBlock>("Tick").Text != "0 ticks" &&
                Get<TextBox>("StationTelemetry").Text.Length > 0, "Run migrated wiring");
            Click("StationStop");
            await Wait(() => Get<TextBlock>("StationRuntime").Text == "STOPPED", "Stop migrated wiring");
            await Edit();
            Profile("base", "Activate");
            await Wait(() => Get<DockPanel>("Editor").IsEnabled, "Restore protected profile");
            Click("Back");
            Check(new ProfileStore(args[3]).Active == args[3], "Failed to restore the original configuration");
            window.Close();
            Console.WriteLine("PASS WPF migrated " + names.Length + " devices, ran " + op.className + " and restored original");
        }

        public static async Task Run(string[] args, string folder)
        {
            var dir = Directory.CreateDirectory(Path.Combine(folder, "configure-" + Guid.NewGuid().ToString("N")));
            var copy = (string[])args.Clone();
            copy[3] = Path.Combine(dir.FullName, "base.json");
            copy[4] = Path.Combine(dir.FullName, "input.json");
            File.Copy(args[3], copy[3]);
            File.Copy(args[4], copy[4]);
            await CheckMigration(copy);
            copy[2] = Path.GetFullPath("runtime/fixtures/configure");
            await Open(copy);
            await Edit();
            Click("NewProfile");
            Get<TextBox>("FileName").Text = "Wiring";
            Click("ConfirmName");
            var hubs = Get<ItemsControl>("Hubs");
            Check(hubs.Items.Count == 0 && Get<Button>("Save").IsEnabled, "New draft must be empty and valid");
            Click("AddHub");
            Click("DeleteHub");
            Check(hubs.Items.Count == 0 && Get<Button>("Save").IsEnabled, "Removing last Hub left an IMU");
            Click("AddHub");
            Click("Done");
            Check(hubs.Items.Count == 1, "Expected only the Control Hub");
            Hub(0);
            Category(0);
            Check(Get<ItemsControl>("Ports").Items.Count == 4, "Missing motor ports");
            Add(0, "shooter0");
            Get<ComboBox>("MotorDirection").SelectedIndex = 1;
            var ticks = Field<TextBox>("ticksPerRevolution");
            Check(ticks.Text == "", "Invented motor encoder resolution");
            ticks.Text = "-1";
            Check(!Get<Button>("Save").IsEnabled, "Accepted invalid motor encoder resolution");
            ticks.Clear();
            Check(Get<Button>("Save").IsEnabled, "Optional motor resolution became mandatory");
            Add(1, "shooter1");
            Category(1);
            Check(Get<ItemsControl>("Ports").Items.Count == 6, "Missing PWM ports");
            Add(0, "grip");
            Category(2);
            Add(1, "roller");
            Get<ComboBox>("DevicePort").SelectedIndex = 0;
            Check(!Get<Button>("Apply").IsEnabled, "CR Servo collision was accepted");
            Get<ComboBox>("DevicePort").SelectedIndex = 1;
            UpTo("Hub List");
            Click("AddHub");
            Get<TextBox>("HubName").Text = "Auxiliary";
            Click("Done");
            Check(hubs.Items.Count == 2, "Expansion Hub not added");
            Hub(1);
            Category(0);
            Add(0, "shooter2");
            UpTo("Hub List");
            Click("Back");
            Check(confirmations == 1 && Get<TextBlock>("PageTitle").Text == "Hub List", "Discard cancellation");
            Click("AddHub");
            Click("DeleteHub");
            Check(hubs.Items.Count == 2, "Hub removal failed");
            Snapshot(folder, "hubs.png");
            Hub(0);
            Snapshot(folder, "categories.png");
            var counts = Descendants<TextBlock>(Get<ItemsControl>("Categories")).Select(t => t.Text)
                .Where(text => text.Length != 0 && Char.IsDigit(text[0])).ToArray();
            Check(counts.SequenceEqual(new[] { "2 Devices", "1 Device", "1 Device", "0 Devices", "0 Devices", "1 Device" }),
                "Category counts do not match the Hub");
            Category(0);
            Snapshot(folder, "motors.png");
            Port(1);
            Get<ComboBox>("DevicePort").SelectedIndex = 0;
            Check(!Get<Button>("Apply").IsEnabled && Get<ListBox>("Issues").Items.Cast<ProfileIssue>()
                .Any(i => i.Severity == "Error" && i.Device != null), "Motor conflict was accepted");
            Snapshot(folder, "configure-conflict.png");
            var issues = Get<ListBox>("Issues");
            issues.SelectedItem = issues.Items.Cast<ProfileIssue>().First(i => i.Device.Name == "shooter0");
            Check(Get<TextBox>("DeviceName").Text == "shooter0", "Validation link did not select shooter0");
            issues.SelectedItem = issues.Items.Cast<ProfileIssue>().First(i => i.Device.Name == "shooter1");
            Check(Get<TextBox>("DeviceName").Text == "shooter1", "Validation link did not select shooter1");
            Get<ComboBox>("DevicePort").SelectedIndex = 1;
            await Apply("shooter0");
            await RunProbe("ShooterProbe", "shooter0", 0.25);
            await Edit();
            Check(Get<TextBlock>("StationRuntime").Text == "STOPPED", "Opening editor did not stop the active program");
            Snapshot(folder, "configurations.png");
            Snapshot(folder, "configurations-small.png", 1002, 620);
            Profile("Wiring", "Edit");
            Hub(0);
            Category(0);
            Port(0);
            Check(Get<TextBlock>("RegistrationState").Text.Contains("HardwareMap"), "Motor registration status");
            var name = Get<TextBox>("DeviceName");
            Check(name.Text == "shooter0", "Wrong edit target");
            foreach (var invalid in new[] { "", " ", "a/b", " Flywheel", "__type" }) {
                name.Text = invalid;
                Check(!Get<Button>("Apply").IsEnabled && !Get<Button>("Save").IsEnabled, "Invalid name " + invalid);
            }
            name.Text = "shooter1";
            Check(!Get<Button>("Apply").IsEnabled, "Duplicate name was accepted");
            name.Text = "Flywheel";
            Snapshot(folder, "configure.png");
            await Apply("Flywheel");
            window.Close();
            string arguments = String.Join(" ", copy.Select(arg => "\"" + arg + "\"")) + " --configuration-restart";
            using (var child = Process.Start(new ProcessStartInfo(typeof(ConfigureTest).Assembly.Location, arguments)
                { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true })) {
                var output = child.StandardOutput.ReadToEndAsync();
                var errors = child.StandardError.ReadToEndAsync();
                if (!await Task.Run(() => child.WaitForExit(45000))) {
                    child.Kill();
                    throw new Exception("Desktop restart timed out");
                }
                Console.Write(await output);
                Check(child.ExitCode == 0, "Restart validation failed " + await errors);
            }
            await ReopenSensors(copy,folder);
            Check(File.ReadAllBytes(copy[3]).SequenceEqual(File.ReadAllBytes(args[3])) &&
                  File.ReadAllBytes(copy[4]).SequenceEqual(File.ReadAllBytes(args[4])), "Modified original profiles");
            Console.WriteLine("PASS WPF Configure Robot: two Hubs, conflict navigation, rename, live stop, apply, desktop restart and SDK motor feedback");
        }

        public static async Task Reopen(string[] args)
        {
            await Open(args);
            VerifyApplied("Flywheel");
            await RunProbe("FlywheelProbe", "Flywheel", 0.5);
            Snapshot(Directory.GetParent(Path.GetDirectoryName(args[3])).FullName, "configure-station.png");
            Click("StationStop");
            await Wait(() => Get<TextBlock>("StationRuntime").Text == "STOPPED", "Stop Flywheel");
            await Edit();
            Profile("Wiring", "Edit");
            Click("SaveAs");
            Get<TextBox>("FileName").Text = "Temporary";
            Click("ConfirmName");
            var temp = new ProfileStore(args[3]).Managed("Temporary");
            Check(File.Exists(temp), "Save As failed");
            Hub(0);
            Category(0);
            Port(0);
            Click("RemoveDevice");
            accept = true;
            Click("ReloadProfile");
            Hub(0);
            Category(0);
            Port(0);
            Check(confirmations == 1 && Get<TextBox>("DeviceName").Text == "Flywheel", "Reload failed");
            File.AppendAllText(temp, "\n");
            Get<TextBox>("DeviceName").Text = "DoNotOverwrite";
            Click("Save");
            Check(Get<TextBlock>("Feedback").Text.Contains("磁盘") && !File.ReadAllText(temp).Contains("DoNotOverwrite"),
                "Concurrent change was overwritten");
            Click("ReloadProfile");
            UpTo("Robot Configurations");
            foreach (var file in new[] { "Wiring", "Temporary" }) {
                Profile(file, "Edit");
                Check(Get<TextBlock>("Editing").Text.StartsWith(file) && Get<TextBlock>("Active").Text == "Wiring",
                    "Edit switched active profile");
                Click("Back");
            }
            Profile("Temporary", "Delete");
            Check(confirmations == 3 && !File.Exists(temp), "Unsafe deletion");
            Profile("Wiring", "Duplicate");
            Get<TextBox>("FileName").Text = "Copy";
            Click("ConfirmName");
            var copy = new ProfileStore(args[3]).Managed("Copy");
            Check(File.Exists(copy) && Get<TextBlock>("Active").Text == "Wiring", "Duplicate changed active file");
            var contentBefore = File.ReadAllText(copy);
            File.WriteAllText(copy, "{}");
            Profile("Copy", "Activate");
            Check(Get<TextBlock>("Feedback").Text.Contains("motors") && Get<TextBlock>("Active").Text == "Wiring"
                && new ProfileStore(args[3]).Active != copy, "Invalid activation replaced the active robot");
            VerifyApplied("Flywheel");
            File.WriteAllText(copy, contentBefore);
            accept = false;
            Profile("Copy", "Delete");
            Check(File.Exists(copy), "Cancelled deletion lost file");
            accept = true;
            Profile("Copy", "Delete");
            Check(!File.Exists(copy), "Copy was not deleted");
            Click("Back");
            VerifyApplied("Flywheel");
            window.Close();
            var store = new ProfileStore(args[3]);
            string active = store.Active;
            Check(new ProfileStore(args[3], false).Active == args[3] && new ProfileStore(args[3]).Active == active,
                "Baseline regression selection changed the desktop robot");
            var content = File.ReadAllText(active);
            store.Save(active, content + "\n", content);
            store.Select(store.Original);
            store.Select(active);
            Check(store.Pending == active, "Switching back cleared the pending edit to the applied file");
            window = new StudioWindow(args).Window;
            window.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
            await Wait(() => Get<TextBlock>("StationConfigState").Text.Contains("未应用"), "Restore pending profile");
            Check(Get<ComboBox>("Modes").Items.Count > 0 && !Get<Button>("Action").IsEnabled &&
                Get<ItemsControl>("Registry").Items.Count == 0, "Unapplied changes registered on restart");
            Click("OpenStation");
            await Edit();
            Profile("Wiring", "Activate");
            await Wait(() => Get<DockPanel>("Editor").IsEnabled, "Apply saved changes on restart");
            Click("Back");
            VerifyApplied("Flywheel");
            await ConfigureSensors(args);
            window.Close();
            Console.WriteLine("PASS new desktop process: restored applied profile, ran Flywheel, save as, reload, switch and delete");
        }
    }
}
