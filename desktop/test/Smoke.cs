using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Studio
{
    // Exercise the real XAML, dispatcher and Java process without showing a window.
    // Intended for the BioBuzz go and bundled bench projects.
    internal static class Smoke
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
            modes.SelectedItem = modes.Items.Cast<Mode>().Single(m => m.className == "studio.diagnostics.TelemetryProbe");
            Click("Diagnostics");
            Click("Action");
            await WaitFor(() => Get<Button>("Step").IsEnabled);
            Click("Action");
            await WaitFor(() => Field("State") == "RUNNING" && Field("X (mm)") != null && Field("Encoder") != "0");
            var fields = new[] { "Loop", "Time (s)", "Encoder", "Heading", "X (mm)", "Power" };
            var first = fields.Select(Field).ToArray();
            if (first.Any(String.IsNullOrEmpty)) throw new Exception("Missing probe field: " + Log);
            string publication = Get<TextBlock>("TelemetryState").Text;
            await WaitFor(() => fields.Select(Field).Zip(first, (a,b) => a != null && a != b).All(changed => changed)
                && Int32.Parse(Field("Loop")) > Int32.Parse(first[0]) + 10);
            var rows = Get<ItemsControl>("Registry").Items.Cast<Registration>().ToArray();
            if (Get<Border>("DiagnosticPanel").Visibility != Visibility.Visible ||
                Get<TextBlock>("ModeState").Text != "RUNNING" || Get<TextBlock>("TelemetryState").Text == publication ||
                !rows.Any(r => r.type == "GoBildaPinpointDriver" && r.status == "READY") ||
                !rows.Any(r => r.type == "IMU" && r.status == "READY") ||
                Get<ItemsControl>("Servos").Items.Count != rows.Count(r => r.type == "Servo"))
                throw new Exception("Unexpected diagnostics: " + Log);

            var root = (FrameworkElement)window.Content;
            var size = new Size(1240, 850);
            root.Measure(size);
            root.Arrange(new Rect(size));
            root.UpdateLayout();
            var bitmap = new RenderTargetBitmap(1240, 850, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(root);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bitmap));
            using (var file = File.Create(Path.Combine(folder, "diagnostics.png"))) png.Save(file);

            Console.WriteLine("PASS WPF live telemetry: " + String.Join(", ", fields.Select((f,i) => f + " " + first[i] + " -> " + Field(f))));
            Click("Stop");
            await WaitFor(() => Get<TextBlock>("ModeState").Text == "STOPPED" && Field("State") == "STOPPED");
            var last = Log;
            var sequence = Get<TextBlock>("TelemetryState").Text;
            await Task.Delay(150);
            if (Log != last || sequence != Get<TextBlock>("TelemetryState").Text) throw new Exception("Updates after STOP");
            Console.WriteLine("PASS WPF diagnostics, device states, screenshot and stopped telemetry");
        }

        static async Task Linear(ComboBox modes)
        {
            var auto = modes.Items.Cast<Mode>().FirstOrDefault(m => m.className == "org.firstinspires.ftc.teamcode.AutoPath2");
            if (auto == null) return;
            modes.SelectedItem = auto;
            Click("Action");
            await WaitFor(() => Log.Contains("AutoPath2 ready") && Tick != "0 ticks");
            if (Get<Button>("Step").IsEnabled || Get<TextBlock>("ModeState").Text != "INIT")
                throw new Exception("LinearOpMode did not wait for START");
            Click("Action");
            await WaitFor(() => Get<TextBlock>("ModeState").Text == "RUNNING");
            string start = Tick;
            await WaitFor(() => Tick != start);
            if (Get<Button>("Action").IsEnabled) throw new Exception("LinearOpMode pause enabled");
            Click("Stop");
            await WaitFor(() => Get<TextBlock>("ModeState").Text == "STOPPED");
            if (Get<Button>("Export").IsEnabled || Get<TextBlock>("ThreadState").Text != "TERMINATED")
                throw new Exception("LinearOpMode stop or replay policy failed");
            Console.WriteLine("PASS WPF AutoPath2 ready, START, live steps, STOP and thread termination");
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
                if (Get<TextBlock>("Status").Text == "出错") break;
                if (ready()) return;
                await Task.Delay(25);
            }
            throw new Exception(Get<TextBlock>("Status").Text + " " + Get<TextBox>("Log").Text);
        }

        static async void Run()
        {
            int result = 0;
            try {
                if (window.Title != ShellIdentity.Name || window.Icon == null ||
                    Get<Image>("StudioLogo").Source != window.Icon)
                    throw new Exception("Missing Studio window or header branding");
                Console.WriteLine("PASS WPF application title, window icon and header logo");
                window.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
                await WaitFor(() => Get<Button>("Action").IsEnabled);
                var modes = Get<ComboBox>("Modes");
                var mode = modes.Items.Cast<Mode>().First(m => m.className.EndsWith(".ShovelCheck") ||
                    m.className == "example.EncoderBench");
                modes.SelectedItem = mode;
                Click("Action");
                await WaitFor(() => Get<Button>("Step").IsEnabled);
                Click("Action");
                await WaitFor(() => Tick != "0 ticks");
                Click("Action"); // Pause, including any in-flight frame.
                await WaitFor(() => Get<Button>("Step").IsEnabled);
                string before = Tick;
                Click("Step");
                await WaitFor(() => Tick != before && Get<Button>("Step").IsEnabled);
                if (Get<Button>("Export").IsEnabled) throw new Exception("Export offered before stop");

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
                await Probe(modes, folder.FullName);
                await Linear(modes);
            } catch (Exception error) {
                Console.Error.WriteLine(error);
                result = 1;
            } finally { Application.Current.Shutdown(result); }
        }

        [STAThread]
        public static int Main(string[] args)
        {
            var app = new Application();
            studio = new StudioWindow(args);
            window = studio.Window;
            app.Dispatcher.BeginInvoke(new Action(Run));
            return app.Run();
        }
    }
}
