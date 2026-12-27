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
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace Studio
{
    internal sealed class StudioWindow
    {
        public readonly Window Window;
        readonly string java, classpath, config;
        string project;
        readonly Button action, step, stop, browse, reload, export;
        readonly ComboBox modes;
        readonly TextBlock status, projectName;
        readonly Border statusBox;
        readonly Gamepads pads;
        readonly Dashboard dashboard;
        readonly SystemDiagnostics diagnostics;

        RuntimeClient client;
        string state = "IDLE";
        string pending;
        bool paused, stopping, closeRequested, linear, startQueued;
        int stopSequence;
        readonly Stopwatch clock = Stopwatch.StartNew();
        readonly DispatcherTimer timer = new DispatcherTimer();
        long nextStep, nextRender;

        Mode Selected { get { return (Mode)modes.SelectedItem; } }
        bool Running { get { return state == "RUNNING"; } }
        bool Active { get { return Running || state == "INIT"; } }
        bool AutoAdvance { get { return Active && (linear || (Running && !paused)); } }

        bool starting;

        public StudioWindow(string[] args, bool supervised = false)
        {
            starting = supervised;
            java = args[0]; classpath = args[1]; project = args[2]; config = args[3];
            using (var xaml = Assembly.GetExecutingAssembly().GetManifestResourceStream("Main.xaml"))
                Window = (Window)XamlReader.Load(xaml);
            Window.Icon = Brand.Logo;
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
            var profile = (TextBlock)Window.FindName("Profile");
            profile.Text = Path.GetFileNameWithoutExtension(config) + "  ·  虚拟台架 / 未标定";
            profile.ToolTip = config;
            dashboard = new Dashboard(Window);
            diagnostics = new SystemDiagnostics(Window, config);
            if (starting) Console.WriteLine("STAGE Initializing input devices...");
            pads = new Gamepads(Window, args.Length >= 5 ? args[4] : Path.Combine("config", "input.json"));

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
                    Description = "选择可信的 FTC 工程根目录（包含 TeamCode）"
                }) {
                    if (picker.ShowDialog() != Forms.DialogResult.OK) return;
                    project = picker.SelectedPath;
                    Reload();
                }
            };
            modes.SelectionChanged += delegate { dashboard.Select(Selected); Controls(); };
            action.Click += delegate {
                if (Running) {
                    if (linear) return;
                    paused = !paused;
                    nextStep = clock.ElapsedMilliseconds;
                    if (paused) timer.Stop(); else timer.Start();
                    Controls();
                } else if (state == "INIT" && linear && pending == "step") {
                    // Finish the in-flight INIT sample before sending START on the same pipe.
                    startQueued = true;
                    Controls();
                } else Request(state == "INIT" ? "start" : "init");
            };
            step.Click += delegate { Request("step"); };
            stop.Click += delegate { Stop(); };

            // Track deadlines against elapsed wall time, not response time. Never
            // queue steps when the JVM is busy or replay a backlog after a stall.
            timer.Interval = TimeSpan.FromMilliseconds(5);
            timer.Tick += delegate {
                long now = clock.ElapsedMilliseconds;
                if (!AutoAdvance || stopping || pending != null || now < nextStep) return;
                nextStep = Math.Max(nextStep + 20, now - 20);
                Request("step");
            };
        }

        internal void SaveReplay(string path)
        {
            if (!export.IsEnabled) throw new InvalidOperationException("请先停止运行。");
            client.Recording.Save(path);
        }

        void Reload()
        {
            Disconnect();
            projectName.Text = new DirectoryInfo(project).Name;
            projectName.ToolTip = project;
            modes.ItemsSource = null;
            dashboard.Select(null);
            dashboard.Display("正在读取 TeamCode…");
            state = "IDLE";
            linear = false;
            diagnostics.Reset(state);
            try {
                if (starting) Console.WriteLine("STAGE Starting Java runtime and reading TeamCode...");
                client = new RuntimeClient(java, classpath, project, config);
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

        void Fail(string message)
        {
            if (starting) {
                Console.Error.WriteLine(message);
                Disconnect();
                Application.Current.Shutdown(1);
                return;
            }
            state = "ERROR";
            stopping = paused = startQueued = false;
            timer.Stop();
            pads.Clear();
            dashboard.Clear();
            dashboard.Display(message, true);
            diagnostics.Fail(message, client == null);
            Controls();
            CloseIfRequested();
        }

        async void Stop()
        {
            if (stopping) return;
            var current = client;
            int sequence = ++stopSequence;
            stopping = true;
            startQueued = false;
            timer.Stop();
            pads.Clear();
            Controls();
            if (pending == null) Request("stop");
            await Task.Delay(1200);
            if (client != current || !stopping || sequence != stopSequence) return;
            Disconnect();
            Fail("Java 进程没有响应停止指令，已终止。点击「重新加载」后可重新初始化。");
        }

        async void Request(string command)
        {
            if (client == null || pending != null) return;
            var current = client;
            pending = command;
            bool autoStep = command == "step" && AutoAdvance;
            if (!autoStep) Controls();
            object body = new { cmd = command };
            if (command == "init") {
                diagnostics.Reset("初始化中");
                dashboard.Clear();
                dashboard.Display("正在编译并初始化 " + Selected.name + "…");
                body = new { cmd = command, className = Selected.className };
            } else if (command == "start" || command == "step") body = pads.Frame(command);
            try {
                Reply reply = await current.Send(command, body);
                if (current != client) return;
                pending = null;
                state = reply.state;
                if (state == "ERROR") {
                    diagnostics.Render(reply);
                    Fail(reply.error ?? "运行失败。");
                    return;
                }
                if (command == "list") {
                    diagnostics.Render(reply);
                    var entries = reply.opModes ?? new Mode[0];
                    modes.ItemsSource = entries;
                    modes.SelectedItem = entries.FirstOrDefault(m => m.supported != false && m.kind == "TeleOp")
                        ?? entries.FirstOrDefault(m => m.supported != false) ?? entries.FirstOrDefault();
                    dashboard.Select(Selected);
                } else {
                    linear = reply.linear;
                    var now = clock.ElapsedMilliseconds;
                    if (!autoStep || !AutoAdvance || now >= nextRender) {
                        dashboard.Render(reply);
                        diagnostics.Render(reply);
                        nextRender = now + 80;
                    }
                    if ((command == "start" || command == "init") && AutoAdvance && !stopping) {
                        nextStep = now + 20;
                        timer.Start();
                    }
                }
                if (!Active) {
                    timer.Stop();
                    pads.Clear();
                    stopping = paused = startQueued = false;
                    CloseIfRequested();
                } else if (stopping && command != "stop") {
                    Request("stop");
                    return;
                } else if (startQueued && state == "INIT") {
                    startQueued = false;
                    Request("start");
                    return;
                }
                if (!autoStep || !AutoAdvance) Controls();
                if (starting && command == "list") {
                    Console.WriteLine("STAGE Opening Studio...");
                    Window.Show();
                }
            } catch (Exception error) {
                if (client != current) return;
                Disconnect();
                Fail(error.Message + "\n\n点击「重新加载」以重连运行环境。");
            }
        }

        void Controls()
        {
            bool ready = pending == null && !stopping;
            bool busy = pending != null && pending != "step";
            bool selectable = ready && !Active;
            modes.IsEnabled = selectable && modes.Items.Count > 0;
            browse.IsEnabled = reload.IsEnabled = selectable;
            bool recorded = ready && state == "STOPPED" && client != null && client.Recording != null;
            bool full = recorded && client.Recording.Full;
            export.IsEnabled = recorded && !full;
            export.Content = full ? "回放超限" : "导出回放";
            export.ToolTip = linear ? "LinearOpMode 线程独立执行，无法确定性回放。"
                : full ? "本次记录超过 64 MiB，无法导出完整回放。"
                : "停止后可导出输入、硬件状态及遥测。重新加载或初始化会清除本次记录。";
            action.Content = Running ? (linear ? "独立运行" : paused ? "继续" : "暂停") : state == "INIT" ? "启动" : "初始化";
            action.IsEnabled = !stopping && !busy && !startQueued && !(Running && linear)
                && client != null && Selected != null && Selected.supported != false && (ready || AutoAdvance);
            step.IsEnabled = ready && Active && !linear && (!Running || paused);
            step.ToolTip = linear ? "LinearOpMode 按独立线程执行，不支持暂停或单步。"
                : state == "INIT" ? "调用一次 init_loop()" : "执行一次 loop()（20 ms）";
            stop.IsEnabled = !stopping && (Active || busy);
            status.Text = stopping ? "停止中" : pending == "list" ? "加载中" : pending == "init" ? "初始化中"
                : pending == "start" || startQueued ? "启动中" : state == "ERROR" ? "出错"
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
