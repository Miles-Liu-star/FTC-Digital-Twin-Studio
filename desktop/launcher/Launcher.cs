using Microsoft.Win32;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media.Animation;

namespace Studio
{
    internal sealed class Launcher
    {
        readonly Window view;
        readonly TextBlock stage, problem;
        readonly TextBox details;
        readonly Button exportButton;
        readonly string[] args;
        readonly string activation;
        StartupSession currentSession;
        bool starting;

        T Find<T>(string name) where T : class { return (T)view.FindName(name); }

        Launcher(string[] args, string activation)
        {
            this.args = args;
            this.activation = activation;
            using (var source = typeof(Launcher).Assembly.GetManifestResourceStream("Splash.xaml"))
                view = (Window)XamlReader.Load(source);
            view.Language = XmlLanguage.GetLanguage(System.Globalization.CultureInfo.CurrentUICulture.IetfLanguageTag);
            view.Title = Find<TextBlock>("Product").Text = ShellIdentity.Name;
            view.Icon = Find<Image>("Logo").Source = Find<Image>("SmallLogo").Source = Brand.Logo;
            stage = Find<TextBlock>("Stage");
            problem = Find<TextBlock>("Problem");
            details = Find<TextBox>("Details");
            exportButton = Find<Button>("Export");
            Find<Button>("Retry").Click += delegate { Start(); };
            Find<Button>("Close").Click += delegate { view.Close(); };
            Find<Button>("Copy").Click += delegate {
                try { CopyText(details.Text); }
                catch (Exception e) { MessageBox.Show(view, e.Message, ShellIdentity.Name); }
            };
            Find<Button>("Logs").Click += delegate {
                try {
                    if (currentSession == null)
                        throw new InvalidOperationException("No startup session is available yet.");
                    currentSession.OpenLogDirectory();
                } catch (Exception e) { MessageBox.Show(view, e.Message, ShellIdentity.Name); }
            };
            exportButton.Click += delegate {
                try { ExportLog(); }
                catch (Exception e) { MessageBox.Show(view, e.Message, ShellIdentity.Name); }
            };
            view.Closed += delegate { Application.Current.Shutdown(1); };
        }

        static void CopyText(string text)
        {
            for (int attempt = 0; attempt < 5; attempt++) {
                try {
                    Clipboard.SetText(text);
                    return;
                } catch (Exception error) {
                    if (attempt == 4)
                        throw new InvalidOperationException(
                            "The clipboard is busy or access was denied. Try again.", error);
                    Thread.Sleep(50);
                }
            }
        }

        void ExportLog()
        {
            if (currentSession == null)
                throw new InvalidOperationException("No startup log is available.");
            string documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            var dialog = new SaveFileDialog {
                Title = "Save Startup Log",
                Filter = "Log files (*.log)|*.log|Text files (*.txt)|*.txt|All files (*.*)|*.*",
                DefaultExt = ".log",
                FileName = "FTC-Digital-Twin-Studio-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".log",
                InitialDirectory = Directory.Exists(documents)
                    ? documents : Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                OverwritePrompt = true
            };
            if (dialog.ShowDialog(view) != true) return;
            try {
                currentSession.ExportLog(dialog.FileName);
            } catch (UnauthorizedAccessException error) {
                throw new InvalidOperationException("Could not save the log to " + dialog.FileName +
                    ": access was denied. Choose a folder under Documents or Desktop.", error);
            } catch (IOException error) {
                throw new InvalidOperationException("Could not save the log to " + dialog.FileName +
                    ": " + error.Message, error);
            }
            MessageBox.Show(view, "Startup log saved to:" + Environment.NewLine + dialog.FileName,
                ShellIdentity.Name, MessageBoxButton.OK, MessageBoxImage.Information);
        }

        void Fade(double opacity, Action completed)
        {
            var animation = new DoubleAnimation(opacity, TimeSpan.FromMilliseconds(200)) {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
            };
            if (completed != null) animation.Completed += delegate { completed(); };
            view.BeginAnimation(Window.OpacityProperty, animation);
        }

        void Ready()
        {
            Fade(0, delegate {
                view.Hide();
                Find<StackPanel>("Loading").Visibility = Visibility.Collapsed;
            });
        }

        async void Start()
        {
            if (starting) return;
            starting = true;
            stage.Text = "Checking environment...";
            problem.Text = "Initialization Failed";
            view.ShowInTaskbar = false;
            Find<Grid>("Failure").Visibility = Visibility.Collapsed;
            Find<StackPanel>("Loading").Visibility = Visibility.Visible;
            view.Opacity = 0;
            view.Show();
            Fade(1, null);
            var session = new StartupSession(args, activation,
                text => view.Dispatcher.BeginInvoke(new Action(() => stage.Text = text)),
                () => view.Dispatcher.BeginInvoke(new Action(Ready)));
            currentSession = session;
            try {
                await Task.Run(new Action(session.Run));
                Application.Current.Shutdown();
            } catch (Exception error) {
                view.BeginAnimation(Window.OpacityProperty, null);
                view.Opacity = 1;
                Find<StackPanel>("Loading").Visibility = Visibility.Collapsed;
                Find<Grid>("Failure").Visibility = Visibility.Visible;
                problem.Text = session.FailureTitle(error);
                details.Text = session.Report(error);
                details.ScrollToEnd();
                view.ShowInTaskbar = true;
                view.Show();
                view.Activate();
            } finally {
                starting = false;
            }
        }

        static int RunPrepareOnly(string[] args)
        {
            var writer = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
            Console.SetOut(writer);
            var session = new StartupSession(args, "",
                text => { writer.WriteLine("STAGE " + text); writer.Flush(); },
                delegate { });
            try { return session.PrepareOnly(writer); }
            catch (Exception error) {
                try { Console.Error.WriteLine(error); } catch (Exception) { }
                return 1;
            }
        }

        [STAThread]
        static int Main(string[] args)
        {
            if (args.Any(a => String.Equals(a, "-PrepareOnly", StringComparison.OrdinalIgnoreCase))) {
                try {
                    return RunPrepareOnly(args.Where(a =>
                        !String.Equals(a, "-PrepareOnly", StringComparison.OrdinalIgnoreCase)).ToArray());
                } catch (Exception error) {
                    try { Console.Error.WriteLine(error); } catch (Exception) { }
                    return 1;
                }
            }
            try {
                ShellIdentity.Initialize();
                string key = AppDomain.CurrentDomain.BaseDirectory.ToUpperInvariant().GetHashCode().ToString("X8");
                string activation = @"Local\" + ShellIdentity.AppId + "." + key;
                bool owner;
                // Let Setup and Uninstall detect a running installed copy without
                // blocking a developer build in another folder.
                using (var installed = File.Exists(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "app", "studio.install"))
                    ? new Mutex(false, @"Local\" + ShellIdentity.AppId + ".Installed") : null)
                using (var signal = new EventWaitHandle(false, EventResetMode.AutoReset, activation, out owner)) {
                    if (!owner) { signal.Set(); return 0; }
                    Brand.InitializeLanguage();
                    var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                    var launcher = new Launcher(args, activation);
                    app.Startup += delegate { launcher.Start(); };
                    return app.Run();
                }
            } catch (Exception e) {
                MessageBox.Show(e.Message, ShellIdentity.Name, MessageBoxButton.OK, MessageBoxImage.Error);
                return 1;
            }
        }
    }
}
