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
    internal static class ConfigureTest
    {
        static Window window;
        static Grid page;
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
            window = new StudioWindow(args, false, message => { confirmations++; return accept; }).Window;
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
        }

        static void Add(int row, string name, int kind = 1)
        {
            Get<ListBox>("Ports").SelectedIndex = row;
            Get<ComboBox>("DeviceKind").SelectedIndex = kind;
            Get<TextBox>("DeviceName").Text = name;
        }

        static void Snapshot(string folder, string file)
        {
            var root = (FrameworkElement)window.Content;
            var size = new Size(1240, 850);
            root.Measure(size);
            root.Arrange(new Rect(size));
            root.UpdateLayout();
            var bitmap = new RenderTargetBitmap(1240, 850, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(root);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bitmap));
            using (var stream = File.Create(Path.Combine(folder, file))) png.Save(stream);
        }

        static void VerifyApplied(string motor)
        {
            var summary = Get<TextBlock>("StationConfigState").Text;
            Check(summary.Contains("已应用") && summary.Contains("2 Hub") && summary.Contains("有效") &&
                Get<TextBlock>("Profile").Text.StartsWith("Wiring") && Get<TextBlock>("StationHardware").Text.Contains("5"), summary);
            var rows = Get<ItemsControl>("Registry").Items.Cast<Registration>().ToArray();
            Check(rows.Length == 5 && rows.Any(r => r.name == motor && r.port == 0) &&
                rows.Any(r => r.name == "roller" && r.type == "CRServo" && r.port == 1) &&
                rows.Any(r => r.name == "grip" && r.type == "Servo" && r.port == 0) &&
                rows.Any(r => r.name == "shooter1" && r.port == 1) &&
                rows.Any(r => r.name == "shooter2" && r.port == 0 && r.hub != rows.Single(d => d.name == motor).hub),
                "Unexpected live SDK registry for " + motor);
        }

        static async Task Apply(string motor)
        {
            Click("Save");
            Click("Back");
            Check(!Get<Button>("StationInit").IsEnabled && Get<TextBlock>("StationConfigState").Text.Contains("未应用"),
                "A saved change must block INIT until applied");
            await Edit();
            Click("Apply");
            await Wait(() => Get<DockPanel>("Editor").IsEnabled, "Apply profile");
            Click("Back");
            VerifyApplied(motor);
        }

        static async Task RunProbe(string probe, string name, double power)
        {
            var modes = Get<ComboBox>("Modes");
            modes.SelectedItem = modes.Items.Cast<Mode>().Single(m => m.className == "fixture." + probe);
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
            var op = modes.Items.Cast<Mode>().First(m => m.className.EndsWith(".ShovelCheck") ||
                m.className == "example.EncoderBench");
            var registry = Get<ItemsControl>("Registry");
            var names = registry.Items.Cast<Registration>().Select(d => d.name).OrderBy(n => n).ToArray();
            await Edit();
            Check(Get<ListBox>("Issues").Items.Cast<ProfileIssue>().Any(i => i.Severity == "Warning"),
                "Original wiring must not appear verified");
            Click("SaveAs");
            Get<TextBox>("FileName").Text = "迁移样机";
            Click("ConfirmName");
            Click("Apply");
            await Wait(() => Get<DockPanel>("Editor").IsEnabled, "Apply migrated wiring");
            Click("Back");
            Check(Get<TextBlock>("Profile").Text.StartsWith("迁移样机") &&
                registry.Items.Cast<Registration>().Select(d => d.name).OrderBy(n => n).SequenceEqual(names),
                "Migrated registry did not match the original");
            modes.SelectedItem = op;
            Click("StationInit");
            await Wait(() => Get<Button>("StationStart").IsEnabled, "INIT migrated wiring");
            Click("StationStart");
            await Wait(() => Get<TextBlock>("Tick").Text != "0 ticks" &&
                Get<TextBox>("StationTelemetry").Text.Length > 0, "Run migrated wiring");
            Click("StationStop");
            await Wait(() => Get<TextBlock>("StationRuntime").Text == "STOPPED", "Stop migrated wiring");
            await Edit();
            var library = Get<ComboBox>("Profiles");
            library.SelectedItem = library.Items.Cast<ProfileFile>().Single(f => f.Path == args[3]);
            Click("LoadProfile");
            Click("Apply");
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
            var hubs = Get<ListBox>("Hubs");
            Check(hubs.Items.Count == 1 && Get<ListBox>("Ports").Items.Count == 10, "Missing Control Hub ports");
            Add(0, "shooter0");
            Get<ComboBox>("MotorDirection").SelectedIndex = 1;
            Add(1, "shooter1");
            Add(4, "grip");
            Add(5, "roller", 2);
            Get<ComboBox>("DevicePort").SelectedIndex = 0;
            Check(!Get<Button>("Apply").IsEnabled, "CR Servo collision was accepted");
            Get<ComboBox>("DevicePort").SelectedIndex = 1;
            Click("AddHub");
            Get<TextBox>("HubName").Text = "Auxiliary";
            Check(hubs.Items.Count == 2 && hubs.SelectedIndex == 1, "Expansion Hub not selected");
            Add(0, "shooter2");
            Click("Back");
            Check(confirmations == 1 && Get<Grid>("ConfigureHost").Visibility == Visibility.Visible, "Discard cancellation");
            Click("AddHub");
            Click("DeleteHub");
            Check(hubs.Items.Count == 2, "Hub removal failed");
            hubs.SelectedIndex = 0;
            Get<ListBox>("Ports").SelectedIndex = 1;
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
            Get<ListBox>("Hubs").SelectedIndex = 0;
            Get<ListBox>("Ports").SelectedIndex = 0;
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
            Click("SaveAs");
            Get<TextBox>("FileName").Text = "Temporary";
            Click("ConfirmName");
            var temp = new ProfileStore(args[3]).Managed("Temporary");
            Check(File.Exists(temp), "Save As failed");
            Get<ListBox>("Ports").SelectedIndex = 0;
            Click("RemoveDevice");
            accept = true;
            Click("ReloadProfile");
            Get<ListBox>("Ports").SelectedIndex = 0;
            Check(confirmations == 1 && Get<TextBox>("DeviceName").Text == "Flywheel", "Reload failed");
            File.AppendAllText(temp, "\n");
            Get<TextBox>("DeviceName").Text = "DoNotOverwrite";
            Click("Save");
            Check(Get<TextBlock>("Feedback").Text.Contains("磁盘") && !File.ReadAllText(temp).Contains("DoNotOverwrite"),
                "Concurrent change was overwritten");
            Click("ReloadProfile");
            var library = Get<ComboBox>("Profiles");
            foreach (var file in new[] { "Wiring", "Temporary" }) {
                library.SelectedItem = library.Items.Cast<ProfileFile>().Single(f => f.Name == file);
                Click("LoadProfile");
                Check(Get<TextBlock>("Editing").Text.StartsWith(file), "Profile switch failed");
            }
            Click("DeleteProfile");
            Check(confirmations == 3 && !File.Exists(temp) && !Get<Button>("DeleteProfile").IsEnabled, "Unsafe deletion");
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
            Click("Apply");
            await Wait(() => Get<DockPanel>("Editor").IsEnabled, "Apply saved changes on restart");
            Click("Back");
            VerifyApplied("Flywheel");
            window.Close();
            Console.WriteLine("PASS new desktop process: restored applied profile, ran Flywheel, save as, reload, switch and delete");
        }
    }
}
