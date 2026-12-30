using System;
using System.IO;
using System.Windows.Controls.Primitives;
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
        readonly TextBox search;
        readonly Border modePicker;
        readonly Grid configuration, models;
        readonly StackPanel editor;
        readonly Action<string> reportError;
        string lastError;
        bool inactive, composing;
        readonly string configPath;
        DateTime loadedAt;
        readonly bool diagnostics = Environment.GetEnvironmentVariable("FTC_INPUT_TRACE") == "1";

        void Trace(string stage)
        {
            if (!diagnostics) return;
            var line = String.Format("Input {0} mode={1} active={2} focus={3} composing={4}",
                stage, router.Mode, !inactive, Keyboard.FocusedElement == null ? "none" :
                Keyboard.FocusedElement.GetType().Name, composing);
            System.Diagnostics.Debugger.Log(0, "Input", line + Environment.NewLine);
            Console.Error.WriteLine(line);
        }

        public bool Available { get { return router != null; } }

        public Gamepads(Window window, string path, Action<string> reportError = null)
        {
            // IsInputMethodEnabled is not inherited in WPF. Set it on the actual
            // focus target before WPF attaches the IME, even if input.json fails.
            window.PreviewGotKeyboardFocus += delegate(object sender, KeyboardFocusChangedEventArgs e) {
                var target = e.NewFocus as DependencyObject;
                bool editing = Editable(e.NewFocus);
                if (target != null) InputMethod.SetIsInputMethodEnabled(target, editing);
                if (editing && router != null) router.ClearKeyboard();
            };
            this.reportError = reportError;
            inputs = (ComboBox)window.FindName("InputModes");
            configPath = Path.GetFullPath(path);
            loadedAt = File.GetLastWriteTimeUtc(configPath);
            try { settings = InputSettings.Load(path); }
            catch (InvalidDataException error) {
                // Never substitute another keyboard layout for the user's configuration.
                inputs.Items.Clear();
                inputs.SelectedIndex = inputs.Items.Add(new ComboBoxItem { Content = Ui.Pick("未加载", "Unavailable") });
                inputs.IsEnabled = false;
                ((TextBlock)window.FindName("InputHint")).Text = Ui.Pick("输入已禁用 · 修正配置后重新打开 Studio", "Input disabled · Fix settings and restart Studio");
                ((TextBlock)window.FindName("InputStatus")).Text = error.Message;
                foreach (string name in new[] { "Gamepad1", "Gamepad2" })
                    ((Control)window.FindName(name)).Visibility = Visibility.Collapsed;
                Report(error.Message);
                return;
            }
            router = new InputRouter(settings);
            backend = new SdlBackend();
            modes = (ComboBox)window.FindName("Modes");
            search = (TextBox)window.FindName("StationSearch");
            modePicker = (Border)window.FindName("ModePicker");
            configuration = (Grid)window.FindName("ConfigureHost");
            models = (Grid)window.FindName("ModelsHost");
            editor = (StackPanel)window.FindName("EditorTools");
            editor.IsVisibleChanged += delegate { FocusChanged(); };
            models.IsVisibleChanged += delegate { FocusChanged(); };
            configuration.IsVisibleChanged += delegate { FocusChanged(); };
            monitor = new InputMonitor(window, ChangeMode);
            TextCompositionManager.AddPreviewTextInputStartHandler(search, delegate { composing = true; Trace("composition-start"); });
            TextCompositionManager.AddPreviewTextInputUpdateHandler(search, delegate { Trace("composition-update"); });
            search.PreviewTextInput += delegate { composing = false; Trace("composition-end"); };
            search.LostKeyboardFocus += delegate { composing = false; };
            Trace("attached");
            window.PreviewKeyDown += KeyPressed;
            window.PreviewKeyUp += KeyReleased;
            window.Deactivated += delegate { inactive = true; FocusChanged(); };
            window.Activated += delegate {
                inactive = false;
                if (!window.IsKeyboardFocusWithin && !configuration.IsVisible && !models.IsVisible && !modePicker.IsVisible)
                    Keyboard.Focus((IInputElement)window.Content);
                FocusChanged();
            };
            modes.DropDownOpened += delegate { FocusChanged(); };
            modes.DropDownClosed += delegate { RestoreTarget(window, modes); };
            inputs.DropDownOpened += delegate { FocusChanged(); };
            inputs.DropDownClosed += delegate { RestoreTarget(window, inputs); };
            timer.Interval = TimeSpan.FromMilliseconds(16);
            timer.Tick += delegate { Refresh(); };
            window.Loaded += delegate { Refresh(); timer.Start(); };
            monitor.Render(router.View);
        }

        void RestoreTarget(Window window, ComboBox selector)
        {
            if (window.IsActive && (selector.IsKeyboardFocusWithin || Keyboard.FocusedElement == null))
                Keyboard.Focus((IInputElement)window.Content);
            FocusChanged();
        }

        internal static bool Editable(IInputElement target)
        {
            var box = target as TextBoxBase;
            return (box != null && !box.IsReadOnly) || target is PasswordBox ||
                   (target is ComboBox && ((ComboBox)target).IsEditable);
        }

        void FocusChanged()
        {
            Trace("focus");
            router.Suspend(inactive || editor.IsVisible || configuration.IsVisible || models.IsVisible || modes.IsDropDownOpen || inputs.IsDropDownOpen);
            monitor.Render(router.View);
        }

        internal void RefreshLabels()
        {
            if (!Available) return;
            router.RefreshLabels();
            monitor.Render(router.View);
        }

        void ChangeMode(InputMode mode)
        {
            Trace("mode-before");
            router.ChangeMode(mode);
            Trace("mode-after");
            monitor.Render(router.View);
        }

        static Key ActualKey(KeyEventArgs args) { return args.Key == Key.System ? args.SystemKey : args.Key; }

        internal bool AllowsOverlay(IInputElement target)
        {
            if (inactive || composing || Editable(target) || Editable(Keyboard.FocusedElement)) return false;
            return !Available || (!configuration.IsVisible && !models.IsVisible && !modes.IsDropDownOpen && !inputs.IsDropDownOpen &&
                !modePicker.IsKeyboardFocusWithin && !settings.Keys.ContainsKey(Key.Tab) && settings.Shortcut.Key != Key.Tab);
        }

        bool PassThrough(KeyEventArgs args)
        {
            return inactive || editor.IsVisible || models.Visibility == Visibility.Visible || configuration.Visibility == Visibility.Visible || modes.IsDropDownOpen || inputs.IsDropDownOpen ||
                router.Mode == InputMode.TwoControllers || composing || modePicker.IsKeyboardFocusWithin ||
                Editable(args.KeyboardDevice.FocusedElement) || Editable(args.OriginalSource as IInputElement) ||
                args.Key == Key.ImeProcessed || args.Key == Key.DeadCharProcessed;
        }

        void KeyPressed(object sender, KeyEventArgs args)
        {
            if (PassThrough(args)) { Trace("down-pass"); return; }
            var key = ActualKey(args);
            if (!args.IsRepeat) {
                ReloadKeyboard();
                router.KeyDown(key, Keyboard.Modifiers);
            }
            if (settings.Keys.ContainsKey(key) || router.ShortcutHeld(key)) args.Handled = true;
            Trace(args.Handled ? "down-mapped" : "down-pass");
            monitor.Render(router.View);
        }

        void KeyReleased(object sender, KeyEventArgs args)
        {
            if (PassThrough(args)) return;
            var key = ActualKey(args);
            if (settings.Keys.ContainsKey(key) || router.ShortcutHeld(key)) args.Handled = true;
            router.KeyUp(key);
            Trace(args.Handled ? "up-mapped" : "up-pass");
        }

        void ReloadKeyboard()
        {
            var stamp = File.GetLastWriteTimeUtc(configPath);
            if (stamp == loadedAt) return;
            try {
                var next = InputSettings.Load(configPath);
                settings.Keys.Clear();
                foreach (var pair in next.Keys) settings.Keys.Add(pair.Key, pair.Value);
                settings.Shortcut = next.Shortcut;
                settings.assignment.keyboardSwitch = next.assignment.keyboardSwitch;
                settings.Legend = next.Legend;
                loadedAt = stamp;
                router.ClearKeyboard();
                Trace("mapping-updated");
            } catch (InvalidDataException error) { Report(error.Message); }
        }

        void Report(string message)
        {
            if (message == lastError) return;
            lastError = message;
            if (!String.IsNullOrEmpty(message) && reportError != null) reportError(message);
        }

        object Refresh(string command = null)
        {
            string status;
            object frame = null;
            try {
                var poll = backend.Poll();
                router.Poll(poll);
                status = poll.Status;
                if (command != null) frame = router.Frame(command);
            } catch (Exception error) {
                status = Ui.Pick("输入读取或路由失败 · ", "Input read or routing failed · ") + error.Message;
                // Discard partially routed samples and require fresh presses after recovery.
                router.Poll(new ControllerPoll { Status = status });
                router.Clear();
            }
            monitor.Render(router.View);
            Report(status);
            return frame;
        }

        // Published InputView is immutable. Native polling stays on the SDL owner thread.
        internal object StepFrame() { return router.Frame("step"); }

        public object Frame(string command)
        {
            var frame = Available ? Refresh(command) : null;
            return frame ?? new { cmd = command, gamepad1 = new PadState(), gamepad2 = new PadState() };
        }

        public void Clear()
        {
            if (!Available) return;
            router.Clear();
            monitor.Render(router.View);
        }

        public void Dispose()
        {
            if (Available) Trace("detached");
            timer.Stop();
            if (backend != null) backend.Dispose();
        }
    }
}
