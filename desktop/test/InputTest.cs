using System;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;

namespace Studio
{
    internal static class InputTest
    {
        [STAThread]
        public static int Main(string[] args)
        {
            try {
                if (args[1] == "--focus") { FocusTest(args[0]); return 0; }
                foreach (string locale in new[] { "zh-CN", "zh-TW", "zh-Hant", "zh-Hans", "en-US", "en-GB" }) {
                    var ui = Brand.UiCulture(System.Globalization.CultureInfo.GetCultureInfo(locale));
                    Check(ui.Name == (locale.StartsWith("en") ? locale : "zh-CN"), "UI language " + locale);
                }
                Console.WriteLine("PASS simplified Chinese UI fallback and English locale preservation");
                Directory.CreateDirectory(args[1]);
                string path = Path.Combine(args[1], "frames.jsonl");
                RoutingTest.Run(args[0], path);
                SdlTest.Run();
                NativeRouting(InputSettings.Load(args[0]), path);
                KeyboardEvents(args[0], path);
                MonitorTest.Run(args[0], args[1]);
                return 0;
            } catch (Exception error) {
                Console.Error.WriteLine(error);
                return 1;
            }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool PostMessage(IntPtr hwnd, int message, int key, int flags);

        static int VisibleEditors(DependencyObject parent)
        {
            var element = parent as UIElement;
            if (element != null && !element.IsVisible) return 0;
            int count = Gamepads.Editable(element) ? 1 : 0;
            for (int i=0; i<System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent); i++)
                count += VisibleEditors(System.Windows.Media.VisualTreeHelper.GetChild(parent, i));
            return count;
        }

        static void FocusTest(string path)
        {
            Window w;
            using (var xaml = typeof(InputTest).Assembly.GetManifestResourceStream("Main.xaml"))
                w = (Window)XamlReader.Load(xaml);
            using (var pads = new Gamepads(w, path)) {
                var box = (ComboBox)w.FindName("InputModes");
                Action pump = () => w.Dispatcher.Invoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, new Action(() => {}));
                w.Show();
                try {
                    w.Activate();
                    pump();
                    var root = (FrameworkElement)w.Content;
                    var hwnd = new WindowInteropHelper(w).Handle;
                    int received = 0;
                    w.AddHandler(Keyboard.PreviewKeyDownEvent, new KeyEventHandler(delegate { received++; }), true);
                    root.Focus();
                    pump();
                    Check(VisibleEditors(root) == 0, "idle before typing");
                    foreach (int key in new[] { 65, 87, 70, 74, 81, 89, 84, 69, 83, 84 }) {
                        Check(PostMessage(hwnd, 0x100, key, 1) && PostMessage(hwnd, 0x101, key, unchecked((int)0xc0000001)), "window input");
                        pump();
                        Check(root.IsKeyboardFocused && VisibleEditors(root) == 0, "idle after typing");
                    }
                    Check(received >= 10, "window received idle keys");
                    Console.WriteLine("PASS idle HWND key messages, no visible editor or focus change");
                    var surface = (Grid)w.FindName("OrbitSurface");
                    var search = (TextBox)w.FindName("StationSearch");
                    foreach (var target in new FrameworkElement[] { root, surface, box, (Button)w.FindName("ModeToggle") }) {
                        target.Focus();
                        pump();
                        Check(target.IsKeyboardFocused && !InputMethod.GetIsInputMethodEnabled(target), "IME off " + target.Name);
                    }
                    ((Grid)w.FindName("Station")).Visibility = Visibility.Visible;
                    ((Border)w.FindName("ModePicker")).Visibility = Visibility.Visible;
                    search.Focus();
                    pump();
                    Check(search.IsKeyboardFocused && InputMethod.GetIsInputMethodEnabled(search) &&
                        !pads.AllowsOverlay(search), "IME search and Tab isolation");
                    search.Text = "简体與繁體 / Test";
                    root.Focus();
                    pump();
                    Check(search.Text == "简体與繁體 / Test" && root.IsKeyboardFocused &&
                        !InputMethod.GetIsInputMethodEnabled(root), "IME restore and text preservation");
                    ((Border)w.FindName("ModePicker")).Visibility = Visibility.Collapsed;
                    ((Grid)w.FindName("Station")).Visibility = Visibility.Collapsed;
                    Console.WriteLine("PASS idle focus, IME scope, editable search and return");
                    for (int i = 1; i <= 20; i++) {
                        box.Focus();
                        box.IsDropDownOpen = true;
                        pump();
                        box.SelectedIndex = i % 3;
                        box.IsDropDownOpen = false;
                        pump();
                        Console.WriteLine("mode={0} active={1} focus={2} within={3}", box.SelectedIndex, w.IsActive, Keyboard.FocusedElement, w.IsKeyboardFocusWithin);
                        Check(root.IsKeyboardFocused && !InputMethod.GetIsInputMethodEnabled(root), "keyboard target after dropdown");
                    }
                } finally { w.Close(); }
            }
        }

        static void Check(bool result, string name)
        {
            if (!result) throw new InvalidOperationException("Input check failed: " + name);
        }

        static void KeyboardEvents(string settings, string frames)
        {
            // Raise real WPF routed events in a private, invisible presentation source.
            // No keyboard injection or desktop focus changes are needed.
            Window window;
            using (var xaml = typeof(InputTest).Assembly.GetManifestResourceStream("Main.xaml"))
                window = (Window)XamlReader.Load(xaml);
            using (var source = new HwndSource(new HwndSourceParameters("Input test") { WindowStyle = 0 }))
            using (var pads = new Gamepads(window, settings))
            using (var output = new StreamWriter(frames, true, new UTF8Encoding(false))) {
                var json = new JavaScriptSerializer();
                Action<Key, bool> key = (code, down) => window.RaiseEvent(
                    new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, code) {
                        RoutedEvent = down ? Keyboard.PreviewKeyDownEvent : Keyboard.PreviewKeyUpEvent
                    });
                Action<bool, bool> check = (first, second) => {
                    string line = json.Serialize(pads.Frame("step"));
                    output.WriteLine(line);
                    var frame = json.Deserialize<Packet>(line);
                    Check(frame.gamepad1.a == first && frame.gamepad2.a == second, "WPF assignment");
                    Check(frame.gamepad1.left_stick_y == (first ? 1 : 0), "WPF simultaneous keys");
                };
                key(Key.W, true);
                key(Key.J, true);
                check(true, false);
                key(Key.LeftCtrl, true);
                key(Key.LeftShift, true);
                key(Key.F, true);
                key(Key.F, true);
                check(false, false);
                foreach (var k in new[] { Key.LeftCtrl, Key.LeftShift, Key.F, Key.J, Key.W }) key(k, false);
                key(Key.J, true);
                check(false, true);
                key(Key.J, false);
                check(false, false);
                var selector = (ComboBox)window.FindName("InputModes");
                selector.SelectedIndex = (int)InputMode.OneControllerKeyboard;
                key(Key.LeftCtrl, true);
                key(Key.LeftShift, true);
                key(Key.F, true);
                foreach (var k in new[] { Key.F, Key.LeftShift, Key.LeftCtrl }) key(k, false);
                key(Key.J, true);
                check(false, true);
                key(Key.J, false);
                check(false, false);
                selector.SelectedIndex = (int)InputMode.TwoControllers;
                key(Key.J, true);
                check(false, false);
                key(Key.J, false);
                selector.SelectedIndex = (int)InputMode.KeyboardOnly;
                key(Key.J, true);
                key(Key.W, true);
                check(true, false);
                pads.Clear();
                check(false, false);
            }
            window.Close();
            Console.WriteLine("PASS WPF keyboard events, shortcut, mode selector and release");
        }

        sealed class Packet
        {
            public PadState gamepad1 { get; set; }
            public PadState gamepad2 { get; set; }
        }

        // Filter by virtual instance ID to keep this test independent of any real controllers.
        static void NativeRouting(InputSettings settings, string path)
        {
            var router = new InputRouter(settings);
            router.ChangeMode(InputMode.TwoControllers);
            var json = new JavaScriptSerializer();
            using (var writer = new StreamWriter(path, true, new UTF8Encoding(false)))
            using (var backend = new SdlBackend())
            using (var a = new SdlTest.VirtualPad("Studio A"))
            using (var b = new SdlTest.VirtualPad("Studio B")) {
                Action step = () => {
                    var poll = backend.Poll();
                    poll.Devices.RemoveAll(s => s.Id != a.Id && s.Id != b.Id);
                    router.Poll(poll);
                    writer.WriteLine(json.Serialize(router.Frame("step")));
                };
                step();
                a.Button(6, true);
                b.Button(6, true);
                step();
                a.Button(0, true);
                b.Button(1, true);
                step();
                Check(router.View.Source1 == "手柄 A" && router.View.Source2 == "手柄 B", "dual assignment");
                Check(!router.View.One.start && !router.View.One.a && !router.View.Two.b, "chords consumed");
                a.Button(6, false);
                b.Button(1, false);
                step();
                Check(!router.View.One.a && !router.View.Two.start, "partial release");
                a.Button(0, false);
                b.Button(6, false);
                step();
                a.Axis(0, 13500);
                b.Axis(3, -8192);
                b.Axis(4, 0);
                a.Button(0, true);
                b.Button(1, true);
                step();
                Check(router.View.One.a && !router.View.One.b && router.View.Two.b &&
                    Math.Abs(router.View.One.left_stick_x - 13500 / 32767.0) < 0.00001 &&
                    router.View.Two.right_stick_y == -0.25 &&
                    Math.Abs(router.View.Two.left_trigger - 0.5) < 0.0001, "independent analog and buttons");
                a.Dispose();
                step();
                Check(router.View.Source1 == "未分配" && !router.View.One.a && router.View.Two.b,
                    "unplug only releases one slot");
                b.Dispose();
                step();
                Check(router.View.Count == 0 && !router.View.Two.b, "all disconnected");
            }
            Console.WriteLine("PASS native SDL3 -> input router -> JSON frames");
        }
    }
}
