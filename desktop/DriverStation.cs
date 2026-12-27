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
        readonly ColumnDefinition detail;
        readonly GridLength normal;
        readonly TextBlock connection, runtime, mode, initialization, hardware;
        readonly ListBox choices;
        readonly TextBox search;
        readonly TextBox telemetry;
        readonly TextBlock updated, noData;
        readonly TextBox errors;
        readonly TextBlock errorCount;
        readonly List<string> history = new List<string>();
        readonly HashSet<string> deviceIssues = new HashSet<string>();
        long publication;
        readonly RadioButton[] categories;
        readonly ComboBox modes;
        readonly Border picker, runtimeBand;
        readonly Button choose, cancel;
        readonly GradientStop connectionColor;
        bool filtering;
        bool showingStation, showingDiagnostics;

        T Get<T>(string name) { return (T)window.FindName(name); }

        public DriverStation(Window window, Action initialize, Action run, Action halt, Action resetRobot)
        {
            this.window = window;
            connectionColor = Get<GradientStop>("ConnectionColor");
            runtimeBand = Get<Border>("RuntimeBand");
            picker = Get<Border>("ModePicker");
            choose = Get<Button>("SelectMode");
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
            detail = Get<ColumnDefinition>("DetailWidth");
            normal = detail.Width;
            connection = Get<TextBlock>("StationConnection");
            runtime = Get<TextBlock>("StationRuntime");
            mode = Get<TextBlock>("StationMode");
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
            choose.Click += delegate {
                picker.Visibility = Visibility.Visible;
                search.Focus();
                search.SelectAll();
            };
            Get<Button>("ClosePicker").Click += delegate { ClosePicker(); };
            picker.PreviewKeyDown += delegate(object sender, KeyEventArgs e) {
                if (e.Key == Key.Escape) { ClosePicker(); e.Handled = true; }
            };
            categories = Get<StackPanel>("Categories").Children.Cast<RadioButton>().ToArray();
            foreach (var category in categories) category.Checked += delegate { Filter(); };
            search.TextChanged += delegate { Filter(); };
            choices.SelectionChanged += delegate {
                if (!filtering && modes.IsEnabled) modes.SelectedItem = choices.SelectedItem;
            };
            choices.PreviewMouseLeftButtonUp += delegate(object sender, MouseButtonEventArgs e) {
                if (ItemsControl.ContainerFromElement(choices, e.OriginalSource as DependencyObject) is ListBoxItem)
                    ClosePicker();
            };
            modes.SelectionChanged += delegate {
                ClearTelemetry();
                if (modes.SelectedItem != null && !choices.Items.Contains(modes.SelectedItem)) ResetFilter();
                choices.SelectedItem = modes.SelectedItem;
                if (choices.SelectedItem != null) choices.ScrollIntoView(choices.SelectedItem);
            };
            navigation.Click += delegate {
                showingStation = !showingStation;
                showingDiagnostics = false;
                Navigate();
            };
            diagnostics.Click += delegate {
                showingDiagnostics = !showingDiagnostics;
                Navigate();
            };
        }

        void ShowErrors(bool expanded)
        {
            errors.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
            errorCount.Text = history.Count + " 条记录   " + (expanded ? "收起  ▾" : "展开  ▴");
        }

        public void Report(string category, string message)
        {
            string title;
            switch (category) {
                case "HARDWARE_REGISTRATION": title = "Hardware Registration Error"; break;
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
            noData.Text = "等待 Java 程序发布遥测";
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
                "  ·  更新 " + DateTime.Now.ToString("HH:mm:ss.fff");
            var lines = String.Join(Environment.NewLine, reply.telemetry ?? new string[0]);
            noData.Text = lines.Length == 0 ? "本次发布没有内容" : "";
            if (telemetry.Text == lines) return;
            var offset = telemetry.VerticalOffset;
            telemetry.Text = lines;
            telemetry.ScrollToVerticalOffset(offset);
        }

        void ClosePicker()
        {
            if (picker.IsKeyboardFocusWithin && window.IsActive) Keyboard.Focus((IInputElement)window.Content);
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
            filtering = true;
            search.Clear();
            categories[0].IsChecked = true;
            filtering = false;
            Filter();
        }

        void Filter()
        {
            if (filtering) return;
            var category = categories.First(c => c.IsChecked == true);
            string query = search.Text.Trim();
            var results = modes.Items.Cast<Mode>().Where(m =>
                (category == categories[0] || m.Category == (string)category.Content) &&
                (m.name.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 ||
                 m.className.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)).ToArray();
            filtering = true;
            choices.ItemsSource = results;
            choices.SelectedItem = modes.SelectedItem;
            filtering = false;
            // A filter must never leave INIT targeting a hidden program.
            if (modes.IsEnabled && choices.SelectedItem == null) modes.SelectedItem = null;
            Get<TextBlock>("StationCount").Text = results.Length + " / " + modes.Items.Count;
            Get<TextBlock>("SearchHint").Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            Get<TextBlock>("EmptyModes").Visibility = results.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        public void Status(Mode selected, bool connected, string state, string pending, bool stopping,
                           bool paused, bool linear)
        {
            bool connecting = pending == "list";
            choose.IsEnabled = modes.IsEnabled;
            if (!choose.IsEnabled) ClosePicker();
            bool waiting = state == "INIT" && !stopping;
            bool running = state == "RUNNING" || stopping || pending == "init";
            init.Visibility = !waiting && !running ? Visibility.Visible : Visibility.Collapsed;
            start.Visibility = Get<StackPanel>("CancelGroup").Visibility = waiting ? Visibility.Visible : Visibility.Collapsed;
            stop.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
            connection.Text = connecting ? "Connecting…" : connected ? "Robot Connected" : "Robot Disconnected";
            connectionColor.Color = connecting ? Colors.DimGray : connected ? Color.FromRgb(0, 151, 42) : Colors.Firebrick;
            runtime.Text = connecting ? "连接中" : !connected ? "不可用" : pending == "reset" ? "重置中" : stopping ? "停止中" :
                pending == "init" ? "初始化中" : pending == "start" ? "启动中" : paused ? "RUNNING · 已暂停" : state;
            runtimeBand.Background = state == "ERROR" ? Brushes.Firebrick : paused ? Brushes.DarkGoldenrod :
                state == "RUNNING" ? Brushes.ForestGreen : state == "INIT" ? Brushes.SteelBlue : Brushes.Maroon;
            mode.Text = selected == null ? "选择 OpMode" : selected.name;
            mode.ToolTip = selected == null ? null : selected.className;
            initialization.Text = connecting || !connected ? "—" : pending == "init" ? "编译与初始化中" :
                state == "INIT" ? (linear ? "SDK 已调度 · 等待启动" : "已初始化") :
                state == "RUNNING" ? "已启动" : state == "ERROR" ? "需要重新初始化" :
                state == "STOPPED" ? "已结束" : "未初始化";
            if (publication == 0) noData.Text = !connected ? "Java Runtime 未连接" :
                state == "ERROR" || state == "STOPPED" ? "本次运行没有遥测" : "等待 Java 程序发布遥测";
            hardware.Text = connecting || !connected || pending == "init" ? "—" : Get<TextBlock>("RegistryState").Text;
            hardware.Foreground = Get<TextBlock>("RegistryState").Foreground == Brushes.Firebrick ? Brushes.LightSalmon : Brushes.White;
        }

        void Navigate()
        {
            ClosePicker();
            bool station = showingStation && !showingDiagnostics;
            Get<Grid>("Station").Visibility = station ? Visibility.Visible : Visibility.Collapsed;
            Get<Grid>("Monitor").Visibility = Get<Border>("MonitorBar").Visibility =
                station ? Visibility.Collapsed : Visibility.Visible;
            Get<Border>("DiagnosticPanel").Visibility = showingDiagnostics ? Visibility.Visible : Visibility.Collapsed;
            Get<Border>("InputPanel").Visibility = Get<Border>("HardwarePanel").Visibility =
                showingDiagnostics ? Visibility.Collapsed : Visibility.Visible;
            detail.Width = showingDiagnostics ? new GridLength(1.78, GridUnitType.Star) : normal;
            navigation.Content = showingStation ? "返回监控" : "Driver Station";
            diagnostics.Content = !showingDiagnostics ? "系统诊断" : showingStation ? "返回驾驶站" : "返回监控";
            diagnostics.ToolTip = showingDiagnostics ? "返回上一页面" : "查看运行环境、遥测发布及设备注册状态";
        }
    }
}
