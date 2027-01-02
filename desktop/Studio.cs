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
        internal readonly RobotModels Models;
        readonly Button configure;
        readonly TextBlock configStatus, workspaceNotice;
        readonly WorkspaceHistory history;
        string requestedProject;
        bool configureQueued;
        int? hubCount;
        string project;
        readonly Button action, step, stop, browse, reload, editField;
        internal readonly FieldEditor Editor;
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
        bool CanInit { get { return !Editor.Open && (!Editor.HasLayout || Editor.Loaded) && Connected && profiles.Active != null && pads.Available && profiles.Pending == null && !Active && !stopping && pending == null &&
            Selected != null && Selected == confirmed && Selected.supported != false; } }
        bool CanStart { get { return Connected && state == "INIT" && !stopping && !startQueued &&
            (pending == null || pending == "step" || pending == "status"); } }
        bool CanStop { get { return Connected && !stopping && (Active || pending == "init"); } }
        bool CanReset { get { return !Editor.Open && Connected && profiles.Active != null && project != null && !stopping && (pending == null || pending == "step" || pending == "status"); } }

        bool starting;

        public StudioWindow(string[] args, bool supervised = false, Func<string, bool> confirmConfiguration = null,
            bool restoreSelection = true, WorkspaceHistory workspace = null)
        {
            starting = supervised;
            java = args[0]; classpath = args[1]; project = String.IsNullOrEmpty(args[2]) ? null : args[2];
            profiles = new ProfileStore(args[3], restoreSelection,
                Path.GetDirectoryName(Path.GetFullPath(args.Length >= 5 ? args[4] : Path.Combine("config", "input.json"))));
            using (var xaml = Assembly.GetExecutingAssembly().GetManifestResourceStream("Main.xaml"))
                Window = (Window)XamlReader.Load(xaml);
            Ui.Apply(Window);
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
            editField = (Button)Window.FindName("EditField");
            modes = (ComboBox)Window.FindName("Modes");
            status = (TextBlock)Window.FindName("Status");
            statusBox = (Border)Window.FindName("StatusBox");
            projectName = (TextBlock)Window.FindName("Project");
            history = workspace ?? new WorkspaceHistory(Directory.GetCurrentDirectory());
            workspaceNotice = (TextBlock)Window.FindName("WorkspaceNotice");
            if (project == null && restoreSelection) {
                history.Restore();
                if (history.ReadError != null) WorkspaceMessage(Ui.Pick("无法读取 Workspace 记录。", "Could not read workspace history. ") + history.ReadError);
                else if (history.Invalid) WorkspaceMessage(Ui.Pick("上次选择的项目已失效，请点击 Workspace 重新选择项目。", "The previous project is unavailable. Select a workspace."));
            }
            configure = (Button)Window.FindName("ConfigureRobot");
            configStatus = (TextBlock)Window.FindName("StationConfigState");
            dashboard = new Dashboard(Window);
            diagnostics = new SystemDiagnostics(Window, profiles.Active);
            station = new DriverStation(Window, Initialize, Start, Stop, ResetRobot);
            Configuration = new ConfigureRobot(Window, profiles, ApplyConfiguration, Controls, confirmConfiguration);
            Models = new RobotModels(Window, profiles, dashboard.Viewport, Configuration.EditorStyles, confirmConfiguration, () => client);
            Window.SizeChanged += delegate {
                bool compact = Window.ActualWidth < 1150;
                browse.MaxWidth = compact ? 112 : 176;
                double inset = compact ? 6 : 12;
                reload.Padding = editField.Padding = new Thickness(inset, 7, inset, 7);
            };
            configure.Click += delegate {
                if (Active) { configureQueued = true; Stop(); }
                else Configuration.Enter();
            };
            if (profiles.StartupError != null) station.Report("HARDWARE_REGISTRATION", profiles.StartupError);
            if (starting) Console.WriteLine("STAGE Initializing input devices...");
            pads = new Gamepads(Window, args.Length >= 5 ? args[4] : Path.Combine("config", "input.json"),
                message => station.Report("INPUT", message));

            var language = (Button)Window.FindName("LanguageSwitch");
            language.Content = Brand.English ? "简体" : "EN";
            if (Brand.LanguageError != null) WorkspaceMessage("无法读取语言设置。" + Brand.LanguageError);
            language.Click += delegate {
                try { Brand.SelectLanguage(!Brand.English); }
                catch (Exception error) {
                    WorkspaceMessage(Ui.Pick("无法保存语言设置。", "Cannot save language. ") + error.Message);
                    return;
                }
                Ui.Apply(Window);
                language.Content = Brand.English ? "简体" : "EN";
                Models.RefreshLabels();
                Editor.RefreshLabels();
                pads.RefreshLabels();
                diagnostics.RefreshLabels();
                station.RefreshLabels();
                ShowProject();
                if (state == "IDLE" || state == "SELECTED") {
                    if (project == null) dashboard.Display("");
                    else dashboard.Describe(Selected);
                }
                Controls();
            };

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
            ((Button)Window.FindName("CloseProject")).Click += delegate {
                if (Active || pending != null) return;
                try { history.Remember(null); }
                catch (Exception error) { WorkspaceMessage(Ui.Pick("无法清除 Workspace 记录。", "Could not clear workspace history. ") + error.Message); return; }
                project = requestedProject = null;
                WorkspaceMessage("");
                Reload();
            };
            reload.Click += delegate { Reload(); };
            Editor = new FieldEditor(Window, dashboard.Viewport, profiles, () => client, Controls);
            editField.Click += delegate {
                if (Editor.Open) Editor.Exit();
                else if (editField.IsEnabled && !Active && pending == null && !stopping) Editor.Enter();
            };
            browse.Click += delegate {
                using (var picker = new Forms.FolderBrowserDialog {
                    SelectedPath = project ?? "", ShowNewFolderButton = false,
                    Description = Ui.Pick("选择可信的 FTC 工程根目录或 TeamCode 文件夹", "Select a trusted FTC project or TeamCode directory")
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
            if (Editor.Open || Models.Open || Configuration.Open ||
                !pads.AllowsOverlay(target)) return false;
            if (!repeat) station.ToggleOverlay();
            return true;
        }

        internal bool CanSaveReplay {
            get { return pending == null && !stopping && (state == "STOPPED" || state == "SELECTED") &&
                client != null && client.Recording != null && !client.Recording.Full; }
        }

        internal void SaveReplay(string path)
        {
            if (!CanSaveReplay) throw new InvalidOperationException(Ui.Pick("请先停止运行。", "Stop the program first."));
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
                WorkspaceMessage(Ui.Pick("未找到 TeamCode/src/main/java 或 src/main/java。请点击 Workspace 重新选择项目。", "Expected TeamCode/src/main/java or src/main/java. Select another workspace."));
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
                catch (Exception error) { WorkspaceMessage(Ui.Pick("项目已打开，但无法保存 Workspace 路径 ", "Project opened but unable to save workspace path ") + history.StoragePath + Ui.Pick("。请检查目录权限或文件占用。", ". Check permissions and file locks.") + error.Message); }
            }
            ShowProject();
        }

        void ShowProject()
        {
            ((TextBlock)Window.FindName("ProjectCaption")).Visibility = project == null ? Visibility.Collapsed : Visibility.Visible;
            projectName.Text = project == null ? Ui.Pick("无项目", "No project") : new DirectoryInfo(project).Name;
            browse.ToolTip = (project == null ? "" : project + Environment.NewLine) + Ui.Pick("点击选择其他 FTC 工程或 TeamCode 文件夹", "Select an FTC project or TeamCode directory");
            System.Windows.Automation.AutomationProperties.SetName(browse, "Workspace: " + projectName.Text);
        }

        void Reload()
        {
            Disconnect();
            confirmed = null;
            ((TextBlock)Window.FindName("ProjectCaption")).Visibility = Visibility.Collapsed;
            projectName.Text = Ui.Pick("无项目", "No project");
            station.Observe(null);
            hubCount = null;
            profiles.RegistrationError = false;
            profiles.Empty = profiles.Active == null;
            modes.ItemsSource = null;
            station.ResetFilter();
            station.ClearTelemetry();
            dashboard.Select(null);
            dashboard.Display(project == null && requestedProject == null ? "" : Ui.Pick("正在读取 TeamCode…", "Reading TeamCode…"));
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
                        Fail(Ui.Pick("Java 进程已退出，请重新加载。", "Java exited. Reload the project."));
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
            if (project != null && requestedProject == null && modes.Items.Count == 0 && confirmed == null &&
                (starting || !WorkspaceHistory.HasTeamCode(project))) {
                project = null;
                WorkspaceMessage(Ui.Pick("项目加载失败。", "Project load failed. ") + message);
                Reload();
                return;
            }
            if (requestedProject != null) {
                requestedProject = null;
                WorkspaceMessage(Ui.Pick("无法打开所选项目，已返回原 Workspace。", "Could not open project. Restoring previous workspace. ") + message);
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
                throw new InvalidOperationException(Ui.Pick("Runtime 未就绪，请返回驾驶站重新加载。", "Runtime not ready. Return to Driver Station and reload."));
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
                string reason = "Configuration Error · " + (reply.error ?? Ui.Pick("Java 未确认新的 HardwareMap。", "Java did not confirm the new HardwareMap."));
                Fail(reason, "HARDWARE_REGISTRATION");
                throw new InvalidOperationException(reason);
            }
            state = reply.state;
            linear = paused = false;
            hubCount = reply.hubCount;
            ObserveProfile(reply);
            Models.Update(reply);
            try {
                profiles.Applied(path);
                Models.Restore();
            } catch (Exception error) {
                throw new IOException(Ui.Pick("硬件已应用，但无法保存下次启动的配置选择。", "Hardware applied but the selection could not be saved. ") + error.Message, error);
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
            Fail(Ui.Pick("Java 进程没有响应", "Java did not respond to ") + (reset ? Ui.Pick("重置", "Reset") : Ui.Pick("停止", "Stop")) + Ui.Pick("指令，已终止。点击「重新加载」后可重新初始化。", ". Process terminated. Reload before INIT."));
        }

        void ObserveProfile(Reply reply)
        {
            Models.Registered(reply.diagnostics==null ? null : reply.diagnostics.devices);
            profiles.RegistrationError = reply.errorCategory == "HARDWARE_REGISTRATION" &&
                (reply.diagnostics == null || reply.diagnostics.devices == null || reply.diagnostics.devices.Length == 0);
            profiles.Empty = profiles.Active == null || !profiles.RegistrationError && hubCount == 0 && reply.diagnostics != null &&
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
                diagnostics.Reset(Ui.Pick("初始化中", "Initializing"));
                dashboard.Clear();
                dashboard.Display(Ui.Pick("正在编译并初始化 ", "Compiling and initializing ") + Selected.name + "…");
                body = pads.Frame(command);
                if (Models.UsesGamePieces && Editor.Loaded) {
                    var json=new System.Web.Script.Serialization.JavaScriptSerializer();
                    var init=json.Deserialize<System.Collections.Generic.Dictionary<string,object>>(json.Serialize(body));
                    init["groundPieces"]=Editor.GroundPieces();
                    body=init;
                }
            } else if (command=="reset") {
                body = new { cmd=command, startPose=Editor.SavedStart };
            } else if (!autoStep && (command == "start" || command == "step")) body = pads.Frame(command);
            try {
                // Shared ball positions can invalidate a different model’s saved start.
                // Reject before calling INIT, leaving the session and editor available.
                if (command=="init" && Editor.HasLayout) {
                    var check=await current.FieldQuery(Editor.SavedStart,Editor.Bodies(),-1,null);
                    if (current!=client) return;
                    if (!check.legal || stopping) {
                        pending=null;
                        stopping=resetting=false;
                        if (!check.legal) {
                            string problem=Ui.Pick("当前机器人与场地布局冲突，请在场地编辑中调整初始位姿或球体。",
                                "The current robot conflicts with the layout. Adjust the start pose or balls in Field Editor.");
                            station.Report("FIELD",problem);
                            dashboard.Display(problem,true);
                        }
                        Controls();
                        CloseIfRequested();
                        return;
                    }
                }
                Reply reply = sample ?? await current.Send(command, body,
                    command == "step" || command == "start" ? dashboard.TakeInputs() : null,
                    command == "init" ? Selected.className : null, command == "init" ? Editor.SavedStart : null);
                if (current == client && command == "list" && !reply.rejected && reply.state != "ERROR")
                    await Models.Connect();
                if (current != client) return;
                pending = null;
                state = reply.state;
                Models.Update(reply);
                if (reply.hubCount.HasValue) hubCount = reply.hubCount;
                if (command == "init" && reply.profile != null)
                    hubCount = reply.profile.hubs == null ? 0 : reply.profile.hubs.Length;
                if (command == "list" || command == "reset" || command == "init" &&
                    (reply.profile != null || reply.errorCategory == "HARDWARE_REGISTRATION"))
                    ObserveProfile(reply);
                if (state == "ERROR" || reply.rejected) {
                    diagnostics.Render(reply);
                    string message = (String.IsNullOrEmpty(reply.stage) ? "" : "[" + reply.stage + "] ") +
                        (reply.error ?? Ui.Pick("运行失败。", "Run failed. ")) + Environment.NewLine + reply.stackTrace;
                    if (reply.rejected || reply.diagnostics != null && reply.diagnostics.reloadRequired) Disconnect();
                    Fail(message, reply.errorCategory, reply);
                    return;
                }
                if (command != "list" && Selected != null) {
                    var actual = reply.diagnostics == null ? null : reply.diagnostics.current;
                    if (actual == null || actual.className != Selected.className ||
                        actual.name != Selected.name || actual.kind != Selected.kind)
                        throw new InvalidDataException(Ui.Pick("Java Runtime 返回的程序与选择不一致。", "Java runtime returned a different OpMode."));
                }
                if (command == "list") {
                    diagnostics.Render(reply);
                    var entries = reply.opModes ?? new Mode[0];
                    loadingList = true;
                    modes.ItemsSource = entries;
                    station.ResetFilter();
                    var target = reply.diagnostics.current;
                    confirmed = target == null ? null : entries.Single(m => m.className == target.className && m.kind == target.kind && m.name == target.name);
                    modes.SelectedItem = confirmed;
                    loadingList = false;
                    ConfirmWorkspace();
                    station.Observe(reply.diagnostics);
                    dashboard.Select(Selected);
                    if (project == null) dashboard.Display("");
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
                    } else dashboard.Viewport.Update(reply.pose,reply.physics);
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
                Fail(error.Message + Ui.Pick("\n\n点击「重新加载」以重连运行环境。", "\n\nClick Reload to reconnect."));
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
            bool selectable = ready && !Active && !Editor.Open;
            var modelButton = (Button)Window.FindName("CurrentRobotModel");
            editField.IsEnabled = Editor.Open || (selectable && Connected && Editor.Loaded && modelButton.IsEnabled);
            editField.ToolTip = Active ? Ui.Pick("停止程序后可编辑场地", "Stop the OpMode before editing") : null;
            ((Button)Window.FindName("ModeToggle")).IsEnabled = !Editor.Open && ((Border)Window.FindName("ModePicker")).Visibility != Visibility.Visible;
            ((Button)Window.FindName("OpenStation")).IsEnabled = !Editor.Open;
            ((Border)Window.FindName("InputPanel")).Visibility = Editor.Open ? Visibility.Collapsed : Visibility.Visible;
            configure.IsEnabled = !Editor.Open && !busy && !stopping && !startQueued;
            ((TextBlock)Window.FindName("HardwareTitle")).Text = profiles.RegistrationError ? "Configuration Error" :
                profiles.Empty ? "No Robot Configuration" : Ui.Pick("等待硬件初始化", "Waiting for hardware");
            ((TextBlock)Window.FindName("HardwareHint")).Text = profiles.Empty || profiles.RegistrationError
                ? "Driver Station → Configure Robot" : Ui.Pick("初始化后显示电机、编码器与舵机数据", "Show motor, encoder and servo data after INIT");
            configStatus.Text = !Connected || pending == "list" ? Ui.Pick("未连接", "Disconnected") :
                pending == "apply" ? Ui.Pick("应用中", "Applying") : profiles.RegistrationError ? "Configuration Error" :
                profiles.Pending != null ? Ui.Pick("未应用 · 需确认", "Activation required") :
                profiles.Empty ? "Not Configured" : "Configured · " + hubCount + " Hub";
            configStatus.ToolTip = profiles.Pending != null ? Ui.Pick("待应用配置 · ", "Pending configuration · ") + profiles.Pending :
                (profiles.RegistrationError ? Ui.Pick("硬件注册失败", "Hardware registration failed") : Ui.Pick("当前配置 · ", "Current configuration · ") + profiles.Active);
            configStatus.Foreground = profiles.RegistrationError || profiles.Pending != null ? Brushes.LightSalmon : Brushes.White;
            modes.IsEnabled = selectable && modes.Items.Count > 0;
            UpdateStation();
            ((Button)Window.FindName("LanguageSwitch")).IsEnabled = ready && !Active;
            browse.IsEnabled = selectable;
            reload.IsEnabled = selectable && project != null;
            ((Button)Window.FindName("CloseProject")).IsEnabled = selectable && project != null;
            action.Content = Running ? (linear ? Ui.Pick("独立运行", "Independent") : paused ? Ui.Pick("继续", "Resume") : Ui.Pick("暂停", "Pause")) : state == "INIT" ? Ui.Pick("启动", "Start") : Ui.Pick("初始化", "Init");
            action.IsEnabled = CanInit || CanStart || (Running && Connected && !linear && !stopping && !busy);
            station.Commands(CanInit, CanStart, CanStop, CanReset && profiles.Pending == null);
            ((Button)Window.FindName("StationInit")).ToolTip = pending == "list" ? Ui.Pick("正在加载程序列表", "Loading OpModes") :
                !Connected ? Ui.Pick("请重新加载 Java Runtime", "Reload the Java runtime") : profiles.Active == null || profiles.Pending != null ? Ui.Pick("请在 Configure Robot 中激活配置", "Activate a configuration in Configure Robot") :
                !pads.Available ? Ui.Pick("请检查手柄与输入设置", "Check the input settings") : Selected == null ? Ui.Pick("项目中没有可选择的程序", "No selectable OpModes") :
                Selected.supported == false ? Selected.reason : Ui.Pick("编译并初始化 ", "Compile and initialize ") + Selected.className;
            step.IsEnabled = ready && Active && !linear && (!Running || paused);
            step.ToolTip = linear ? Ui.Pick("LinearOpMode 按独立线程执行，不支持暂停或单步。", "LinearOpMode runs on a separate thread and cannot pause or step.")
                : state == "INIT" ? Ui.Pick("切换到手动步进并调用一次 init_loop()", "Switch to manual stepping and call init_loop() once") : Ui.Pick("执行一次 loop()（20 ms）", "Run loop() once (20 ms)");
            stop.IsEnabled = CanStop;
            status.Text = resetting ? Ui.Pick("重置中", "Resetting") : stopping ? Ui.Pick("停止中", "Stopping") : pending == "list" ? Ui.Pick("加载中", "Loading") : pending == "init" ? Ui.Pick("初始化中", "Initializing")
                : pending == "select" ? Ui.Pick("选择中", "Selecting") : pending == "start" || startQueued ? Ui.Pick("启动中", "Starting") : state == "ERROR" ? Ui.Pick("出错", "Error")
                : Running ? (paused ? Ui.Pick("已暂停", "Paused") : Ui.Pick("运行中", "Running")) : state == "INIT" ? Ui.Pick("已初始化", "Initialized")
                : state == "STOPPED" ? Ui.Pick("已停止", "Stopped") : Selected == null ? Ui.Pick("无程序", "No OpModes")
                : Selected.supported == false ? Ui.Pick("暂不支持", "Unsupported") : Ui.Pick("就绪", "Ready");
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
                if (args.Length != 4 && args.Length != 5) throw new ArgumentException(Ui.Pick("请通过项目启动脚本运行 Studio。", "Start Studio using the project launcher."));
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
