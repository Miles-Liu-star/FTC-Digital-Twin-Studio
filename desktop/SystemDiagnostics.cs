using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Studio
{
    internal sealed class Registration
    {
        public string id { get; set; }
        public string name { get; set; }
        public string type { get; set; }
        public string hub { get; set; }
        public int? port { get; set; }
        public string implementation { get; set; }
        public int? bus { get; set; }
        public int? address { get; set; }
        public string support { get; set; }
        public string status { get; set; }
        public string reason { get; set; }

        public string HubPort { get { return (hub ?? "—") + " / " + (port.HasValue ? port.ToString() : "—") + (bus.HasValue && address.HasValue ? " · Bus " + bus + " · 0x" + address.Value.ToString("X2") : ""); } }
        public Visibility ReasonVisibility { get { return String.IsNullOrEmpty(reason) ? Visibility.Collapsed : Visibility.Visible; } }

        public bool Matches(Registration other)
        {
            return id == other.id && name == other.name && type == other.type && hub == other.hub &&
                bus == other.bus && address == other.address && support == other.support &&
                port == other.port && implementation == other.implementation && status == other.status && reason == other.reason;
        }
    }

    internal sealed class RuntimeDiagnostics
    {
        public string controller { get; set; }
        public Mode current { get; set; }
        public string lifecycle { get; set; }
        public double duration { get; set; }
        public bool reloadRequired { get; set; }
        public string thread { get; set; }
        public string config { get; set; }
        public long? telemetrySequence { get; set; }
        public double? telemetryTime { get; set; }
        public int? unsupportedCount { get; set; }
        public Registration[] devices { get; set; }
    }

    // The same reply supplies the telemetry pane and its publication counters.
    // Never infer a new publication from a rendered frame or a changed text value.
    internal sealed class SystemDiagnostics
    {
        readonly TextBlock controller, mode, thread, hardware, telemetry, unsupported, config, connection;
        readonly TextBox error;
        readonly ItemsControl registry;
        string profile;
        Registration[] rows;

        public SystemDiagnostics(Window window, string path)
        {
            profile = path;
            controller = (TextBlock)window.FindName("ControllerState");
            mode = (TextBlock)window.FindName("ModeState");
            thread = (TextBlock)window.FindName("ThreadState");
            hardware = (TextBlock)window.FindName("RegistryState");
            telemetry = (TextBlock)window.FindName("TelemetryState");
            unsupported = (TextBlock)window.FindName("UnsupportedCount");
            config = (TextBlock)window.FindName("DiagnosticConfig");
            connection = (TextBlock)window.FindName("Connection");
            error = (TextBox)window.FindName("RuntimeError");
            registry = (ItemsControl)window.FindName("Registry");

        }

        public void Reset(string state)
        {
            mode.Text = state;
            controller.Text = thread.Text = hardware.Text = telemetry.Text = unsupported.Text = "—";
            config.Text = profile;
            connection.Text = "等待 Java 响应";
            connection.Foreground = Brushes.SteelBlue;
            error.Text = "";
            error.Visibility = Visibility.Collapsed;
            rows = null;
            registry.ItemsSource = null;
        }

        public void Fail(string message, bool disconnected)
        {
            mode.Text = "ERROR";
            connection.Text = disconnected ? "Java 通信中断" : "Java 已返回错误";
            connection.Foreground = Brushes.Firebrick;
            error.Text = message;
            error.Visibility = Visibility.Visible;
            if (disconnected) controller.Text = thread.Text = "失去连接";
        }

        public void Render(Reply reply)
        {
            mode.Text = reply.state;
            if (reply.state != "ERROR") {
                error.Text = "";
                error.Visibility = Visibility.Collapsed;
            }
            connection.Text = "Java 通信正常";
            var d = reply.diagnostics;
            if (d == null) {
                if (reply.state == "ERROR") {
                    controller.Text = thread.Text = "—";
                    if (rows != null) hardware.Text = "上次快照";
                }
                return;
            }
            controller.Text = d.controller ?? "—";
            thread.Text = d.thread ?? "—";
            profile = d.config ?? profile;
            config.Text = profile;
            unsupported.Text = d.unsupportedCount.HasValue ? d.unsupportedCount.ToString() : "—";
            telemetry.Text = !d.telemetrySequence.HasValue ? "—" : d.telemetrySequence == 0 ? "尚未发布" :
                "#" + d.telemetrySequence + "  /  " + (d.telemetryTime.HasValue ? d.telemetryTime.Value.ToString("F3") + " s" : "—");
            // A failed lookup can produce an issue row without a registered ID.
            // Keep the existing controls and scroll position while the registry is unchanged.
            var next = d.devices;
            if (reply.errorCategory == "HARDWARE_REGISTRATION" && (next == null || next.Length == 0)) {
                hardware.Text = "注册失败";
                hardware.Foreground = Brushes.Firebrick;
                rows = null;
                registry.ItemsSource = null;
                return;
            }
            if (next == null || (rows != null && rows.Length == next.Length &&
                rows.Zip(next, (a, b) => a.Matches(b)).All(ok => ok))) return;
            rows = next;
            registry.ItemsSource = rows;
            int count = rows.Count(r => !String.IsNullOrEmpty(r.id) && r.status != "CONFIG_ONLY");
            int ready = rows.Count(r => !String.IsNullOrEmpty(r.id) && r.status == "READY");
            int issues = rows.Count(r => r.status == "ERROR" || r.status == "NOT_CONFIGURED");
            hardware.Text = count + " 注册   " + ready + " 就绪" + (issues == 0 ? "" : "   " + issues + " 异常");
            hardware.Foreground = issues == 0 ? Brushes.MidnightBlue : Brushes.Firebrick;
        }
    }
}
