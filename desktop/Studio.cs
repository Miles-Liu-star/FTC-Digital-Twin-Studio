using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace Studio
{
    internal sealed class StudioWindow
    {
        public readonly Window Window;
        readonly string java, classpath;
        readonly ProfileStore profiles;
        internal readonly ConfigureRobot Configuration;
        readonly Button configure;
        readonly TextBlock configStatus, workspaceNotice;
        readonly WorkspaceHistory history;
        string requestedProject;
        bool configureQueued;
        int? hubCount;
        string project;
        readonly Button action, step, stop, browse, reload, export;
        readonly ComboBox modes;
        readonly TextBlock status, projectName;
        readonly Border statusBox;
        readonly Gamepads pads;
        internal readonly Dashboard dashboard;
        readonly SystemDiagnostics diagnostics;
        readonly DriverStation station;

        internal SimulationRuntime client;
        string state = "IDLE";
        string pending;
        bool paused, stopping, resetting, closeRequested, linear, startQueued;
        bool manualInit, stepQueued, loadingList;
        Mode confirmed;
        int stopSequence;
        readonly Stopwatch clock = Stopwatch.StartNew();
        readonly DispatcherTimer timer = new DispatcherTimer();
        long nextRender;

        Mode Selected { get { return (Mode)modes.SelectedItem; } }
        bool Running { get { return state == "RUNNING"; } }
        bool Active { get { return Running || state == "INIT"; } }
        bool AutoAdvance { get { return Active && (linear || (Running ? !paused : !manualInit)); } }
        bool Connected { get { return client != null && client.Available; } }
        bool CanInit { get { return Connected && pads.Available && profiles.Pending == null && !Active && !stopping && pending == null &&
            Selected != null && Selected == confirmed && Selected.supported != false; } }
        bool CanStart { get { return Connected && state == "INIT" && !stopping && !startQueued &&
            (pending == null || pending == "step" || pending == "status"); } }
        bool CanStop { get { return Connected && !stopping && (Active || pending == "init"); } }
        bool CanReset { get { return Connected && !stopping && (pending == null || pending == "step" || pending == "status"); } }

        bool starting;

        public StudioWindow(string[] args, bool supervised = false, Func<string, bool> confirmConfiguration = null,
            bool restoreSelection = true, WorkspaceHistory workspace = null)
        {
            starting = supervised;
            java = args[0]; classpath = args[1]; project = args[2];
            profiles = new ProfileStore(args[3], restoreSelection);
            using (var xaml = Assembly.GetExecutingAssembly().GetManifestResourceStream("Main.xaml"))
                Window = (Window)XamlReader.Load(xaml);
            Window.Language = XmlLanguage.GetLanguage(Brand.UiCulture(CultureInfo.CurrentUICulture).IetfLanguageTag);
            Window.Icon = Brand.Logo;
            Window.ContentRendered += delegate {
                if (Window.IsActive && !Window.IsKeyboardFocusWithin)
                    Keyboard.Focus((IInputElement)Window.Content);
            };
            ((Image)Window.FindName("StudioLogo")).Source = Brand.Logo;
            Window.SourceInitialized += delegate {
                var hwnd = new WindowInteropHelper(Window).Handle;
                var launcher = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                    "..", ShellIdentity.Name + ".exe"));
                ShellIdentity.ConfigureWindow(hwnd, launcher);
                Window.Closing += delegate(object sender, System.ComponentModel.CancelEventArgs e) {
                    if (!e.Cancel) ShellIdentity.ConfigureWindow(hwnd, null);
                };
            };
            Window.Height = Math.Min(Window.Height, SystemParameters.WorkArea.Height);
            Window.Width = Math.Min(Window.Width, SystemParameters.WorkArea.Width);
            action = (Button)Window.FindName("Action");
            step = (Button)Window.FindName("Step");
            stop = (Button)Window.FindName("Stop");
            browse = (Button)Window.FindName("Browse");
            reload = (Button)Window.FindName("Reload");
            export = (Button)Window.FindName("Export");
            modes = (ComboBox)Window.FindName("Modes");
            status = (TextBlock)Window.FindName("Status");
            statusBox = (Border)Window.FindName("StatusBox");
            projectName = (TextBlock)Window.FindName("Project");
            history = workspace ?? new WorkspaceHistory(Directory.GetCurrentDirectory());
            workspaceNotice = (TextBlock)Window.FindName("WorkspaceNotice");
            if (history.IsTest(project) && restoreSelection) {
                history.Restore();
                if (history.ReadError != null) WorkspaceMessage("无法读取 Workspace 记录。" + history.ReadError);
                else if (history.Invalid) WorkspaceMessage("上次选择的项目已失效，已打开 Test Project。请点击 Workspace 重新选择项目。");
            }
            configure = (Button)Window.FindName("ConfigureRobot");
            configStatus = (TextBlock)Window.FindName("StationConfigState");
            dashboard = new Dashboard(Window);
            diagnostics = new SystemDiagnostics(Window, profiles.Active);
            station = new DriverStation(Window, Initialize, Start, Stop, ResetRobot);
            Configuration = new ConfigureRobot(Window, profiles, ApplyConfiguration, Controls, confirmConfiguration);
            configure.Click += delegate {
                if (Active) { configureQueued = true; Stop(); }
                else Configuration.Enter();
            };
            if (profiles.StartupError != null) station.Report("HARDWARE_REGISTRATION", profiles.StartupError);
            if (starting) Console.WriteLine("STAGE Initializing input devices...");
            pads = new Gamepads(Window, args.Length >= 5 ? args[4] : Path.Combine("config", "input.json"),
                message => station.Report("INPUT", message));

            Window.PreviewKeyDown += delegate(object sender, KeyEventArgs e) {
                if (e.Key == Key.Tab && Keyboard.Modifiers == ModifierKeys.None)
                    e.Handled = HandleTab(e.OriginalSource as IInputElement, e.IsRepeat);
            };

            if (supervised) {
                Window.ContentRendered += delegate {
                    if (!starting) return;
                    starting = false;
                    Console.WriteLine("READY");
                };
                // Open the window only after the first successful JVM handshake.
                Window.Dispatcher.BeginInvoke(new Action(Reload));
            } else Window.Loaded += delegate { Reload(); };
            Window.Closing += delegate(object sender, System.ComponentModel.CancelEventArgs e) {
                if (!Configuration.CanLeave()) { e.Cancel = true; return; }
                if (!Active && pending != "init") return;
                e.Cancel = true;
                closeRequested = true;
                Stop();
            };
            Window.Closed += delegate { timer.Stop(); pads.Dispose(); Disconnect(); };
            reload.Click += delegate { Reload(); };
            export.Click += delegate {
                var dialog = new Microsoft.Win32.SaveFileDialog {
                    Title = "导出回放", Filter = "JSON Lines (*.jsonl)|*.jsonl", DefaultExt = ".jsonl",
                    InitialDirectory = Directory.GetCurrentDirectory(),
                    FileName = "replay-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".jsonl"
                };
                if (dialog.ShowDialog(Window) != true) return;
                try { SaveReplay(dialog.FileName); }
                catch (Exception error) {
                    MessageBox.Show(Window, error.Message, "导出失败", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            };
            browse.Click += delegate {
                using (var picker = new Forms.FolderBrowserDialog {
                    SelectedPath = project, ShowNewFolderButton = false,
                    Description = "选择可信的 FTC 工程根目录或 TeamCode 文件夹"
                }) {
                    if (picker.ShowDialog() != Forms.DialogResult.OK) return;
                    SelectWorkspace(picker.SelectedPath);
                }
            };
            modes.SelectionChanged += delegate {
                if (loadingList) return;
                dashboard.Select(Selected);
                if (Selected != null && Selected.supported != false && Connected && !Active && !stopping && pending == null) {
                    confirmed = null;
                    Request("select");
                } else Controls();
            };
            action.Click += delegate {
                if (Running) {
                    if (linear) return;
                    paused = !paused;
                    Request("status");
                    Controls();
                } else if (state == "INIT") Start();
                else Initialize();
            };
            step.Click += delegate {
                if (!step.IsEnabled || stopping) return;
                manualInit = state == "INIT";
                if (pending == "step" || pending == "status") stepQueued = true;
                else Request("step");
            };
            stop.Click += delegate { Stop(); };

            // Sample the latest completed frame. Never schedule Java ticks from WPF.
            timer.Interval = TimeSpan.FromMilliseconds(32);
            timer.Tick += delegate {
                if (!Active || stopping || pending != null || client == null) return;
                Reply frame;
                try { frame = client.Take(); }
                catch (Exception error) { Disconnect(); Fail(error.Message); return; }
                if (frame != null) Request(AutoAdvance ? "step" : "status", frame);
            };
        }

        internal bool HandleTab(IInputElement target, bool repeat)
        {
            if (((Grid)Window.FindName("ConfigureHost")).Visibility == Visibility.Visible ||
                !pads.AllowsOverlay(target)) return false;
            if (!repeat) station.ToggleOverlay();
            return true;
        }

        internal void SaveReplay(string path)
        {
            if (!export.IsEnabled) throw new InvalidOperationException("请先停止运行。");
            client.Recording.Save(path);
        }

        void WorkspaceMessage(string message)
        {
            workspaceNotice.Text = message;
            workspaceNotice.Visibility = String.IsNullOrEmpty(message) ? Visibility.Collapsed : Visibility.Visible;
        }

        internal void SelectWorkspace(string path)
        {
            if (!WorkspaceHistory.HasTeamCode(path)) {
                WorkspaceMessage("未找到 TeamCode/src/main/java 或 src/main/java。请点击 Workspace 重新选择项目。");
                return;
            }
            requestedProject = Path.GetFullPath(path);
            Reload();
        }

        void ConfirmWorkspace()
        {
            if (requestedProject != null) {
                project = requestedProject;
                requestedProject = null;
                WorkspaceMessage("");
                try { history.Remember(project); }
                catch (Exception error) { WorkspaceMessage("项目已打开，但无法保存 Workspace 路径 " + history.StoragePath + "。请检查目录权限或文件占用。" + error.Message); }
            }
            projectName.Text = history.IsTest(project) ? "Test Project" : new DirectoryInfo(project).Name;
            browse.ToolTip = project + Environment.NewLine + "点击选择其他 FTC 工程或 TeamCode 文件夹";
            System.Windows.Automation.AutomationProperties.SetName(browse, "Workspace: " + projectName.Text);
        }

        void Reload()
        {
            Disconnect();
            confirmed = null;
            station.Observe(null);
            hubCount = null;
            profiles.RegistrationError = profiles.Empty = false;
            modes.ItemsSource = null;
            station.ResetFilter();
            station.ClearTelemetry();
            dashboard.Select(null);
            dashboard.Display("正在读取 TeamCode…");
            state = "IDLE";
            linear = false;
            diagnostics.Reset(state);
            try {
                if (starting) Console.WriteLine("STAGE Starting Java runtime and reading TeamCode...");
                client = new SimulationRuntime(java, classpath, requestedProject ?? project, profiles.Active,
                    pads.StepFrame, dashboard.TakeInputs);
                var current = client;
                current.Exited += delegate {
                    Window.Dispatcher.BeginInvoke(new Action(delegate {
                        // An outstanding read reports its own failure, including stderr.
                        if (current != client || pending != null) return;
                        Disconnect();
                        Fail("Java 进程已退出，请重新加载。");
                    }));
                };
                Request("list");
            } catch (Exception error) { Fail(error.Message); }
        }

        void Disconnect()
        {
            var old = client;
            client = null;
            pending = null;
            if (old != null) old.Dispose();
        }

        void CloseIfRequested()
        {
            if (closeRequested) Window.Dispatcher.BeginInvoke(new Action(Window.Close));
        }

        void Fail(string message, string category = null, Reply reply = null)
        {
            if (requestedProject != null) {
                requestedProject = null;
                WorkspaceMessage("无法打开所选项目，已返回原 Workspace。" + message);
                Reload();
                return;
            }
            configureQueued = false;
            station.Report(category ?? (Active ? "OPMODE_EXECUTION" : "RUNTIME_INITIALIZATION"), message);
            if (starting) {
                Console.Error.WriteLine(message);
                Disconnect();
                Application.Current.Shutdown(1);
                return;
            }
            state = "ERROR";
            resetting = stopping = paused = startQueued = false;
            timer.Stop();
            pads.Clear();
            if (reply == null) {
                dashboard.Clear();
                station.Observe(null);
            } else {
                dashboard.Render(reply);
                station.Telemetry(reply);
                station.Observe(reply.diagnostics);
            }
            dashboard.Display(message, true);
            diagnostics.Fail(message, client == null);
            Controls();
            CloseIfRequested();
        }

        void Initialize()
        {
            if (CanInit) Request("init");
        }

        // The editor is opened only after STOP has completed. The same JVM
        // validates the saved file and returns the newly registered hardware.
        async Task ApplyConfiguration(string path)
        {
            if (!Connected || Active || pending != null || stopping)
                throw new InvalidOperationException("Runtime 未就绪，请返回驾驶站重新加载。");
            var current = client;
            pending = "apply";
            Controls();
            Reply reply;
            try {
                reply = await current.Send("apply", new { cmd = "apply", config = path });
            } catch (Exception error) {
                Disconnect();
                Fail(error.Message, "HARDWARE_REGISTRATION");
                throw;
            }
            pending = null;
            if (reply.state != "IDLE" || reply.hardware == null || reply.diagnostics == null ||
                !ProfileStore.Same(path, reply.diagnostics.config)) {
                // A rejected candidate never replaces the previously registered robot.
                if (ProfileStore.Same(path, profiles.Active)) profiles.RegistrationError = true;
                diagnostics.Render(reply);
                string reason = "Configuration Error · " + (reply.error ?? "Java 未确认新的 HardwareMap。");
                Fail(reason, "HARDWARE_REGISTRATION");
                throw new InvalidOperationException(reason);
            }
            state = reply.state;
            linear = paused = false;
            hubCount = reply.hubCount;
            ObserveProfile(reply);
            try {
                profiles.Applied(path);
            } catch (Exception error) {
                throw new IOException("硬件已应用，但无法保存下次启动的配置选择。" + error.Message, error);
            } finally {
                diagnostics.Reset(state);
                dashboard.Clear();
                station.ClearTelemetry();
                diagnostics.Render(reply);
                dashboard.Render(reply);
                station.Observe(reply.diagnostics);
                station.CheckDevices(reply, true);
                pads.Clear();
                Controls();
            }
        }

        void Start()
        {
            if (!CanStart) return;
            if (pending == "step" || pending == "status") {
                // Finish the in-flight INIT sample before sending START on the same pipe.
                startQueued = true;
                Controls();
            } else Request("start");
        }

        void Stop()
        {
            if (CanStop) EndRun(false);
        }

        void ResetRobot()
        {
            if (CanReset) EndRun(true);
        }

        // A reset includes STOP inside the existing Java session. Wait for any
        // outstanding sample before sending either command down the same pipe.
        async void EndRun(bool reset)
        {
            var current = client;
            int sequence = ++stopSequence;
            resetting = reset;
            stopping = true;
            startQueued = stepQueued = false;
            timer.Stop();
            pads.Clear();
            Controls();
            if (pending == null) Request(reset ? "reset" : "stop");
            // A blocked callback cannot read the next command. Bound this wait even during INIT.
            long deadline = clock.ElapsedMilliseconds + (pending == "init" ? 2000 : 1500);
            while (clock.ElapsedMilliseconds < deadline) {
                await Task.Delay(150);
                if (client != current || !stopping || sequence != stopSequence) return;
                if (pending == "init" || pending == "start" || pending == "step" || pending == "stop" || pending == "reset") {
                    try { current.InterruptCallback(); }
                    catch (IOException) { break; }
                }
            }
            if (client != current || !stopping || sequence != stopSequence) return;
            Disconnect();
            Fail("Java 进程没有响应" + (reset ? "重置" : "停止") + "指令，已终止。点击「重新加载」后可重新初始化。");
        }

        void ObserveProfile(Reply reply)
        {
            profiles.RegistrationError = reply.errorCategory == "HARDWARE_REGISTRATION" &&
                (reply.diagnostics == null || reply.diagnostics.devices == null || reply.diagnostics.devices.Length == 0);
            profiles.Empty = !profiles.RegistrationError && hubCount == 0 && reply.diagnostics != null &&
                reply.diagnostics.devices != null && !reply.diagnostics.devices.Any(d => !String.IsNullOrEmpty(d.id));
        }

        async void Request(string command, Reply sample = null)
        {
            if (client == null || pending != null) return;
            var current = client;
            pending = command;
            bool autoStep = sample != null;
            if (!autoStep) Controls();
            object body = new { cmd = command };
            if (command == "list")
                body = new { cmd = command, discoverOnly = profiles.ActiveChanged, autoSelect = true };
            if (command == "select") {
                station.Observe(null);
                body = new { cmd = command, className = Selected.className };
            } else if (command == "init") {
                manualInit = stepQueued = false;
                station.Observe(null);
                station.ClearTelemetry();
                diagnostics.Reset("初始化中");
                dashboard.Clear();
                dashboard.Display("正在编译并初始化 " + Selected.name + "…");
                body = pads.Frame(command);
            } else if (!autoStep && (command == "start" || command == "step")) body = pads.Frame(command);
            try {
                Reply reply = sample ?? await current.Send(command, body,
                    command == "step" || command == "start" ? dashboard.TakeInputs() : null,
                    command == "init" ? Selected.className : null);
                if (current != client) return;
                pending = null;
                state = reply.state;
                if (reply.hubCount.HasValue) hubCount = reply.hubCount;
                if (command == "init" && reply.profile != null)
                    hubCount = reply.profile.hubs == null ? 0 : reply.profile.hubs.Length;
                if (command == "list" || command == "reset" || command == "init" &&
                    (reply.profile != null || reply.errorCategory == "HARDWARE_REGISTRATION"))
                    ObserveProfile(reply);
                if (state == "ERROR" || reply.rejected) {
                    diagnostics.Render(reply);
                    string message = (String.IsNullOrEmpty(reply.stage) ? "" : "[" + reply.stage + "] ") +
                        (reply.error ?? "运行失败。") + Environment.NewLine + reply.stackTrace;
                    if (reply.rejected || reply.diagnostics != null && reply.diagnostics.reloadRequired) Disconnect();
                    Fail(message, reply.errorCategory, reply);
                    return;
                }
                if (command != "list" && Selected != null) {
                    var actual = reply.diagnostics == null ? null : reply.diagnostics.current;
                    if (actual == null || actual.className != Selected.className ||
                        actual.name != Selected.name || actual.kind != Selected.kind)
                        throw new InvalidDataException("Java Runtime 返回的程序与选择不一致。");
                }
                if (command == "list") {
                    diagnostics.Render(reply);
                    var entries = reply.opModes ?? new Mode[0];
                    loadingList = true;
                    modes.ItemsSource = entries;
                    station.ResetFilter();
                    var target = reply.diagnostics.current;
                    confirmed = entries.Single(m => m.className == target.className && m.kind == target.kind && m.name == target.name);
                    modes.SelectedItem = confirmed;
                    loadingList = false;
                    ConfirmWorkspace();
                    station.Observe(reply.diagnostics);
                    dashboard.Select(Selected);
                    station.CheckDevices(reply, true);
                    if (!String.IsNullOrEmpty(reply.error)) {
                        station.Report(reply.errorCategory, reply.error);
                        dashboard.Display(reply.error, true);
                    }
                } else if (command == "select") {
                    confirmed = Selected;
                    linear = false;
                    station.Observe(reply.diagnostics);
                    diagnostics.Render(reply);
                } else {
                    linear = reply.linear;
                    if (command == "reset") {
                        dashboard.Clear();
                        station.ClearTelemetry();
                    }
                    var now = clock.ElapsedMilliseconds;
                    if (!autoStep || !Active || now >= nextRender) {
                        dashboard.Render(reply);
                        diagnostics.Render(reply);
                        station.Observe(reply.diagnostics);
                        station.CheckDevices(reply, command == "init" || command == "reset");
                        station.Telemetry(reply);
                        UpdateStation();
                        nextRender = now + 80;
                    } else dashboard.Viewport.Update(reply.pose);
                    if (!autoStep && Active && !stopping && !startQueued && !stepQueued) {
                        current.Run(AutoAdvance);
                        timer.Start();
                    }
                }
                if (resetting && command != "reset") {
                    Request("reset");
                    return;
                } else if (!Active) {
                    timer.Stop();
                    pads.Clear();
                    resetting = stopping = paused = startQueued = false;
                    CloseIfRequested();
                } else if (stopping && command != "stop") {
                    Request("stop");
                    return;
                } else if (startQueued && state == "INIT") {
                    startQueued = stepQueued = false;
                    Request("start");
                    return;
                } else if (stepQueued) {
                    stepQueued = false;
                    Request("step");
                    return;
                }
                if (!autoStep || !Active) Controls();
                if (configureQueued && !Active && !closeRequested) {
                    configureQueued = false;
                    Configuration.Enter();
                }
                if (starting && (command == "list" || command == "select")) {
                    Console.WriteLine("STAGE Opening Studio...");
                    Window.Show();
                }
            } catch (Exception error) {
                if (client != current) return;
                Disconnect();
                Fail(error.Message + "\n\n点击「重新加载」以重连运行环境。");
            }
        }

        void UpdateStation()
        {
            station.Status(Connected, state, pending, stopping, paused, linear);
        }

        void Controls()
        {
            bool ready = pending == null && !stopping;
            bool busy = pending != null && pending != "step" && pending != "status";
            bool selectable = ready && !Active;
            configure.IsEnabled = !busy && !stopping && !startQueued;
            ((TextBlock)Window.FindName("HardwareTitle")).Text = profiles.RegistrationError ? "Configuration Error" :
                profiles.Empty ? "No Robot Configuration" : "等待硬件初始化";
            ((TextBlock)Window.FindName("HardwareHint")).Text = profiles.Empty || profiles.RegistrationError
                ? "Driver Station → Configure Robot" : "初始化后显示电机、编码器与舵机数据";
            configStatus.Text = !Connected || pending == "list" ? "未连接" :
                pending == "apply" ? "应用中" : profiles.RegistrationError ? "Configuration Error" :
                profiles.Pending != null ? "未应用 · 需确认" :
                profiles.Empty ? "Not Configured" : "Configured · " + hubCount + " Hub";
            configStatus.ToolTip = profiles.Pending != null ? "待应用配置 · " + profiles.Pending :
                (profiles.RegistrationError ? "硬件注册失败" : "当前配置 · " + profiles.Active);
            configStatus.Foreground = profiles.RegistrationError || profiles.Pending != null ? Brushes.LightSalmon : Brushes.White;
            modes.IsEnabled = selectable && modes.Items.Count > 0;
            UpdateStation();
            browse.IsEnabled = reload.IsEnabled = selectable;
            bool recorded = ready && (state == "STOPPED" || state == "SELECTED") && client != null && client.Recording != null;
            bool full = recorded && client.Recording.Full;
            export.IsEnabled = recorded && !full;
            export.Content = full ? "回放超限" : "导出回放";
            export.ToolTip = linear ? "LinearOpMode 线程独立执行，无法确定性回放。"
                : full ? "本次记录超过 64 MiB，无法导出完整回放。"
                : "停止后可导出输入、硬件状态及遥测。重新加载或初始化会清除本次记录。";
            action.Content = Running ? (linear ? "独立运行" : paused ? "继续" : "暂停") : state == "INIT" ? "启动" : "初始化";
            action.IsEnabled = CanInit || CanStart || (Running && Connected && !linear && !stopping && !busy);
            station.Commands(CanInit, CanStart, CanStop, CanReset && profiles.Pending == null);
            ((Button)Window.FindName("StationInit")).ToolTip = pending == "list" ? "正在加载程序列表" :
                !Connected ? "请重新加载 Java Runtime" : profiles.Pending != null ? "请在 Configure Robot 中激活配置" :
                !pads.Available ? "请检查手柄与输入设置" : Selected == null ? "项目中没有可选择的程序" :
                Selected.supported == false ? Selected.reason : "编译并初始化 " + Selected.className;
            step.IsEnabled = ready && Active && !linear && (!Running || paused);
            step.ToolTip = linear ? "LinearOpMode 按独立线程执行，不支持暂停或单步。"
                : state == "INIT" ? "切换到手动步进并调用一次 init_loop()" : "执行一次 loop()（20 ms）";
            stop.IsEnabled = CanStop;
            status.Text = resetting ? "重置中" : stopping ? "停止中" : pending == "list" ? "加载中" : pending == "init" ? "初始化中"
                : pending == "select" ? "选择中" : pending == "start" || startQueued ? "启动中" : state == "ERROR" ? "出错"
                : Running ? (paused ? "已暂停" : "运行中") : state == "INIT" ? "已初始化"
                : state == "STOPPED" ? "已停止" : Selected == null ? "无程序"
                : Selected.supported == false ? "暂不支持" : "就绪";
            statusBox.Background = state == "ERROR" && !busy ? Brushes.Firebrick :
                paused ? Brushes.DarkGoldenrod : Running ? Brushes.Teal : Brushes.SteelBlue;
        }

        [STAThread]
        public static int Main(string[] args)
        {
            string activation = Environment.GetEnvironmentVariable("FTC_STUDIO_SUPERVISED");
            bool supervised = !String.IsNullOrEmpty(activation);
            try {
                ShellIdentity.Initialize();
                if (supervised) {
                    Environment.SetEnvironmentVariable("FTC_STUDIO_SUPERVISED", null);
                    // A GUI process has redirected pipes but no console code page.
                    var utf8 = new System.Text.UTF8Encoding(false);
                    Console.SetOut(new StreamWriter(Console.OpenStandardOutput(), utf8) { AutoFlush = true });
                    Console.SetError(new StreamWriter(Console.OpenStandardError(), utf8) { AutoFlush = true });
                }
                if (args.Length != 4 && args.Length != 5) throw new ArgumentException("请通过项目启动脚本运行 Studio。");
                Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture;
                Brand.InitializeLanguage();
                var app = new Application();
                var studio = new StudioWindow(args, supervised);
                if (!supervised) return app.Run(studio.Window);
                using (var signal = EventWaitHandle.OpenExisting(activation)) {
                    var listener = ThreadPool.RegisterWaitForSingleObject(signal, delegate {
                        app.Dispatcher.BeginInvoke(new Action(delegate {
                            if (!studio.Window.IsVisible) return;
                            if (studio.Window.WindowState == WindowState.Minimized)
                                studio.Window.WindowState = WindowState.Normal;
                            studio.Window.Activate();
                        }));
                    }, null, Timeout.Infinite, false);
                    try { return app.Run(); }
                    finally { listener.Unregister(null); }
                }
            } catch (Exception error) {
                if (supervised) Console.Error.WriteLine(error);
                else MessageBox.Show(error.ToString(), ShellIdentity.Name, MessageBoxButton.OK, MessageBoxImage.Error);
                return 1;
            }
        }
    }
}
