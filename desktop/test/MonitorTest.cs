using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Studio
{
    // Exercise the production selector, routing, templates and layout without an attached device.
    internal static class MonitorTest
    {
        public static void Run(string settingsPath, string outputDirectory)
        {
            Directory.CreateDirectory(outputDirectory);
            Window window;
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Main.xaml"))
                window = (Window)XamlReader.Load(stream);
            try {
                ((TextBlock)window.FindName("Project")).Text = "Input monitor  ·  模拟输入测试";
                ((TextBlock)window.FindName("Profile")).Text = "测试数据  /  虚拟设备";
                ((TextBlock)window.FindName("Heading")).Text = "测试输出快照";
                ((TextBlock)window.FindName("Source")).Text = "FTC Gamepad";
                ((ScrollViewer)window.FindName("Hardware")).Visibility = Visibility.Collapsed;
                var modes = (ComboBox)window.FindName("Modes");
                modes.Items.Add("输入测试  /  未启动 OpMode");
                modes.SelectedIndex = 0;
                foreach (var name in new[] { "Action", "Step", "Stop" }) ((Button)window.FindName(name)).IsEnabled = false;

                var settings = InputSettings.Load(settingsPath);
                var router = new InputRouter(settings);
                var monitor = new InputMonitor(window, mode => router.ChangeMode(mode));
                var inputModes = (ComboBox)window.FindName("InputModes");
                var poll = new ControllerPoll();
                inputModes.SelectedIndex = (int)InputMode.KeyboardOnly;
                router.Poll(poll);
                router.KeyDown(Key.W);
                router.KeyDown(Key.Right);
                router.KeyDown(Key.C);
                router.KeyDown(Key.Q);
                router.KeyDown(Key.J);
                router.Poll(poll);
                Snapshot(window, monitor, router.View, outputDirectory, "keyboard");

                router.Clear();
                inputModes.SelectedIndex = (int)InputMode.OneControllerKeyboard;
                var a = new ControllerSample { Id = "fixture-1", Name = "虚拟测试 A", Profile = "ps5", GuideAvailable = true };
                poll.Devices.Add(a);
                router.Poll(poll);
                Claim(router, poll, a, settings.ClaimOne);
                a.Pad = new PadState { left_stick_x = 0.35, left_stick_y = -0.64, right_stick_y = 0.28,
                    left_trigger = 0.67, right_trigger = 0.31, x = true, left_stick_button = true, dpad_up = true };
                router.KeyDown(Key.A);
                router.KeyDown(Key.Down);
                router.KeyDown(Key.I);
                router.KeyDown(Key.E);
                router.KeyDown(Key.Z);
                router.Poll(poll);
                Snapshot(window, monitor, router.View, outputDirectory, "hybrid");

                router.Clear();
                a.Pad = new PadState();
                inputModes.SelectedIndex = (int)InputMode.TwoControllers;
                var b = new ControllerSample { Id = "fixture-2", Name = "虚拟测试 B", Profile = "xbox", GuideAvailable = true };
                poll.Devices.Add(b);
                router.Poll(poll);
                Claim(router, poll, a, settings.ClaimOne);
                Claim(router, poll, b, settings.ClaimTwo);
                a.Pad = new PadState { left_stick_x = -0.56, left_stick_y = 0.49, right_stick_x = 0.41,
                    left_trigger = 0.35, right_trigger = 0.82, y = true, left_bumper = true, dpad_right = true };
                b.Pad = new PadState { left_stick_y = -0.82, right_stick_x = 0.39, right_stick_y = -0.68,
                    left_trigger = 0.76, right_trigger = 0.22, x = true, right_bumper = true, dpad_left = true };
                router.Poll(poll);
                Snapshot(window, monitor, router.View, outputDirectory, "dual");

                a.Pad = new PadState();
                router.Poll(poll);
                Claim(router, poll, a, settings.ClaimTwo);
                a.Pad = new PadState { left_stick_x = 0.62, right_trigger = 0.44, x = true };
                router.Poll(poll);
                Snapshot(window, monitor, router.View, outputDirectory, "conflict");
                if (router.View.Source2 != "手柄 A" || router.View.One.left_stick_x != 0 || router.View.Two.right_bumper)
                    throw new Exception("Monitor did not reflect the exclusive ownership transfer.");
                Console.WriteLine("PASS WPF input modes, live monitor and four simulated snapshots");
            } finally { window.Close(); }
        }

        static void Claim(InputRouter router, ControllerPoll poll, ControllerSample device, FieldInfo button)
        {
            device.GuideObserved = true;
            device.Pad = new PadState { guide = true };
            button.SetValue(device.Pad, true);
            router.Poll(poll);
            device.Pad = new PadState();
            router.Poll(poll);
        }

        static void Snapshot(Window window, InputMonitor monitor, InputView view, string folder, string scenario)
        {
            var modes = (ComboBox)window.FindName("InputModes");
            if (modes.SelectedIndex != (int)view.Mode) throw new Exception("Mode selection failed in " + scenario);
            monitor.Render(view);
            if (((TextBlock)window.FindName("InputStatus")).Text != view.Status)
                throw new Exception("Incorrect assignment status");

            // The upper pane in these test renders lists the same FTC fields as the outgoing frame.
            var text = new StringBuilder();
            text.AppendLine("FTC field             Gamepad 1  Gamepad 2");
            foreach (var field in PadState.Fields)
                text.AppendFormat(CultureInfo.InvariantCulture, "{0,-20} {1,10:0.00} {2,10:0.00}\n", field.Name,
                    field.GetValue(view.One), field.GetValue(view.Two));
            var output = (TextBox)window.FindName("Log");
            output.Text = text.ToString().TrimEnd();
            output.FontSize = 13;
            TextBlock.SetLineHeight(output, 17);
            var root = (FrameworkElement)window.Content;
            foreach (var size in new[] { new Size(1002, 620), new Size(1240, 850) }) {
                root.Measure(size);
                root.Arrange(new Rect(size));
                root.UpdateLayout();
                foreach (var name in new[] { "Gamepad1", "Gamepad2" }) {
                    var pad = (Control)window.FindName(name);
                    var label = (TextBlock)pad.Template.FindName("Source", pad);
                    if (label.Text != (name == "Gamepad1" ? view.Source1 : view.Source2) || pad.ActualHeight < 80 ||
                        pad.TranslatePoint(new Point(0, pad.ActualHeight), root).Y > size.Height)
                        throw new Exception("Gamepad panel layout or ownership failed in " + scenario);
                }
            }
            var bitmap = new RenderTargetBitmap(1240, 850, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(root);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bitmap));
            using (var file = File.Create(Path.Combine(folder, scenario + ".png"))) png.Save(file);
        }
    }
}
