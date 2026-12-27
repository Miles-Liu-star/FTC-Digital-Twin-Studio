using System;
using System.Diagnostics;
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
        readonly TextBlock stage;
        readonly TextBox details;
        readonly string[] args;
        readonly string activation;

        T Find<T>(string name) where T : class { return (T)view.FindName(name); }

        Launcher(string[] args, string activation)
        {
            this.args = args;
            this.activation = activation;
            using (var source = typeof(Launcher).Assembly.GetManifestResourceStream("Splash.xaml"))
                view = (Window)XamlReader.Load(source);
            view.Title = Find<TextBlock>("Product").Text = ShellIdentity.Name;
            view.Icon = Find<Image>("Logo").Source = Find<Image>("SmallLogo").Source = Brand.Logo;
            stage = Find<TextBlock>("Stage");
            details = Find<TextBox>("Details");
            Find<Button>("Retry").Click += delegate { Start(); };
            Find<Button>("Close").Click += delegate { view.Close(); };
            Find<Button>("Copy").Click += delegate {
                try { Clipboard.SetText(details.Text); }
                catch (Exception e) { MessageBox.Show(view, e.Message, ShellIdentity.Name); }
            };
            Find<Button>("Logs").Click += delegate {
                try { Process.Start(new ProcessStartInfo(StartupSession.DirectoryPath) { UseShellExecute = true }); }
                catch (Exception e) { MessageBox.Show(view, e.Message, ShellIdentity.Name); }
            };
            view.Closed += delegate { Application.Current.Shutdown(1); };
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
            stage.Text = "Checking environment...";
            view.ShowInTaskbar = false;
            Find<Grid>("Failure").Visibility = Visibility.Collapsed;
            Find<StackPanel>("Loading").Visibility = Visibility.Visible;
            view.Opacity = 0;
            view.Show();
            Fade(1, null);
            var session = new StartupSession(args, activation,
                text => view.Dispatcher.BeginInvoke(new Action(() => stage.Text = text)),
                () => view.Dispatcher.BeginInvoke(new Action(Ready)));
            try {
                await Task.Run(new Action(session.Run));
                Application.Current.Shutdown();
            } catch (Exception error) {
                view.BeginAnimation(Window.OpacityProperty, null);
                view.Opacity = 1;
                Find<StackPanel>("Loading").Visibility = Visibility.Collapsed;
                Find<Grid>("Failure").Visibility = Visibility.Visible;
                Find<TextBlock>("Problem").Text = session.Rendered ? "Studio stopped unexpectedly" : "Studio could not start";
                details.Text = session.Report(error);
                details.ScrollToEnd();
                view.ShowInTaskbar = true;
                view.Show();
                view.Activate();
            }
        }

        [STAThread]
        static int Main(string[] args)
        {
            try {
                ShellIdentity.Initialize();
                string key = AppDomain.CurrentDomain.BaseDirectory.ToUpperInvariant().GetHashCode().ToString("X8");
                string activation = @"Local\" + ShellIdentity.AppId + "." + key;
                bool owner;
                using (var signal = new EventWaitHandle(false, EventResetMode.AutoReset, activation, out owner)) {
                    if (!owner) { signal.Set(); return 0; }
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
