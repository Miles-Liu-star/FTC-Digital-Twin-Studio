using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace Studio
{
    // One UI-thread owner for the keyboard, native device polling, monitor, and both FTC outputs.
    internal sealed class Gamepads : IDisposable
    {
        readonly InputSettings settings;
        readonly InputRouter router;
        readonly IControllerBackend backend;
        readonly InputMonitor monitor;
        readonly DispatcherTimer timer = new DispatcherTimer(DispatcherPriority.Input);
        readonly ComboBox modes, inputs;
        bool inactive, shortcutDown;

        public Gamepads(Window window, string path)
        {
            settings = InputSettings.Load(path);
            router = new InputRouter(settings);
            backend = new SdlBackend();
            modes = (ComboBox)window.FindName("Modes");
            inputs = (ComboBox)window.FindName("InputModes");
            monitor = new InputMonitor(window, ChangeMode);
            window.PreviewKeyDown += KeyPressed;
            window.PreviewKeyUp += KeyReleased;
            window.Deactivated += delegate { inactive = true; FocusChanged(); };
            window.Activated += delegate { inactive = false; FocusChanged(); };
            modes.DropDownOpened += delegate { FocusChanged(); };
            modes.DropDownClosed += delegate { FocusChanged(); };
            inputs.DropDownOpened += delegate { FocusChanged(); };
            inputs.DropDownClosed += delegate {
                if (inputs.IsKeyboardFocusWithin) Keyboard.ClearFocus();
                FocusChanged();
            };
            timer.Interval = TimeSpan.FromMilliseconds(16);
            timer.Tick += delegate { Refresh(); };
            window.Loaded += delegate { Refresh(); timer.Start(); };
            monitor.Render(router.View);
        }

        void FocusChanged()
        {
            router.Suspend(inactive || modes.IsDropDownOpen || inputs.IsDropDownOpen);
            monitor.Render(router.View);
        }

        void ChangeMode(InputMode mode)
        {
            router.ChangeMode(mode);
            monitor.Render(router.View);
        }

        static Key ActualKey(KeyEventArgs args) { return args.Key == Key.System ? args.SystemKey : args.Key; }

        void KeyPressed(object sender, KeyEventArgs args)
        {
            var key = ActualKey(args);
            if (router.Mode != InputMode.TwoControllers && key == settings.Shortcut.Key &&
                Keyboard.Modifiers == settings.Shortcut.Modifiers) {
                if (!shortcutDown && !args.IsRepeat) router.SwitchKeyboard();
                shortcutDown = true;
                args.Handled = true;
                monitor.Render(router.View);
                return;
            }
            if (router.Mode == InputMode.TwoControllers || modes.IsDropDownOpen || inputs.IsDropDownOpen) return;
            if (!args.IsRepeat) router.KeyDown(key);
            if (settings.Keys.ContainsKey(key)) args.Handled = true;
        }

        void KeyReleased(object sender, KeyEventArgs args)
        {
            var key = ActualKey(args);
            if (key == settings.Shortcut.Key) shortcutDown = false;
            router.KeyUp(key);
            if (router.Mode != InputMode.TwoControllers && settings.Keys.ContainsKey(key) &&
                !modes.IsDropDownOpen && !inputs.IsDropDownOpen) args.Handled = true;
        }

        // Windows reserves F12 for debuggers. Outside the window sample just the configured
        // shortcut, never gameplay keys. Foreground input uses simultaneous WPF key events.
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
        static bool Down(Key key) { return GetAsyncKeyState(KeyInterop.VirtualKeyFromKey(key)) < 0; }

        void BackgroundShortcut()
        {
            var key = settings.Shortcut;
            bool held = Down(key.Key);
            if (held && !shortcutDown) {
                var mods = ModifierKeys.None;
                if (Down(Key.LeftCtrl) || Down(Key.RightCtrl)) mods |= ModifierKeys.Control;
                if (Down(Key.LeftShift) || Down(Key.RightShift)) mods |= ModifierKeys.Shift;
                if (Down(Key.LeftAlt) || Down(Key.RightAlt)) mods |= ModifierKeys.Alt;
                if (Down(Key.LWin) || Down(Key.RWin)) mods |= ModifierKeys.Windows;
                if (mods == key.Modifiers) router.SwitchKeyboard();
            }
            shortcutDown = held;
        }

        void Refresh()
        {
            if (inactive && router.Mode != InputMode.TwoControllers) BackgroundShortcut();
            ControllerPoll poll;
            try { poll = backend.Poll(); }
            catch (Exception error) { poll = new ControllerPoll { Status = "手柄读取失败 · " + error.Message }; }
            router.Poll(poll);
            monitor.Render(router.View);
        }

        public object Frame(string command)
        {
            Refresh();
            return router.Frame(command);
        }

        public void Clear()
        {
            router.Clear();
            monitor.Render(router.View);
        }

        public void Dispose()
        {
            timer.Stop();
            backend.Dispose();
        }
    }
}
