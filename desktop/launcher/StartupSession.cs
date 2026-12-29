using Microsoft.Win32.SafeHandles;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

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

        readonly StringBuilder tail = new StringBuilder();
        readonly Action<string> stageCallback;
        readonly Action readyCallback;
        readonly string[] args;
        readonly string activation;
        string phase = "Checking environment...";
        string log;
        string logDirectory;
        string logError = "";
        FileStream logStream;
        StreamWriter logWriter;
        volatile bool rendered;

        internal bool Rendered { get { return rendered; } }
        internal string LogPath { get { return log; } }
        internal string LogDirectory { get { return logDirectory; } }

        internal StartupSession(string[] args, string activation, Action<string> stage, Action ready)
        {
            this.args = args ?? new string[0];
            this.activation = activation;
            stageCallback = stage ?? delegate { };
            readyCallback = ready ?? delegate { };
        }

        static string Redact(string text)
        {
            if (Regex.IsMatch(text, @"(?i)password|passwd|secret|token|authorization|api[_-]?key|bearer\s|picked up .*options"))
                return "[sensitive line omitted]";
            return text;
        }

        void OpenLog()
        {
            var failures = new List<string>();
            string configured = Environment.GetEnvironmentVariable("FTC_STUDIO_LOG_DIR");
            string local = String.IsNullOrEmpty(configured)
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    ShellIdentity.Name, "Logs")
                : Path.GetFullPath(configured);
            string temp = Path.Combine(Path.GetTempPath(), ShellIdentity.Name, "Logs");
            string projectLogs = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, ".build", "Logs");
            foreach (string directory in new[] { local, temp, projectLogs }) {
                if (String.IsNullOrEmpty(directory)) continue;
                try {
                    Directory.CreateDirectory(directory);
                    string candidate = Path.Combine(directory, DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + "-" +
                        Process.GetCurrentProcess().Id + ".log");
                    var stream = new FileStream(candidate, FileMode.Create, FileAccess.Write,
                        FileShare.ReadWrite | FileShare.Delete);
                    var writer = new StreamWriter(stream, new UTF8Encoding(false));
                    writer.AutoFlush = true;
                    log = candidate;
                    logDirectory = directory;
                    logStream = stream;
                    logWriter = writer;
                    if (!String.Equals(directory, local, StringComparison.OrdinalIgnoreCase))
                        Record("Primary log directory unavailable (" + String.Join("; ", failures.ToArray()) +
                            "); using " + directory);
                    Record("Startup log: " + candidate);
                    return;
                } catch (Exception error) {
                    failures.Add(directory + ": " + error.Message);
                }
            }
            logError = failures.Count == 0 ? "no writable log directory" : String.Join("; ", failures.ToArray());
            lock (tail) tail.AppendLine("Startup log unavailable: " + logError);
        }

        void CloseLog()
        {
            lock (tail) {
                try { if (logWriter != null) logWriter.Flush(); } catch (Exception) { }
                try { if (logWriter != null) logWriter.Dispose(); } catch (Exception) { }
                try { if (logStream != null) logStream.Dispose(); } catch (Exception) { }
                logWriter = null;
                logStream = null;
            }
        }

        void Record(string message)
        {
            if (message == null) return;
            lock (tail) {
                foreach (string line in message.Split('\n')) {
                    string entry = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  " + Redact(line.TrimEnd());
                    tail.AppendLine(entry);
                    if (tail.Length > 16000) tail.Remove(0, tail.Length - 16000);
                    if (logWriter == null) continue;
                    try {
                        logWriter.WriteLine(entry);
                        logWriter.Flush();
                    } catch (Exception error) {
                        logError = error.Message;
                        tail.AppendLine("Could not write startup log: " + error.Message);
                        try { logWriter.Dispose(); } catch (Exception) { }
                        try { if (logStream != null) logStream.Dispose(); } catch (Exception) { }
                        logWriter = null;
                        logStream = null;
                    }
                }
            }
        }

        void Stage(string message)
        {
            phase = message;
            Record("[stage] " + message);
            try { stageCallback(message); } catch (Exception) { }
        }

        internal string FailureTitle(Exception error)
        {
            if (rendered) return "Studio stopped unexpectedly";
            var failure = error as StartupFailureException;
            return failure == null ? "Initialization Failed" : StartupFailureException.Title(failure.Kind);
        }

        internal string Report(Exception error)
        {
            var report = new StringBuilder();
            report.AppendLine("Category: " + FailureTitle(error));
            report.AppendLine(error.Message);
            if (error.InnerException != null) report.AppendLine("Cause: " + error.InnerException.Message);
            report.AppendLine("Phase: " + phase);
            report.AppendLine("Log: " + (log ?? "unavailable"));
            if (!String.IsNullOrEmpty(logError)) report.AppendLine("Log status: " + logError);
            report.AppendLine();
            lock (tail) report.Append(tail);
            return report.ToString();
        }

        internal void ExportLog(string destination)
        {
            if (String.IsNullOrEmpty(destination))
                throw new InvalidOperationException("No export destination was selected.");
            string text = null;
            if (!String.IsNullOrEmpty(log) && File.Exists(log)) {
                try {
                    using (var stream = new FileStream(log, FileMode.Open, FileAccess.Read,
                        FileShare.ReadWrite | FileShare.Delete))
                    using (var reader = new StreamReader(stream, Encoding.UTF8))
                        text = reader.ReadToEnd();
                } catch (Exception) { text = null; }
            }
            if (text == null) {
                lock (tail) text = tail.ToString();
            }
            string folder = Path.GetDirectoryName(Path.GetFullPath(destination));
            if (!String.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
            File.WriteAllText(destination, text, new UTF8Encoding(false));
        }

        internal void OpenLogDirectory()
        {
            if (String.IsNullOrEmpty(logDirectory))
                throw new InvalidOperationException("No startup log folder is available. " + logError);
            Directory.CreateDirectory(logDirectory);
            Process.Start(new ProcessStartInfo { FileName = logDirectory, UseShellExecute = true });
        }

        internal void Run()
        {
            OpenLog();
            Record("Startup session: " + ShellIdentity.Name + " PID " + Process.GetCurrentProcess().Id +
                "; executable=" + AppDomain.CurrentDomain.BaseDirectory);
            try {
                using (var job = CreateJobObject(IntPtr.Zero, null)) {
                    var limits = new Limits { Flags = 0x2000 }; // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
                    if (job.IsInvalid || !SetInformationJobObject(job, 9, ref limits, Marshal.SizeOf(limits)))
                        throw new StartupFailureException(StartupFailureKind.InitializationFailed,
                            "Could not create the Windows job object: " + new Win32Exception().Message);
                    var bootstrap = new EnvironmentBootstrap(args, Record, Stage);
                    BootstrapResult result = bootstrap.Run();
                    Stage("Starting Studio...");
                    Record("Studio desktop: " + result.DesktopPath);
                    Record("Java: " + result.JavaPath);
                    RunStudio(job, result);
                    if (!rendered)
                        throw new StartupFailureException(StartupFailureKind.InitializationFailed,
                            "Studio closed before its first frame.");
                }
            } catch (Exception error) {
                Record(FailureTitle(error) + ": " + error);
                throw;
            } finally {
                CloseLog();
            }
        }

        void RunStudio(SafeFileHandle job, BootstrapResult result)
        {
            string arguments = CommandLine.Join(result.Arguments());
            var info = new ProcessStartInfo(result.DesktopPath, arguments) {
                WorkingDirectory = result.Root, CreateNoWindow = true, UseShellExecute = false,
                RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = new UTF8Encoding(false), StandardErrorEncoding = new UTF8Encoding(false)
            };
            info.EnvironmentVariables["FTC_STUDIO_SUPERVISED"] = activation;
            if (!String.IsNullOrEmpty(logDirectory))
                info.EnvironmentVariables["FTC_STUDIO_LOG_DIR"] = logDirectory;
            using (var child = new Process { StartInfo = info }) {
                child.OutputDataReceived += delegate(object sender, DataReceivedEventArgs eventArgs) {
                    HandleStudioLine(eventArgs.Data);
                };
                child.ErrorDataReceived += delegate(object sender, DataReceivedEventArgs eventArgs) {
                    if (eventArgs.Data != null) Record(eventArgs.Data);
                };
                try { child.Start(); }
                catch (Exception error) {
                    throw new StartupFailureException(StartupFailureKind.InitializationFailed,
                        "Could not start the Studio desktop process: " + error.Message, error);
                }
                try {
                    if (!AssignProcessToJobObject(job, child.Handle) && !child.HasExited) {
                        var failure = new Win32Exception();
                        try { child.Kill(); } catch (Exception) { }
                        throw new StartupFailureException(StartupFailureKind.InitializationFailed,
                            "Could not isolate Studio in a Windows job object: " + failure.Message);
                    }
                } catch (StartupFailureException) { throw; }
                catch (Exception error) {
                    throw new StartupFailureException(StartupFailureKind.InitializationFailed,
                        "Could not isolate Studio in a Windows job object: " + error.Message, error);
                }
                child.BeginOutputReadLine();
                child.BeginErrorReadLine();
                Record("Studio PID " + child.Id);
                var timer = Stopwatch.StartNew();
                while (!child.WaitForExit(200)) {
                    if (rendered) break;
                    if (timer.ElapsedMilliseconds >= 60000) {
                        try { child.Kill(); } catch (Exception) { }
                        throw new StartupFailureException(StartupFailureKind.InitializationFailed,
                            "Studio did not render its first frame within 60 seconds.");
                    }
                }
                child.WaitForExit(); // Drain both readers, also after an early exit.
                Record("Studio exit code " + child.ExitCode);
                if (child.ExitCode != 0)
                    throw new StartupFailureException(StartupFailureKind.InitializationFailed,
                        "Studio exited with code " + child.ExitCode + " during initialization. See the startup log for the program error.");
            }
        }

        void HandleStudioLine(string line)
        {
            if (line == null) return;
            Record(line);
            if (line.StartsWith("STAGE ", StringComparison.Ordinal)) {
                phase = line.Substring(6);
                try { stageCallback(phase); } catch (Exception) { }
            } else if (line == "READY" && !rendered) {
                rendered = true;
                try { readyCallback(); } catch (Exception) { }
            }
        }

        // Headless diagnostic path used by tests and support: performs the same environment
        // checks and builds as the GUI launcher, but does not open the WPF window or Studio.
        internal int PrepareOnly(TextWriter output)
        {
            OpenLog();
            try {
                Record("Prepare-only environment check requested.");
                var bootstrap = new EnvironmentBootstrap(args, Record, Stage);
                BootstrapResult result = bootstrap.Run();
                output.WriteLine("READY");
                output.WriteLine("root=" + result.Root);
                output.WriteLine("desktop=" + result.DesktopPath);
                output.WriteLine("java=" + result.JavaPath);
                output.WriteLine("classpath=" + result.Classpath);
                output.WriteLine("project=" + result.Project);
                output.WriteLine("config=" + result.Config);
                output.WriteLine("input=" + result.InputConfig);
                output.WriteLine("log=" + (log ?? ""));
                output.Flush();
                return 0;
            } catch (Exception error) {
                Record(FailureTitle(error) + ": " + error);
                output.WriteLine("ERROR " + FailureTitle(error));
                output.WriteLine(error.Message);
                output.WriteLine("log=" + (log ?? "unavailable"));
                output.Flush();
                return 1;
            } finally {
                CloseLog();
            }
        }
    }
}
