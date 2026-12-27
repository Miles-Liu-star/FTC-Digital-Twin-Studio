using Microsoft.Win32.SafeHandles;
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace Studio
{
    // One unnamed Windows job per attempt. Only our direct children and their descendants
    // belong to it. Closing the last handle also covers timeouts and abnormal launcher exit.
    internal sealed class StartupSession
    {
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern SafeFileHandle CreateJobObject(IntPtr attributes, string name);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool SetInformationJobObject(SafeFileHandle job, int infoClass, ref Limits limits, int length);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool AssignProcessToJobObject(SafeFileHandle job, IntPtr process);

        // JOBOBJECT_EXTENDED_LIMIT_INFORMATION on the x64 target.
        [StructLayout(LayoutKind.Explicit, Size = 144)]
        struct Limits { [FieldOffset(16)] public uint Flags; }

        internal static readonly string DirectoryPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), ShellIdentity.Name, "Logs");
        readonly string root = AppDomain.CurrentDomain.BaseDirectory;
        readonly StringBuilder tail = new StringBuilder();
        readonly Action<string> stage;
        readonly Action ready;
        readonly string[] args;
        readonly string activation;
        string phase = "Checking environment...";
        string log;
        string[] desktop;
        volatile bool rendered;
        internal bool Rendered { get { return rendered; } }

        internal StartupSession(string[] args, string activation, Action<string> stage, Action ready)
        {
            this.args = args;
            this.activation = activation;
            this.stage = stage;
            this.ready = ready;
        }

        static string Redact(string text)
        {
            if (Regex.IsMatch(text, @"(?i)password|passwd|secret|token|authorization|api[_-]?key|bearer\s|picked up .*options"))
                return "[sensitive line omitted]";
            return text;
        }

        void Record(string message)
        {
            lock (tail) {
                foreach (string line in message.Split('\n')) {
                    string entry = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  " + Redact(line.TrimEnd());
                    tail.AppendLine(entry);
                    if (tail.Length > 12000) tail.Remove(0, tail.Length - 12000);
                    if (log == null) continue;
                    try { File.AppendAllText(log, entry + Environment.NewLine, Encoding.UTF8); }
                    catch (Exception) { log = null; tail.AppendLine("Could not write startup log."); }
                }
            }
        }

        internal string Report(Exception error)
        {
            Record(error.Message);
            lock (tail) return phase + Environment.NewLine + tail;
        }

        static string Quote(string path)
        {
            if (path.Contains("\"")) throw new ArgumentException("Unexpected double quote in path.");
            return "\"" + path + new string('\\', path.Length - path.TrimEnd('\\').Length) + "\"";
        }

        string Options()
        {
            var options = new StringBuilder("-NoLogo -NoProfile -NonInteractive ");
            // Match Studio.cmd's process-only RemoteSigned default on unconfigured Windows
            // PowerShell. Leave explicit user/machine/process policies alone. GPO always wins.
            const string policy = @"\SOFTWARE\Microsoft\PowerShell\1\ShellIds\Microsoft.PowerShell";
            if (String.IsNullOrEmpty(Environment.GetEnvironmentVariable("PSExecutionPolicyPreference")) &&
                Microsoft.Win32.Registry.GetValue("HKEY_CURRENT_USER" + policy, "ExecutionPolicy", null) == null &&
                Microsoft.Win32.Registry.GetValue("HKEY_LOCAL_MACHINE" + policy, "ExecutionPolicy", null) == null)
                options.Append("-ExecutionPolicy RemoteSigned ");
            options.Append("-File ");
            options.Append(Quote(Path.Combine(root, "studio.ps1"))).Append(" -GuiStartup");
            for (int i = 0; i < args.Length; i++) {
                if (String.Equals(args[i], "-Fetch", StringComparison.OrdinalIgnoreCase)) {
                    options.Append(" -Fetch");
                    continue;
                }
                if (!Regex.IsMatch(args[i], @"^-(Project|Jdk|AndroidSdk|Config|InputConfig|Mode)$", RegexOptions.IgnoreCase)
                        || i + 1 == args.Length)
                    throw new ArgumentException("Expected a Desktop option and its value. Use Studio.cmd for other modes.");
                options.Append(" ").Append(args[i]).Append(" ").Append(Quote(args[++i]));
            }
            return options.ToString();
        }

        void Output(string line, bool preparing)
        {
            if (line == null) return;
            if (preparing && line.StartsWith("DESKTOP ", StringComparison.Ordinal)) {
                // Never echo the classpath or command line into the diagnostic log.
                try { desktop = new JavaScriptSerializer().Deserialize<string[]>(line.Substring(8)); }
                catch (Exception) { Record("Invalid desktop startup response."); }
                return;
            }
            Record(line);
            if (line.StartsWith("STAGE ", StringComparison.Ordinal)) {
                phase = line.Substring(6);
                stage(phase);
            } else if (!preparing && line == "READY" && !rendered) {
                rendered = true;
                ready();
            }
        }

        void RunChild(SafeFileHandle job, string exe, string arguments, bool preparing)
        {
            var info = new ProcessStartInfo(exe, arguments) {
                WorkingDirectory = root, CreateNoWindow = true, UseShellExecute = false,
                RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
            };
            if (!preparing) info.EnvironmentVariables["FTC_STUDIO_SUPERVISED"] = activation;
            using (var child = new Process { StartInfo = info }) {
                child.OutputDataReceived += (s,e) => Output(e.Data, preparing);
                child.ErrorDataReceived += (s,e) => { if (e.Data != null) Record(e.Data); };
                child.Start();
                if (!AssignProcessToJobObject(job, child.Handle) && !child.HasExited) {
                    var failure = new Win32Exception();
                    child.Kill();
                    throw failure;
                }
                child.BeginOutputReadLine();
                child.BeginErrorReadLine();
                string name = Path.GetFileName(exe);
                Record(name + " PID " + child.Id);
                int timeout = preparing ? 180000 : 60000;
                var timer = Stopwatch.StartNew();
                while (!child.WaitForExit(200)) {
                    if (rendered) break;
                    if (timer.ElapsedMilliseconds >= timeout)
                        throw new TimeoutException(name + " timed out after " + timeout / 1000 + " seconds.");
                }
                child.WaitForExit(); // Drain both readers, also after an early exit.
                Record(name + " exit code " + child.ExitCode);
                if (child.ExitCode != 0) throw new InvalidOperationException(name + " failed (exit " + child.ExitCode + ").");
            }
        }

        internal void Run()
        {
            try {
                Directory.CreateDirectory(DirectoryPath);
                log = Path.Combine(DirectoryPath, DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + "-" +
                    Process.GetCurrentProcess().Id + ".log");
            } catch (Exception e) { Record("Startup log unavailable: " + e.Message); }
            Record(phase);
            using (var job = CreateJobObject(IntPtr.Zero, null)) {
                var limits = new Limits { Flags = 0x2000 }; // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
                if (job.IsInvalid || !SetInformationJobObject(job, 9, ref limits, Marshal.SizeOf(limits)))
                    throw new Win32Exception();
                string shell = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
                RunChild(job, shell, Options(), true);
                if (desktop == null || desktop.Length != 6 ||
                    !Regex.IsMatch(Path.GetFileName(desktop[0]), @"^Studio(-\d+)?\.exe$") ||
                    !String.Equals(Path.GetDirectoryName(desktop[0]), Path.Combine(root, ".build"), StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Missing or invalid desktop path and startup parameters.");
                Output("STAGE Starting Studio...", false);
                RunChild(job, desktop[0], String.Join(" ", desktop.Skip(1).Select(Quote)), false);
                if (!rendered) throw new InvalidOperationException("Studio closed before its first frame.");
            }
        }
    }
}
