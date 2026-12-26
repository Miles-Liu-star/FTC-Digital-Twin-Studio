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
                window.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
                await WaitFor(() => Get<Button>("Action").IsEnabled);
                var mode = (Mode)Get<ComboBox>("Modes").SelectedItem;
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
