using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Studio
{
    // Navigation only changes the view. Both workspaces use the same Studio session.
    internal sealed class DriverStation
    {
        readonly Window window;
        readonly Button navigation, diagnostics;
        readonly Button init, start, stop, reset;

        readonly TextBlock connection, runtime, currentName, currentKind, initialization, hardware;
        readonly ListBox choices;
        readonly TextBox search;
        readonly TextBox telemetry;
        readonly TextBlock updated, noData;
        readonly TextBox errors;
        readonly TextBlock errorCount;
        readonly List<string> history = new List<string>();
        readonly HashSet<string> deviceIssues = new HashSet<string>();
        long publication;
        readonly ComboBox modes;
        readonly Border picker, runtimeBand;
        readonly Button autoButton, teleButton, confirm, cancel;
        readonly GradientStop connectionColor;
        string pickerKind;
        string lifecycle;
        bool showingStation, showingDiagnostics, driving = true, details = true;
        readonly Brush workspaceBrush;

        T Get<T>(string name) { return (T)window.FindName(name); }

        public DriverStation(Window window, Action initialize, Action run, Action halt, Action resetRobot)
        {
            this.window = window;
            workspaceBrush = Get<DockPanel>("Workspace").Background;
            connectionColor = Get<GradientStop>("ConnectionColor");
            runtimeBand = Get<Border>("RuntimeBand");
            picker = Get<Border>("ModePicker");
            autoButton = Get<Button>("SelectAutonomous");
            teleButton = Get<Button>("SelectTeleOp");
            confirm = Get<Button>("ConfirmMode");
            cancel = Get<Button>("CancelInit");
            cancel.Click += delegate { halt(); };
            init = Get<Button>("StationInit");
            start = Get<Button>("StationStart");
            stop = Get<Button>("StationStop");
            reset = Get<Button>("StationReset");
            init.Click += delegate { initialize(); };
            start.Click += delegate { run(); };
            stop.Click += delegate { halt(); };
            reset.Click += delegate { resetRobot(); };
            navigation = Get<Button>("OpenStation");
            diagnostics = Get<Button>("Diagnostics");
            connection = Get<TextBlock>("StationConnection");
            runtime = Get<TextBlock>("StationRuntime");
            currentName = Get<TextBlock>("StationMode");
            currentKind = Get<TextBlock>("StationKind");
            initialization = Get<TextBlock>("StationInitState");
            hardware = Get<TextBlock>("StationHardware");
            modes = Get<ComboBox>("Modes");
            choices = Get<ListBox>("StationModes");
            search = Get<TextBox>("StationSearch");
            telemetry = Get<TextBox>("StationTelemetry");
            updated = Get<TextBlock>("StationUpdated");
            noData = Get<TextBlock>("StationNoData");
            errors = Get<TextBox>("StationErrors");
            errorCount = Get<TextBlock>("ErrorCount");
            Get<Button>("ToggleErrors").IsEnabled = false;
            Get<Button>("ToggleErrors").Click += delegate { ShowErrors(errors.Visibility != Visibility.Visible); };
            ClearTelemetry();
            autoButton.Click += delegate { OpenPicker("Autonomous"); };
            teleButton.Click += delegate { OpenPicker("TeleOp"); };
            Get<Button>("ClosePicker").Click += delegate { ClosePicker(); };
            picker.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e) {
                if (e.OriginalSource == picker) { ClosePicker(); e.Handled = true; }
            };
            confirm.Click += delegate { CommitChoice(); };
            picker.PreviewKeyDown += delegate(object sender, KeyEventArgs e) {
                if (e.Key == Key.Escape) { ClosePicker(); e.Handled = true; }
                if (e.Key == Key.Down && search.IsKeyboardFocused && choices.Items.Count > 0) {
                    if (choices.SelectedIndex < 0) choices.SelectedIndex = 0;
                    choices.ScrollIntoView(choices.SelectedItem);
                    choices.Focus();
                    e.Handled = true;
                }
                if (e.Key == Key.Enter && (choices.IsKeyboardFocusWithin || search.IsKeyboardFocused)) {
                    if (choices.Items.Count == 1) choices.SelectedIndex = 0;
                    CommitChoice();
                    e.Handled = true;
                }
            };
            search.TextChanged += delegate { Filter(); };
            choices.SelectionChanged += delegate { confirm.IsEnabled = choices.SelectedItem != null; };
            choices.PreviewMouseLeftButtonUp += delegate(object sender, MouseButtonEventArgs e) {
                var row = ItemsControl.ContainerFromElement(choices, e.OriginalSource as DependencyObject) as ListBoxItem;
                if (row != null && row.IsSelected) CommitChoice();
            };
            modes.SelectionChanged += delegate {
                ClearTelemetry();
                UpdateCurrent();
            };
            navigation.Click += delegate { ToggleOverlay(); };
            Get<Button>("CloseStation").Click += delegate { ToggleOverlay(); };
            Get<Button>("ModeToggle").Click += delegate {
                driving = !driving;
                showingStation = true;
                showingDiagnostics = false;
                Navigate();
            };
            Get<Button>("PadDetails").Click += delegate { details = !details; Navigate(); };
            diagnostics.Click += delegate {
                showingDiagnostics = !showingDiagnostics;
                if (showingDiagnostics) {
                    restoreOverlay = showingStation;
                    showingStation = false;
                } else showingStation = restoreOverlay;
                Navigate();
            };
            Navigate();
        }

        bool restoreOverlay;

        internal void ToggleOverlay()
        {
            showingDiagnostics = false;
            showingStation = !showingStation;
            Navigate();
        }

        void ShowErrors(bool expanded)
        {
            errors.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
            errorCount.Text = history.Count + Ui.Pick(" 条记录   ", " entries   ") + (expanded ? Ui.Pick("收起  ▾", "Collapse  ▾") : Ui.Pick("展开  ▴", "Expand  ▴"));
        }

        public void Report(string category, string message)
        {
            string title;
            switch (category) {
                case "HARDWARE_REGISTRATION": title = "Hardware Registration Error"; break;
                case "HARDWARE_EXECUTION": title = "Hardware Execution Error"; break;
                case "OPMODE_EXECUTION": title = "OpMode Execution Error"; break;
                case "TELEMETRY": title = "Telemetry Error"; break;
                case "INPUT": title = "Input Error"; break;
                default: title = "Runtime Initialization Error"; break;
            }
            string context = category == "INPUT" || modes.SelectedItem == null ? "" : "   ·   " + ((Mode)modes.SelectedItem).name;
            history.Insert(0, DateTime.Now.ToString("HH:mm:ss.fff") + "   " + title + context + Environment.NewLine + message);
            if (history.Count > 50) history.RemoveAt(history.Count - 1);
            errors.Text = String.Join(Environment.NewLine + Environment.NewLine, history);
            errors.ScrollToHome();
            errorCount.Foreground = Brushes.LightSalmon;
            Get<Button>("ToggleErrors").IsEnabled = true;
            ShowErrors(true);
        }

        // User code may catch a failed lookup. Surface it once per registry.
        public void CheckDevices(Reply reply, bool fresh)
        {
            if (fresh) deviceIssues.Clear();
            if (reply.diagnostics == null || reply.diagnostics.devices == null) return;
            foreach (var row in reply.diagnostics.devices) {
                if (row.status != "ERROR" && row.status != "NOT_CONFIGURED") continue;
                string issue = row.name + " · " + row.status + " · " + row.reason;
                if (deviceIssues.Add(issue)) Report("HARDWARE_REGISTRATION", issue);
            }
        }

        public void ClearTelemetry()
        {
            publication = 0;
            telemetry.Clear();
            updated.Text = "";
            noData.Text = Ui.Pick("等待 Java 程序发布遥测", "Waiting for Java telemetry");
        }

        // A display refresh is not a publication. Use the sequence from the same
        // SDK snapshot as the lines, including repeated text and empty updates.
        public void Telemetry(Reply reply)
        {
            var d = reply.diagnostics;
            if (d == null || !d.telemetrySequence.HasValue || d.telemetrySequence == publication) return;
            if (d.telemetrySequence == 0) { ClearTelemetry(); return; }
            publication = d.telemetrySequence.Value;
            updated.Text = "#" + publication +
                (d.telemetryTime.HasValue ? "  ·  " + d.telemetryTime.Value.ToString("F3") + " s" : "") +
                Ui.Pick("  ·  更新 ", "  ·  updated ") + DateTime.Now.ToString("HH:mm:ss.fff");
            var lines = String.Join(Environment.NewLine, reply.telemetry ?? new string[0]);
            noData.Text = lines.Length == 0 ? Ui.Pick("本次发布没有内容", "Empty publication") : "";
            if (telemetry.Text == lines) return;
            var offset = telemetry.VerticalOffset;
            telemetry.Text = lines;
            telemetry.ScrollToVerticalOffset(offset);
        }

        void ClosePicker()
        {
            if (picker.IsKeyboardFocusWithin && window.IsActive) Keyboard.Focus((IInputElement)window.Content);
            Get<Button>("ModeToggle").IsEnabled = true;
            picker.Visibility = Visibility.Collapsed;
        }

        public void Commands(bool canInit, bool canStart, bool canStop, bool canReset)
        {
            init.IsEnabled = canInit;
            start.IsEnabled = canStart;
            cancel.IsEnabled = stop.IsEnabled = canStop;
            reset.IsEnabled = canReset;
        }

        public void ResetFilter()
        {
            ClosePicker();
            choices.ItemsSource = null;
            UpdateCurrent();
        }

        // The monitor's selection is also the exact Mode used by StudioWindow for INIT.
        void UpdateCurrent()
        {
            var current = modes.SelectedItem as Mode;
            currentName.Text = current == null ? "Select Op Mode" : current.name;
            currentKind.Text = current == null ? "← Autonomous   |   TeleOp →" :
                current.kind + (current.supported == false ? Ui.Pick("  ·  暂不支持", "  ·  unsupported") : "");
            currentName.ToolTip = current == null ? null : current.className +
                (current.supported == false ? Environment.NewLine + current.reason : "");
        }

        void OpenPicker(string kind)
        {
            if (!modes.IsEnabled || picker.Visibility == Visibility.Visible) return;
            pickerKind = kind;
            Get<TextBlock>("PickerTitle").Text = kind == "Autonomous" ? "Select Auto" : "Select TeleOp";
            Get<Button>("ModeToggle").IsEnabled = false;
            picker.Visibility = Visibility.Visible;
            if (search.Text.Length == 0) Filter();
            else search.Clear();
            search.Focus();
        }

        void CommitChoice()
        {
            var choice = choices.SelectedItem as Mode;
            if (picker.Visibility != Visibility.Visible || !modes.IsEnabled ||
                choice == null || choice.kind != pickerKind || !modes.Items.Contains(choice)) return;
            modes.SelectedItem = choice;
            ClosePicker();
        }

        void Filter()
        {
            string query = search.Text.Trim();
            var entries = modes.Items.Cast<Mode>().Where(m => m.kind == pickerKind).ToArray();
            var results = entries.Where(m =>
                m.name.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 ||
                m.className.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0).ToArray();
            choices.ItemsSource = results;
            var current = modes.SelectedItem as Mode;
            choices.SelectedItem = results.Contains(current) ? current : null;
            confirm.IsEnabled = choices.SelectedItem != null;
            if (results.Length > 0) choices.ScrollIntoView(choices.SelectedItem ?? results[0]);
            Get<TextBlock>("StationCount").Text = results.Length + " / " + entries.Length;
            Get<TextBlock>("SearchHint").Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            Get<TextBlock>("EmptyModes").Visibility = results.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            Get<TextBlock>("EmptyModes").Text = entries.Length == 0 ? Ui.Pick("此项目没有 ", "No ") + pickerKind + Ui.Pick(" 程序", " program") : Ui.Pick("没有匹配的 OpMode", "No matching OpMode");
        }

        public void Observe(RuntimeDiagnostics data)
        {
            lifecycle = data == null ? null : data.lifecycle;
            Get<TextBlock>("StationTime").Text = data == null ? "—" : data.duration.ToString("F2") + " s";
        }

        public void Status(bool connected, string state, string pending, bool stopping,
                           bool paused, bool linear)
        {
            bool connecting = pending == "list";
            autoButton.IsEnabled = teleButton.IsEnabled = modes.IsEnabled;
            if (!modes.IsEnabled) ClosePicker();
            bool waiting = state == "INIT" && !stopping;
            bool running = state == "RUNNING" || stopping || pending == "init";
            init.Visibility = !waiting && !running ? Visibility.Visible : Visibility.Collapsed;
            start.Visibility = Get<StackPanel>("CancelGroup").Visibility = waiting ? Visibility.Visible : Visibility.Collapsed;
            stop.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
            connection.Text = connecting ? "Connecting…" : connected ? "Robot Connected" : "Robot Disconnected";
            connectionColor.Color = connecting ? Colors.DimGray : connected ? Color.FromRgb(0, 151, 42) : Colors.Firebrick;
            runtime.Text = connecting ? Ui.Pick("连接中", "Connecting") : !connected ? Ui.Pick("不可用", "Unavailable") : pending == "reset" ? Ui.Pick("重置中", "Resetting") : stopping ? Ui.Pick("停止中", "Stopping") :
                pending == "select" ? Ui.Pick("选择中", "Selecting") : pending == "init" ? Ui.Pick("初始化中", "Initializing") :
                pending == "start" ? Ui.Pick("启动中", "Starting") : paused ? Ui.Pick("RUNNING · 已暂停", "RUNNING · Paused") : state;
            runtimeBand.Background = state == "ERROR" ? Brushes.Firebrick : paused ? Brushes.DarkGoldenrod :
                state == "RUNNING" ? Brushes.ForestGreen : state == "INIT" ? Brushes.SteelBlue : Brushes.Maroon;
            initialization.Text = connecting || !connected ? "—" : pending == "init" ? Ui.Pick("编译与初始化中", "Compiling and initializing") :
                state == "INIT" ? (lifecycle == "WAITING_FOR_START" ? Ui.Pick("等待 START", "Waiting for START") : linear ? Ui.Pick("SDK 已调度", "SDK scheduled") : Ui.Pick("已初始化", "Initialized")) :
                state == "RUNNING" ? Ui.Pick("已启动", "Started") : state == "ERROR" ? Ui.Pick("需要重新初始化", "Reinitialize") :
                state == "STOPPED" ? Ui.Pick("已结束", "Finished") : Ui.Pick("未初始化", "Not initialized");
            var thread = Get<TextBlock>("ThreadState").Text;
            Get<TextBlock>("StationThread").Text = thread == "NOT_APPLICABLE" ? "—" :
                thread == "IDLE" ? Ui.Pick("等待下一帧", "Waiting for next frame") : thread;
            if (publication == 0) noData.Text = connecting ? Ui.Pick("正在读取 TeamCode…", "Reading TeamCode…") : !connected ? Ui.Pick("Java Runtime 未连接", "Java runtime disconnected") :
                pending == "init" ? Ui.Pick("正在编译并初始化…", "Compiling and initializing…") :
                state == "ERROR" || state == "STOPPED" ? Ui.Pick("本次运行没有遥测", "No telemetry for this run") : Ui.Pick("等待 Java 程序发布遥测", "Waiting for Java telemetry");
            hardware.Text = connecting || !connected || pending == "init" ? "—" : Get<TextBlock>("RegistryState").Text;
            hardware.Foreground = Get<TextBlock>("RegistryState").Foreground == Brushes.Firebrick ? Brushes.LightSalmon : Brushes.White;
        }

        internal void RefreshLabels()
        {
            Navigate();
            UpdateCurrent();
            if (history.Count > 0) ShowErrors(errors.Visibility == Visibility.Visible);
        }

        void Navigate()
        {
            bool visible = showingStation;
            var panel = Get<Grid>("Station");

            if (!visible || !driving) ClosePicker();
            if (!visible && panel.IsKeyboardFocusWithin && window.IsActive)
                Keyboard.Focus((IInputElement)window.Content);
            var main = Get<DockPanel>("MainSurface");
            if (visible && panel.Visibility != Visibility.Visible) {
                if (window.IsActive && main.IsKeyboardFocusWithin) Keyboard.Focus((IInputElement)window.Content);
                if (Mouse.Captured == Get<Grid>("OrbitSurface")) Mouse.Capture(null);
                panel.BeginAnimation(UIElement.OpacityProperty,
                    new System.Windows.Media.Animation.DoubleAnimation(.95, 1, TimeSpan.FromMilliseconds(120)));
            }
            panel.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            main.IsHitTestVisible = !visible;
            KeyboardNavigation.SetTabNavigation(main, visible ? KeyboardNavigationMode.None : KeyboardNavigationMode.Continue);
            Get<DockPanel>("Workspace").Background = visible ? Brushes.Black : workspaceBrush;
            Get<DockPanel>("FieldTools").Opacity = Get<StackPanel>("PosePanel").Opacity =
                Get<TextBlock>("WorkspaceNotice").Opacity = visible ? 0 : 1;
            Get<Border>("MonitorBar").Opacity = Get<Border>("ModeBarHost").Opacity =
                visible ? 0 : 1;
            var toggle = Get<Button>("ModeToggle");
            toggle.Content = driving ? "Driver Station" : "Output Monitor";
            toggle.ToolTip = driving ? Ui.Pick("切换到 Output Monitor", "Switch to Output Monitor") : Ui.Pick("切换到 Driver Station", "Switch to Driver Station");
            navigation.Content = driving ? Ui.Pick("Tab  显示驾驶站", "Tab  Show station") : Ui.Pick("Tab  显示监视器", "Tab  Show monitor");
            Get<Grid>("DriverBody").Visibility = visible && driving ? Visibility.Visible : Visibility.Collapsed;
            Get<Grid>("Monitor").Visibility = visible && !driving ? Visibility.Visible : Visibility.Collapsed;
            Get<Border>("DiagnosticPanel").Visibility = showingDiagnostics ? Visibility.Visible : Visibility.Collapsed;
            Get<Border>("HardwarePanel").Visibility = showingDiagnostics ? Visibility.Collapsed : Visibility.Visible;
            Get<Border>("InputPanel").Visibility = showingDiagnostics && !visible ? Visibility.Collapsed : Visibility.Visible;
            Get<StackPanel>("PadBody").Visibility = details ? Visibility.Visible : Visibility.Collapsed;
            Get<Button>("PadDetails").Content = details ? Ui.Pick("收起手柄", "Hide gamepads") : Ui.Pick("手柄详情", "Gamepads");
            diagnostics.Content = showingDiagnostics ? Ui.Pick("返回", "Back") : Ui.Pick("系统诊断", "Diagnostics");
        }
    }
}
