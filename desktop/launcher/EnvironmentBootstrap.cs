using Microsoft.Win32;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace Studio
{
    internal enum StartupFailureKind
    {
        RuntimeMissing,
        RuntimeVersionMismatch,
        SdkAdapterMissing,
        AndroidSdkMissing,
        ConfigurationMissing,
        PermissionDenied,
        BuildFailed,
        InitializationFailed
    }

    internal sealed class StartupFailureException : Exception
    {
        internal StartupFailureKind Kind { get; private set; }

        internal StartupFailureException(StartupFailureKind kind, string message) : base(message)
        {
            Kind = kind;
        }

        internal StartupFailureException(StartupFailureKind kind, string message, Exception inner) : base(message, inner)
        {
            Kind = kind;
        }

        internal static string Title(StartupFailureKind kind)
        {
            switch (kind) {
                case StartupFailureKind.RuntimeMissing: return "Runtime Missing";
                case StartupFailureKind.RuntimeVersionMismatch: return "Runtime Version Mismatch";
                case StartupFailureKind.SdkAdapterMissing: return "SDK Adapter Missing";
                case StartupFailureKind.AndroidSdkMissing: return "Android SDK Missing";
                case StartupFailureKind.ConfigurationMissing: return "Configuration Missing";
                case StartupFailureKind.PermissionDenied: return "Permission Denied";
                case StartupFailureKind.BuildFailed: return "Build Failed";
                default: return "Initialization Failed";
            }
        }
    }

    internal sealed class LauncherOptions
    {
        internal string Project, Jdk, AndroidSdk, Config, InputConfig;
        internal bool Fetch;

        internal static LauncherOptions Parse(string[] args, string root)
        {
            var options = new LauncherOptions();
            for (int i = 0; i < args.Length; i++) {
                string arg = args[i];
                if (String.Equals(arg, "-Fetch", StringComparison.OrdinalIgnoreCase)) {
                    options.Fetch = true;
                    continue;
                }
                string name = arg.ToLowerInvariant();
                if (name != "-project" && name != "-jdk" && name != "-androidsdk" &&
                    name != "-config" && name != "-inputconfig" && name != "-mode") {
                    throw new StartupFailureException(StartupFailureKind.InitializationFailed,
                        "Unsupported launcher argument: " + arg + Environment.NewLine +
                        "Supported: -Project <dir>, -Config <file>, -InputConfig <file>, -Jdk <dir>, -AndroidSdk <dir>, -Fetch.");
                }
                if (i + 1 >= args.Length)
                    throw new StartupFailureException(StartupFailureKind.InitializationFailed, "Missing value after " + arg + ".");
                string value = args[++i];
                switch (name) {
                    case "-project": options.Project = ResolvePath(root, value); break;
                    case "-jdk": options.Jdk = ResolvePath(root, value); break;
                    case "-androidsdk": options.AndroidSdk = ResolvePath(root, value); break;
                    case "-config": options.Config = ResolvePath(root, value); break;
                    case "-inputconfig": options.InputConfig = ResolvePath(root, value); break;
                    case "-mode":
                        if (!String.Equals(value, "Desktop", StringComparison.OrdinalIgnoreCase))
                            throw new StartupFailureException(StartupFailureKind.InitializationFailed,
                                "The GUI launcher supports Desktop mode only. Use Studio.cmd for mode '" + value + "'.");
                        break;
                }
            }
            return options;
        }

        internal static string ResolvePath(string root, string value)
        {
            if (String.IsNullOrEmpty(value)) return value;
            try {
                return Path.GetFullPath(Path.IsPathRooted(value) ? value : Path.Combine(root, value));
            } catch (Exception error) {
                throw new StartupFailureException(StartupFailureKind.ConfigurationMissing,
                    "Invalid path '" + value + "': " + error.Message, error);
            }
        }
    }

    internal sealed class BootstrapResult
    {
        internal string Root, DesktopPath, JavaPath, Classpath, Project, Config, InputConfig;

        internal string[] Arguments()
        {
            return new[] { JavaPath, Classpath, Project, Config, InputConfig };
        }
    }

    internal sealed class JdkInfo
    {
        internal string Root, Java, Javac;
        internal int Major;
    }

    internal sealed class JdkProbe
    {
        internal string Root, Java, Javac, Error;
        internal int Major;
        internal bool Valid
        {
            get { return Error == null && Major >= 17 && Java != null && Javac != null; }
        }
        internal bool TooOld { get { return Major > 0 && Major < 17; } }
    }

    internal static class CommandLine
    {
        internal static string Join(IEnumerable<string> values)
        {
            return String.Join(" ", values.Select(Quote).ToArray());
        }

        internal static string Quote(string value)
        {
            if (String.IsNullOrEmpty(value)) return "\"\"";
            if (value.IndexOfAny(new[] { ' ', '\t', '"' }) < 0) return value;
            var result = new StringBuilder("\"");
            int backslashes = 0;
            foreach (char c in value) {
                if (c == '\\') {
                    backslashes++;
                    continue;
                }
                if (c == '"') {
                    result.Append('\\', backslashes * 2 + 1);
                    result.Append('"');
                    backslashes = 0;
                    continue;
                }
                result.Append('\\', backslashes);
                backslashes = 0;
                result.Append(c);
            }
            result.Append('\\', backslashes * 2);
            result.Append('"');
            return result.ToString();
        }
    }

    // Native environment validation and build pipeline used by the standalone GUI launcher.
    // Developer modes in studio.ps1 stay available; the GUI no longer invokes PowerShell.
    internal sealed class EnvironmentBootstrap
    {
        const string SdkVersion = "12.0.0";
        const string SdlZipHash = "FB620C8A98F66AC46A9C9A4EA486C53EAE82C5BBE1625CF55E87FD96E7A00D04";
        const string SdlDllHash = "55F17C87B32E07EF46365D604131C063014E4E47CE58DA9EC061720DDFB90D82";
        const string SdlUrl = "https://github.com/libsdl-org/SDL/releases/download/release-3.2.28/SDL3-3.2.28-win32-x64.zip";
        readonly string[] args;
        readonly Action<string> log;
        readonly Action<string> stage;
        readonly JavaScriptSerializer json = new JavaScriptSerializer();
        string root, build;

        internal EnvironmentBootstrap(string[] args, Action<string> log, Action<string> stage)
        {
            this.args = args ?? new string[0];
            this.log = log ?? delegate { };
            this.stage = stage ?? delegate { };
        }

        void Log(string message) { if (!String.IsNullOrEmpty(message)) log(message); }
        void Stage(string message) { if (stage != null) stage(message); }

        internal static string LocateRoot()
        {
            string configured = Environment.GetEnvironmentVariable("FTC_STUDIO_ROOT");
            if (!String.IsNullOrEmpty(configured)) {
                string full;
                try { full = Path.GetFullPath(configured); }
                catch (Exception error) {
                    throw new StartupFailureException(StartupFailureKind.InitializationFailed,
                        "FTC_STUDIO_ROOT is not a valid path: " + error.Message, error);
                }
                if (!IsRoot(full))
                    throw new StartupFailureException(StartupFailureKind.InitializationFailed,
                        "FTC_STUDIO_ROOT does not contain the Studio project files: " + full);
                return full;
            }
            var starts = new List<string> { AppDomain.CurrentDomain.BaseDirectory };
            if (!String.IsNullOrEmpty(Environment.CurrentDirectory)) starts.Add(Environment.CurrentDirectory);
            foreach (string start in starts) {
                string current = Path.GetFullPath(start);
                for (int depth = 0; depth <= 4 && !String.IsNullOrEmpty(current); depth++) {
                    if (IsRoot(current)) return current;
                    var parent = Path.GetDirectoryName(current.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                    if (String.IsNullOrEmpty(parent) || parent == current) break;
                    current = parent;
                }
            }
            throw new StartupFailureException(StartupFailureKind.InitializationFailed,
                "Studio project root was not found. Keep FTC Digital Twin Studio.exe in the project root " +
                "(next to runtime, desktop and config), or set FTC_STUDIO_ROOT.");
        }

        static bool IsRoot(string directory)
        {
            return File.Exists(Path.Combine(directory, "runtime", "src", "studio", "Main.java")) &&
                File.Exists(Path.Combine(directory, "desktop", "build.ps1")) &&
                Directory.Exists(Path.Combine(directory, "config"));
        }

        internal BootstrapResult Run()
        {
            try {
                Stage("Checking environment...");
                // Installed images contain no source tree. Never probe the host toolchain
                // or allow an inherited FTC_STUDIO_ROOT to redirect this installation.
                string image = Path.GetFullPath(AppDomain.CurrentDomain.BaseDirectory);
                if (File.Exists(Path.Combine(image, "app", "studio.install")))
                    return InstalledImage(image);
                root = LocateRoot();
                build = Path.Combine(root, ".build");
                Log("Project root: " + root);
                var options = LauncherOptions.Parse(args, root);
                string project = ResolveProject(options);
                string config = options.Config;
                string input = options.InputConfig ?? Path.Combine(root, "config", "input.json");
                ValidateConfiguration(project, config, input);

                JdkInfo jdk = ResolveJdk(options);
                string androidJar = ResolveAndroidJar(options, project);
                Log("android.jar: " + androidJar);

                EnsureDirectories();
                Stage("Preparing FTC runtime...");
                EnsureRuntime(jdk, androidJar);
                EnsureDriveGeometry();
                EnsurePedro(options);
                Stage("Checking SDL3 input support...");
                EnsureSdl();
                Stage("Preparing Studio desktop...");
                string desktop = EnsureDesktop();
                string classpath = Path.Combine(build, "classes") + ";" +
                    Path.Combine(build, "lib", "*") + ";" + androidJar;
                Log("Environment ready. Studio desktop: " + desktop);
                return new BootstrapResult {
                    Root = root, DesktopPath = desktop, JavaPath = jdk.Java, Classpath = classpath,
                    Project = project, Config = config, InputConfig = input
                };
            } catch (StartupFailureException) {
                throw;
            } catch (Exception error) {
                if (IsAccessError(error))
                    throw new StartupFailureException(StartupFailureKind.PermissionDenied,
                        "Access was denied while preparing the environment: " + error.Message, error);
                throw new StartupFailureException(StartupFailureKind.InitializationFailed,
                    "Unexpected initialization error: " + error.Message, error);
            }
        }

        BootstrapResult InstalledImage(string image)
        {
            root = image;
            if (root.Contains(";"))
                throw new StartupFailureException(StartupFailureKind.ConfigurationMissing,
                    "The Java class path cannot contain a semicolon. Choose another installation folder.");
            var options = LauncherOptions.Parse(args, root);
            string app = Path.Combine(root, "app");
            string java = Path.Combine(root, "java", "bin", "java.exe");
            string desktop = Path.Combine(app, "Studio.exe");
            Stage("Checking bundled runtime...");
            CheckReadableFile(java, "Bundled Java");
            CheckReadableFile(Path.Combine(root, "java", "lib", "modules"), "Java modules");
            CheckReadableFile(desktop, "Studio desktop");
            var libraries = new List<string>();
            // Adapter classes must precede the stock FTC SDK. Ignore stray jars.
            foreach (var name in new[] { "studio", "RobotCore", "Hardware", "gson",
                                         "asm", "core", "revhub", "android" }) {
                string file = Path.Combine(app, "lib", name + ".jar");
                CheckReadableFile(file, name);
                libraries.Add(file);
            }
            string project = ResolveProject(options);
            string data = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (String.IsNullOrEmpty(data))
                throw new StartupFailureException(StartupFailureKind.PermissionDenied, "Local AppData is unavailable.");
            string directory = Path.Combine(data, ShellIdentity.Name, "config");
            string config = options.Config;
            string input = options.InputConfig ?? SeedConfiguration(directory, "input.json");
            ValidateConfiguration(project, config, input);
            Log("Installed image: " + root + " version " + Brand.Version);
            return new BootstrapResult {
                Root = root, DesktopPath = desktop, JavaPath = java,
                Classpath = String.Join(";", libraries), Project = project, Config = config, InputConfig = input
            };
        }

        string SeedConfiguration(string directory, string name)
        {
            string target = Path.Combine(directory, name);
            if (File.Exists(target)) return target;
            Directory.CreateDirectory(directory);
            string temporary = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".tmp");
            try {
                File.Copy(Path.Combine(root, "config", name), temporary);
                try { File.Move(temporary, target); }
                catch (IOException) { if (!File.Exists(target)) throw; }
            } finally { TryDelete(temporary); }
            return target;
        }

        string ResolveProject(LauncherOptions options)
        {
            string project = options.Project;
            if (String.IsNullOrEmpty(project)) {
                string fromEnvironment = Environment.GetEnvironmentVariable("FTC_PROJECT");
                if (!String.IsNullOrEmpty(fromEnvironment))
                    project = LauncherOptions.ResolvePath(root, fromEnvironment);
            }
            if (String.IsNullOrEmpty(project)) project = new WorkspaceHistory(root).Restore();
            if (project == null) return null;
            if (!Directory.Exists(project))
                throw new StartupFailureException(StartupFailureKind.ConfigurationMissing,
                    "FTC project directory not found: " + project + Environment.NewLine +
                    "Pass -Project <dir> or set FTC_PROJECT.");
            if (!WorkspaceHistory.HasTeamCode(project))
                throw new StartupFailureException(StartupFailureKind.ConfigurationMissing,
                    "The project does not contain TeamCode/src/main/java or src/main/java: " + project);
            return Path.GetFullPath(project);
        }

        void ValidateConfiguration(string project, string config, string input)
        {
            Stage("Checking configuration...");
            if (config != null) CheckReadableFile(config, "Hardware configuration");
            CheckReadableFile(input, "Input configuration");
            ValidateInputConfiguration(input);
            // Session.list validates the actual active profile, including any
            // restored selection. Keep Configure Robot accessible on parse errors.
            Log("Configuration paths: project=" + project + "; hardware=" + config + "; input=" + input);
        }

        void ValidateInputConfiguration(string path)
        {
            string text;
            try { text = File.ReadAllText(path, Encoding.UTF8); }
            catch (Exception error) { throw FileFailure(error, "Cannot read input configuration " + path); }
            try {
                var document = json.Deserialize<Dictionary<string, object>>(text);
                if (document == null) throw new InvalidDataException("file is empty");
                object value;
                if (!document.TryGetValue("version", out value) || !(value is int) || (int)value != 1)
                    throw new InvalidDataException("version must be 1");
                string mode = document.TryGetValue("mode", out value) ? value as string : null;
                if (mode != "KeyboardOnly" && mode != "OneControllerKeyboard" && mode != "TwoControllers")
                    throw new InvalidDataException("mode must be KeyboardOnly, OneControllerKeyboard or TwoControllers");
                if (!document.TryGetValue("assignment", out value) || !(value is Dictionary<string, object>))
                    throw new InvalidDataException("assignment must be an object");
                if (!document.TryGetValue("controller", out value) || !(value is Dictionary<string, object>))
                    throw new InvalidDataException("controller must be an object");
                if (!document.TryGetValue("keyboard", out value) || !(value is Dictionary<string, object>) ||
                    ((Dictionary<string, object>)value).Count == 0)
                    throw new InvalidDataException("keyboard map is missing or empty");
            } catch (InvalidDataException error) {
                throw new StartupFailureException(StartupFailureKind.ConfigurationMissing,
                    "Invalid input configuration " + path + ": " + error.Message, error);
            } catch (Exception error) {
                throw new StartupFailureException(StartupFailureKind.ConfigurationMissing,
                    "Invalid input configuration " + path + ": " + error.Message, error);
            }
        }

        void CheckReadableFile(string path, string label)
        {
            if (!File.Exists(path))
                throw new StartupFailureException(StartupFailureKind.ConfigurationMissing,
                    label + " not found: " + path);
            try { using (File.OpenRead(path)) { } }
            catch (Exception error) {
                if (IsAccessError(error))
                    throw new StartupFailureException(StartupFailureKind.PermissionDenied,
                        "Cannot read " + label.ToLowerInvariant() + ": " + path + " (" + error.Message + ")", error);
                throw new StartupFailureException(StartupFailureKind.ConfigurationMissing,
                    "Cannot read " + label.ToLowerInvariant() + ": " + path + " (" + error.Message + ")", error);
            }
        }

        JdkInfo ResolveJdk(LauncherOptions options)
        {
            Stage("Checking Java Runtime...");
            if (!String.IsNullOrEmpty(options.Jdk)) {
                var explicitProbe = InspectJdk(options.Jdk);
                if (explicitProbe.Valid)
                    return new JdkInfo { Root = explicitProbe.Root, Java = explicitProbe.Java, Javac = explicitProbe.Javac, Major = explicitProbe.Major };
                if (explicitProbe.TooOld || (explicitProbe.Major > 0 && !String.IsNullOrEmpty(explicitProbe.Error) && explicitProbe.Java != null && explicitProbe.Javac != null))
                    throw new StartupFailureException(StartupFailureKind.RuntimeVersionMismatch,
                        "JDK 17 or newer is required; " + explicitProbe.Error + " (" + explicitProbe.Root + ").");
                throw new StartupFailureException(StartupFailureKind.RuntimeMissing,
                    "The JDK specified by -Jdk is not usable: " + (explicitProbe.Error ?? "not found") +
                    " (" + options.Jdk + "). Use a JDK 17+ root directory containing bin\\java.exe and bin\\javac.exe.");
            }

            var candidates = new List<string>();
            string javaHome = Environment.GetEnvironmentVariable("JAVA_HOME");
            if (!String.IsNullOrEmpty(javaHome)) AddCandidate(candidates, javaHome);
            AddCandidate(candidates, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                "Android", "Android Studio", "jbr"));
            foreach (string studioPath in AndroidStudioPaths()) AddCandidate(candidates, Path.Combine(studioPath, "jbr"));
            foreach (string parent in new[] {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Java"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Eclipse Adoptium"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Microsoft"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Eclipse Adoptium") }) {
                try {
                    if (!Directory.Exists(parent)) continue;
                    foreach (string directory in Directory.GetDirectories(parent).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
                        AddCandidate(candidates, directory);
                } catch (Exception) { }
            }
            string javacOnPath = FindOnPath("javac.exe");
            if (javacOnPath != null) {
                string bin = Path.GetDirectoryName(javacOnPath);
                if (bin != null) AddCandidate(candidates, Path.GetDirectoryName(bin));
            }

            JdkProbe old = null;
            var diagnostic = new List<string>();
            foreach (string candidate in candidates) {
                JdkProbe probe = InspectJdk(candidate);
                if (probe.Valid) {
                    Log("Java Runtime: " + probe.Major + " at " + probe.Root);
                    return new JdkInfo { Root = probe.Root, Java = probe.Java, Javac = probe.Javac, Major = probe.Major };
                }
                if (probe.TooOld && old == null) old = probe;
                if (!String.IsNullOrEmpty(probe.Error)) diagnostic.Add(probe.Root + ": " + probe.Error);
            }
            foreach (string line in diagnostic) Log("Java candidate skipped: " + line);
            if (old != null)
                throw new StartupFailureException(StartupFailureKind.RuntimeVersionMismatch,
                    "JDK 17 or newer is required, but the detected JDK is Java " + old.Major + " at " + old.Root + "." +
                    Environment.NewLine + "Install JDK 17+, set JAVA_HOME, or pass -Jdk <jdk-root>.");
            throw new StartupFailureException(StartupFailureKind.RuntimeMissing,
                "A complete Java 17+ JDK was not found (both bin\\java.exe and bin\\javac.exe are required)." +
                Environment.NewLine + "Install JDK 17+, set JAVA_HOME, or pass -Jdk <jdk-root>." +
                (diagnostic.Count > 0 ? Environment.NewLine + "Checked: " + String.Join("; ", diagnostic.ToArray()) : ""));
        }

        static void AddCandidate(List<string> candidates, string path)
        {
            if (String.IsNullOrEmpty(path)) return;
            string value;
            try { value = Path.GetFullPath(path.Trim().Trim('"')); }
            catch (Exception) { return; }
            if (!candidates.Any(c => String.Equals(c, value, StringComparison.OrdinalIgnoreCase))) candidates.Add(value);
        }

        static IEnumerable<string> AndroidStudioPaths()
        {
            var paths = new List<string>();
            foreach (var key in new[] { Registry.CurrentUser, Registry.LocalMachine }) {
                try {
                    using (var sub = key.OpenSubKey(@"SOFTWARE\Android Studio")) {
                        if (sub == null) continue;
                        string path = sub.GetValue("Path") as string;
                        if (!String.IsNullOrEmpty(path)) paths.Add(path);
                    }
                } catch (Exception) { }
            }
            return paths;
        }

        static string FindOnPath(string executable)
        {
            string path = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (string item in path.Split(';')) {
                if (String.IsNullOrEmpty(item)) continue;
                try {
                    string candidate = Path.Combine(item.Trim().Trim('"'), executable);
                    if (File.Exists(candidate)) return candidate;
                } catch (Exception) { }
            }
            return null;
        }

        static JdkProbe InspectJdk(string path)
        {
            var probe = new JdkProbe();
            try {
                if (String.IsNullOrEmpty(path)) {
                    probe.Error = "no path";
                    return probe;
                }
                probe.Root = Path.GetFullPath(path.Trim().Trim('"'));
            } catch (Exception error) {
                probe.Error = "invalid path: " + error.Message;
                return probe;
            }
            string java = Path.Combine(probe.Root, "bin", "java.exe");
            string javac = Path.Combine(probe.Root, "bin", "javac.exe");
            bool hasJava = File.Exists(java);
            bool hasJavac = File.Exists(javac);
            if (!hasJava && !hasJavac) {
                probe.Error = "bin\\java.exe and bin\\javac.exe are missing";
                return probe;
            }
            int major = ReadJavaVersion(probe.Root);
            if (major <= 0) major = RunVersion(hasJavac ? javac : java);
            probe.Major = major;
            if (!hasJava) {
                probe.Error = "bin\\java.exe is missing";
                return probe;
            }
            if (!hasJavac) {
                probe.Error = "bin\\javac.exe is missing (a JRE is not sufficient)";
                return probe;
            }
            probe.Java = java;
            probe.Javac = javac;
            if (major <= 0) probe.Error = "the Java version could not be determined";
            else if (major < 17) probe.Error = "Java " + major + " is older than Java 17";
            return probe;
        }

        static int ReadJavaVersion(string root)
        {
            try {
                string release = Path.Combine(root, "release");
                if (!File.Exists(release)) return 0;
                foreach (string line in File.ReadAllLines(release)) {
                    var match = Regex.Match(line, "^JAVA_VERSION=\"?([0-9][^\"]*)\"?\\s*$");
                    if (match.Success) return MajorOf(match.Groups[1].Value);
                }
            } catch (Exception) { }
            return 0;
        }

        static int RunVersion(string executable)
        {
            try {
                var info = new ProcessStartInfo(executable, "-version") {
                    UseShellExecute = false, CreateNoWindow = true,
                    RedirectStandardOutput = true, RedirectStandardError = true
                };
                using (var process = Process.Start(info)) {
                    if (process == null) return 0;
                    string output = process.StandardOutput.ReadToEnd();
                    string error = process.StandardError.ReadToEnd();
                    if (!process.WaitForExit(8000)) {
                        try { process.Kill(); } catch (Exception) { }
                        return 0;
                    }
                    string text = output + "\n" + error;
                    var match = Regex.Match(text, "(?i)(?:version\\s+\"?|javac\\s+)([0-9]+(?:\\.[0-9_]+)*)");
                    if (!match.Success) match = Regex.Match(text, "(?i)\\b([0-9]+\\.[0-9]+(?:\\.[0-9_]+)*)\\.?");
                    return match.Success ? MajorOf(match.Groups[1].Value) : 0;
                }
            } catch (Exception) { return 0; }
        }

        static int MajorOf(string version)
        {
            if (String.IsNullOrEmpty(version)) return 0;
            string[] parts = version.Split('.');
            int major;
            if (version.StartsWith("1.") && parts.Length > 1) return Int32.TryParse(parts[1], out major) ? major : 0;
            return Int32.TryParse(parts[0], out major) ? major : 0;
        }

        string ResolveAndroidJar(LauncherOptions options, string project)
        {
            Stage("Checking Android SDK...");
            if (!String.IsNullOrEmpty(options.AndroidSdk)) {
                string explicitJar = FindAndroidJar(options.AndroidSdk);
                if (explicitJar != null) return explicitJar;
                throw new StartupFailureException(StartupFailureKind.AndroidSdkMissing,
                    "No Android SDK Platform 34+ android.jar was found under -AndroidSdk " + options.AndroidSdk + ".");
            }
            var roots = new List<string>();
            AddCandidate(roots, Environment.GetEnvironmentVariable("ANDROID_SDK_ROOT"));
            AddCandidate(roots, Environment.GetEnvironmentVariable("ANDROID_HOME"));
            string localProperties = project == null ? null : Path.Combine(project, "local.properties");
            if (File.Exists(localProperties)) {
                try {
                    foreach (string line in File.ReadAllLines(localProperties)) {
                        var match = Regex.Match(line, "^\\s*sdk\\.dir=(.+?)\\s*$");
                        if (match.Success) {
                            string value = match.Groups[1].Value.Replace("\\:", ":").Replace("\\\\", "\\");
                            AddCandidate(roots, value);
                        }
                    }
                } catch (Exception) { }
            }
            AddCandidate(roots, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Android", "Sdk"));
            AddCandidate(roots, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Android", "Android Studio", "Sdk"));
            foreach (string studioPath in AndroidStudioPaths()) {
                try {
                    using (var key = Registry.CurrentUser.OpenSubKey(@"SOFTWARE\Android Studio")) {
                        if (key != null) {
                            string sdk = key.GetValue("SdkPath") as string;
                            if (!String.IsNullOrEmpty(sdk)) AddCandidate(roots, sdk);
                        }
                    }
                    using (var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Android Studio")) {
                        if (key != null) {
                            string sdk = key.GetValue("SdkPath") as string;
                            if (!String.IsNullOrEmpty(sdk)) AddCandidate(roots, sdk);
                        }
                    }
                } catch (Exception) { }
                AddCandidate(roots, studioPath + "-SDK");
            }
            bool foundSdk = false;
            foreach (string sdkRoot in roots) {
                if (!Directory.Exists(Path.Combine(sdkRoot, "platforms"))) continue;
                foundSdk = true;
                string jar = FindAndroidJar(sdkRoot);
                if (jar != null) return jar;
            }
            if (foundSdk)
                throw new StartupFailureException(StartupFailureKind.AndroidSdkMissing,
                    "An Android SDK was found, but no android.jar for Platform 34 or newer is installed." +
                    Environment.NewLine + "Install Android SDK Platform 34+ or pass -AndroidSdk <sdk-dir>.");
            throw new StartupFailureException(StartupFailureKind.AndroidSdkMissing,
                "Android SDK not found (Android SDK Platform 34+ is required to compile FTC programs)." +
                Environment.NewLine + "Set ANDROID_HOME/ANDROID_SDK_ROOT or pass -AndroidSdk <sdk-dir>.");
        }

        static string FindAndroidJar(string sdkRoot)
        {
            string platforms = Path.Combine(sdkRoot, "platforms");
            if (!Directory.Exists(platforms)) return null;
            try {
                foreach (string directory in Directory.GetDirectories(platforms)
                    .Where(d => Regex.IsMatch(Path.GetFileName(d), "^android-(3[4-9]|[4-9]\\d)(\\.\\d+)?$"))
                    .OrderBy(d => Path.GetFileName(d), StringComparer.Ordinal)) {
                    string jar = Path.Combine(directory, "android.jar");
                    if (File.Exists(jar)) return jar;
                }
            } catch (Exception) { }
            return null;
        }

        void EnsureDirectories()
        {
            foreach (string directory in new[] { build, Path.Combine(build, "dependencies"),
                Path.Combine(build, "lib"), Path.Combine(build, "classes"), Path.Combine(build, "tools") }) {
                try { Directory.CreateDirectory(directory); }
                catch (Exception error) { throw FileFailure(error, "Cannot create " + directory); }
            }
        }

        List<string> RuntimeSources()
        {
            string sourceRoot = Path.Combine(root, "runtime", "src");
            if (!Directory.Exists(sourceRoot)) return new List<string>();
            try {
                return Directory.GetFiles(sourceRoot, "*.java", SearchOption.AllDirectories)
                    .OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
            } catch (Exception error) { throw FileFailure(error, "Cannot enumerate runtime sources under " + sourceRoot); }
        }

        bool RuntimeUpToDate(List<string> sources, string sdkAdapter)
        {
            string[] required = {
                Path.Combine(build, "classes", "com", "qualcomm", "robotcore", "eventloop", "opmode", "OpModeInternal.class"),
                Path.Combine(build, "lib", "RobotCore.jar"),
                Path.Combine(build, "lib", "Hardware.jar"),
                Path.Combine(build, "lib", "gson.jar"),
                Path.Combine(build, "lib", "asm.jar"),
                Path.Combine(build, "classes", "studio", "Main.class"),
                Path.Combine(build, "classes", "com", "qualcomm", "robotcore", "eventloop", "opmode", "OpMode.class")
            };
            if (required.Any(f => !File.Exists(f))) return false;
            string stamp = Path.Combine(build, "runtime.ok");
            if (!File.Exists(stamp)) return false;
            string marker;
            try { marker = File.ReadAllText(stamp); }
            catch (Exception error) { throw FileFailure(error, "Cannot read " + stamp); }
            if (marker.IndexOf("FTC SDK " + SdkVersion, StringComparison.Ordinal) < 0) return false;
            DateTime stampTime;
            try { stampTime = File.GetLastWriteTimeUtc(stamp); }
            catch (Exception error) { throw FileFailure(error, "Cannot inspect " + stamp); }
            var inputs = new List<string>(sources);
            inputs.Add(sdkAdapter);
            foreach (string input in inputs) {
                try { if (File.GetLastWriteTimeUtc(input) > stampTime) return false; }
                catch (Exception error) { throw FileFailure(error, "Cannot inspect " + input); }
            }
            return true;
        }

        void EnsureRuntime(JdkInfo jdk, string androidJar)
        {
            string sdkAdapter = Path.Combine(root, "tools", "SdkAdapter.java");
            if (!File.Exists(sdkAdapter))
                throw new StartupFailureException(StartupFailureKind.SdkAdapterMissing,
                    "FTC SDK adapter source is missing: " + sdkAdapter);
            var sources = RuntimeSources();
            if (sources.Count == 0)
                throw new StartupFailureException(StartupFailureKind.SdkAdapterMissing,
                    "Runtime Java sources are missing under " + Path.Combine(root, "runtime", "src"));
            if (RuntimeUpToDate(sources, sdkAdapter)) {
                Log("FTC SDK adapters and runtime: up to date (FTC SDK " + SdkVersion + ").");
                return;
            }
            Stage("Building FTC SDK adapters and runtime...");
            Log("FTC SDK adapters and runtime: build required.");
            string asm = Path.Combine(build, "lib", "asm.jar");
            EnsureDependency("org.firstinspires.ftc", "RobotCore", SdkVersion, "aar", "9962D23F3C17DE03F93AE7509DDAB7A92FDCCD9ACDCF9D7BF9D3DE0B5F0EE3EB", true, true);
            EnsureDependency("org.firstinspires.ftc", "Hardware", SdkVersion, "aar", "AAC18059BB25BCD839C2ECD58B1CD3A320A9DEEC7515AB1182FC0B02B9B19613", true, true);
            EnsureDependency("com.google.code.gson", "gson", "2.11.0", "jar", "57928D6E5A6EDEB2ABD3770A8F95BA44DCE45F3B23B7A9DC2B309C581552A78B", true, true);
            EnsureDependency("org.ow2.asm", "asm", "9.8", "jar", "876EAB6A83DAECAD5CA67EB9FCABB063C97B5AEB8CF1FCA7A989ECDE17522051", true, true);
            string classes = Path.Combine(build, "classes");
            string tools = Path.Combine(build, "tools");
            string robotCore = Path.Combine(build, "lib", "RobotCore.jar");
            RunTool("FTC SDK adapter compile", jdk.Javac,
                CommandLine.Join(new[] { "--release", "17", "-encoding", "UTF-8", "-cp", asm, "-d", tools, sdkAdapter }),
                root, 300000);
            RunTool("FTC SDK adapter generation", jdk.Java,
                CommandLine.Join(new[] { "-cp", tools + ";" + asm, "SdkAdapter", robotCore, classes }),
                root, 120000);
            string classpath = classes + ";" + Path.Combine(build, "lib", "*") + ";" + androidJar;
            var argsList = new List<string> { "--release", "17", "-encoding", "UTF-8", "-cp", classpath, "-d", classes };
            argsList.AddRange(sources);
            RunTool("runtime compile", jdk.Javac, CommandLine.Join(argsList), root, 300000);
            string[] required = {
                Path.Combine(classes, "com", "qualcomm", "robotcore", "eventloop", "opmode", "OpModeInternal.class"),
                Path.Combine(classes, "com", "qualcomm", "robotcore", "eventloop", "opmode", "OpMode.class"),
                Path.Combine(classes, "studio", "Main.class")
            };
            foreach (string artifact in required) {
                if (!File.Exists(artifact))
                    throw new StartupFailureException(StartupFailureKind.SdkAdapterMissing,
                        "FTC SDK adapter build output is incomplete: " + artifact + " was not generated.");
            }
            WriteText(Path.Combine(build, "runtime.ok"), "FTC SDK " + SdkVersion + Environment.NewLine);
            Log("FTC SDK adapters and runtime: built.");
        }

        // The source launcher can run without studio.ps1, including on a clean checkout.
        void EnsureDriveGeometry()
        {
            string source = Path.Combine(root, "assets", "fields", "biobuzz_2026_2027", "collision", "drive.json");
            string destination = Path.Combine(build, "classes", "studio", "hardware", "drive.json");
            try {
                byte[] geometry = File.ReadAllBytes(source);
                if (File.Exists(destination) && File.ReadAllBytes(destination).SequenceEqual(geometry)) return;
                Directory.CreateDirectory(Path.GetDirectoryName(destination));
                File.WriteAllBytes(destination, geometry);
                Log("Updated BIOBUZZ collision geometry.");
            } catch (Exception error) { throw FileFailure(error, "Cannot prepare collision geometry from " + source); }
        }

        void EnsurePedro(LauncherOptions options)
        {
            bool fetch = options.Fetch;
            EnsureDependency("com.pedropathing", "core", "3.0.2", "jar",
                "6920F9BAB25B72FA0347C9D6D452D33784DED36849F3D34CE095C5C1421AD06E", false, fetch);
            EnsureDependency("com.pedropathing", "revhub", "3.0.2", "aar",
                "E1C00EB5AA2E767B7045811070045E06AC14363475BCDB09E0AD1CEE24CE723E", false, fetch);
        }

        void EnsureDependency(string group, string name, string version, string extension, string sha256,
            bool required, bool allowDownload)
        {
            string filename = name + "-" + version + "." + extension;
            string stored = Path.Combine(build, "dependencies", filename);
            string file = null;
            if (File.Exists(stored)) {
                if (HashMatches(stored, sha256)) file = stored;
                else {
                    Log("Dependency has an unexpected SHA-256 and will be replaced: " + stored);
                    if (allowDownload) TryDelete(stored);
                }
            }
            if (file == null) file = FindGradleCachedFile(group, name, version, filename, sha256);
            if (file == null && allowDownload) {
                string url = "https://repo.maven.apache.org/maven2/" +
                    group.Replace('.', '/') + "/" + name + "/" + version + "/" + filename;
                file = DownloadPinnedFile(url, stored, sha256, filename);
            }
            if (file == null) {
                if (required)
                    throw new StartupFailureException(StartupFailureKind.BuildFailed,
                        "Missing required dependency " + filename + ". Place it in " + stored +
                        " or restore network access to Maven Central.");
                Log("Optional dependency unavailable: " + filename + " (place it in .build\\dependencies or run with -Fetch).");
                return;
            }
            InstallDependencyFile(file, name, extension, sha256);
        }

        string FindGradleCachedFile(string group, string name, string version, string filename, string sha256)
        {
            string gradleHome = Environment.GetEnvironmentVariable("GRADLE_USER_HOME");
            if (String.IsNullOrEmpty(gradleHome))
                gradleHome = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".gradle");
            string directory = Path.Combine(gradleHome, "caches", "modules-2", "files-2.1", group, name, version);
            if (!Directory.Exists(directory)) return null;
            try {
                foreach (string candidate in Directory.GetFiles(directory, filename, SearchOption.AllDirectories)) {
                    if (HashMatches(candidate, sha256)) return candidate;
                    Log("Ignoring cached dependency with unexpected SHA-256: " + candidate);
                }
            } catch (Exception error) { Log("Could not inspect Gradle cache: " + error.Message); }
            return null;
        }

        string DownloadPinnedFile(string url, string destination, string sha256, string filename)
        {
            string directory = Path.GetDirectoryName(destination);
            try { Directory.CreateDirectory(directory); }
            catch (Exception error) { throw FileFailure(error, "Cannot create " + directory); }
            string part = destination + ".part";
            try {
                Log("Downloading " + filename + " from " + url);
                try {
                    SpellCheckTls();
                    var request = (HttpWebRequest)WebRequest.Create(url);
                    request.Timeout = 60000;
                    request.ReadWriteTimeout = 60000;
                    request.UserAgent = "FTC-Digital-Twin-Studio";
                    using (var response = request.GetResponse())
                    using (var input = response.GetResponseStream())
                    using (var output = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None)) {
                        input.CopyTo(output);
                    }
                } catch (Exception error) {
                    TryDelete(part);
                    throw new StartupFailureException(StartupFailureKind.BuildFailed,
                        "Could not download " + filename + " from " + url + ": " + error.Message, error);
                }
                if (!HashMatches(part, sha256)) {
                    TryDelete(part);
                    throw new StartupFailureException(StartupFailureKind.BuildFailed,
                        "Downloaded " + filename + " failed its SHA-256 verification.");
                }
                try {
                    if (File.Exists(destination)) TryDelete(destination);
                    File.Move(part, destination);
                } catch (Exception error) {
                    TryDelete(part);
                    throw FileFailure(error, "Cannot store " + destination);
                }
                return destination;
            } catch (StartupFailureException) { throw; }
            catch (Exception error) { TryDelete(part); throw FileFailure(error, "Cannot download " + filename); }
        }

        static void SpellCheckTls()
        {
            try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; }
            catch (Exception) { }
        }

        void InstallDependencyFile(string file, string name, string extension, string sha256)
        {
            string target = Path.Combine(build, "lib", name + ".jar");
            string temp = target + ".tmp-" + Guid.NewGuid().ToString("N");
            try {
                if (String.Equals(extension, "aar", StringComparison.OrdinalIgnoreCase)) {
                    using (var zip = ZipFile.OpenRead(file)) {
                        var entry = zip.GetEntry("classes.jar");
                        if (entry == null)
                            throw new StartupFailureException(StartupFailureKind.BuildFailed,
                                "Missing classes.jar inside " + file);
                        using (var input = entry.Open())
                        using (var output = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
                            input.CopyTo(output);
                    }
                } else {
                    File.Copy(file, temp, true);
                }
                if (File.Exists(target) && HashMatches(target, HashFile(temp))) {
                    TryDelete(temp);
                    return;
                }
                ReplaceFile(temp, target, "install " + target + " (close any running Studio instance and retry)");
            } catch (StartupFailureException) {
                TryDelete(temp);
                throw;
            } catch (Exception error) {
                TryDelete(temp);
                if (IsAccessError(error))
                    throw new StartupFailureException(StartupFailureKind.PermissionDenied,
                        "Cannot replace " + target + ". Close any running Studio instance and retry. " + error.Message, error);
                throw new StartupFailureException(StartupFailureKind.BuildFailed,
                    "Cannot extract or copy dependency " + file + ": " + error.Message, error);
            }
        }

        void EnsureSdl()
        {
            string dll = Path.Combine(build, "SDL3.dll");
            try {
                if (File.Exists(dll) && HashMatches(dll, SdlDllHash)) {
                    Log("SDL3: up to date.");
                    return;
                }
                string archive = Path.Combine(build, "dependencies", "SDL3-3.2.28-win32-x64.zip");
                if (!File.Exists(archive) || !HashMatches(archive, SdlZipHash))
                    DownloadPinnedFile(SdlUrl, archive, SdlZipHash, "SDL3-3.2.28-win32-x64.zip");
                string temp = dll + ".tmp-" + Guid.NewGuid().ToString("N");
                try {
                    using (var zip = ZipFile.OpenRead(archive)) {
                        var entry = zip.GetEntry("SDL3.dll");
                        if (entry == null) throw new InvalidDataException("SDL3.dll is missing from the archive.");
                        using (var input = entry.Open())
                        using (var output = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
                            input.CopyTo(output);
                        var license = zip.GetEntry("LICENSE.txt");
                        if (license != null) {
                            using (var input = license.Open())
                            using (var output = new FileStream(Path.Combine(build, "SDL3-LICENSE.txt"),
                                FileMode.Create, FileAccess.Write, FileShare.None))
                                input.CopyTo(output);
                        }
                    }
                    if (!HashMatches(temp, SdlDllHash)) throw new InvalidDataException("SDL3.dll failed its SHA-256 check.");
                    ReplaceFile(temp, dll, "install " + dll);
                } finally { TryDelete(temp); }
                Log("SDL3: installed " + dll);
            } catch (Exception error) {
                Log("Warning: SDL3 input support is unavailable (" + error.Message +
                    "). Physical gamepads are disabled; keyboard input and simulation remain available.");
            }
        }

        string EnsureDesktop()
        {
            string desktop = Path.Combine(root, "desktop");
            string mainXaml = Path.Combine(desktop, "Main.xaml");
            if (!File.Exists(mainXaml))
                throw new StartupFailureException(StartupFailureKind.BuildFailed,
                    "Studio desktop sources are incomplete: " + mainXaml + " is missing.");
            var inputs = new List<string>();
            try {
                inputs.AddRange(Directory.GetFiles(desktop, "*.cs", SearchOption.TopDirectoryOnly));
                inputs.Add(Path.Combine(desktop, "build.ps1"));
                inputs.Add(Path.Combine(root, "studio.ps1"));
                inputs.Add(mainXaml);
                inputs.Add(Path.Combine(desktop, "ConfigureRobot.xaml"));
                string assets = Path.Combine(desktop, "assets");
                if (Directory.Exists(assets)) {
                    foreach (string file in Directory.GetFiles(assets, "*", SearchOption.AllDirectories)) {
                        string extension = Path.GetExtension(file).ToLowerInvariant();
                        string name = Path.GetFileName(file);
                        if ((extension == ".ico" || extension == ".png" || extension == ".jpg" ||
                            extension == ".jpeg" || extension == ".svg" || extension == ".bmp" || extension == ".xaml" || extension == ".gz") &&
                            !name.StartsWith("~", StringComparison.Ordinal) && !name.StartsWith(".", StringComparison.Ordinal))
                            inputs.Add(file);
                    }
                }
            } catch (Exception error) { throw FileFailure(error, "Cannot enumerate Studio desktop sources"); }
            if (!inputs.Any(f => String.Equals(Path.GetFileName(f), "Studio.cs", StringComparison.OrdinalIgnoreCase)))
                throw new StartupFailureException(StartupFailureKind.BuildFailed,
                    "Studio desktop sources are incomplete: Studio.cs is missing from " + desktop);
            string signature = ComputeSignature(inputs);
            string[] names = { "Studio.exe", "Studio-1.exe", "Studio-2.exe", "Studio-3.exe", "Studio-4.exe",
                "Studio-5.exe", "Studio-6.exe", "Studio-7.exe", "Studio-8.exe" };
            foreach (string name in names) {
                string path = Path.Combine(build, name);
                if (!File.Exists(path)) continue;
                if (BuildStampMatches(path, signature)) {
                    Log("Studio desktop: up to date (" + path + ").");
                    return path;
                }
            }
            string framework = Path.Combine(Environment.GetEnvironmentVariable("WINDIR") ?? @"C:\Windows",
                "Microsoft.NET", "Framework64", "v4.0.30319");
            string csc = Path.Combine(framework, "csc.exe");
            if (!File.Exists(csc))
                throw new StartupFailureException(StartupFailureKind.BuildFailed,
                    "The Windows .NET Framework 4.8 compiler (csc.exe) was not found. Install .NET Framework 4.8.");
            foreach (string name in names) {
                string path = Path.Combine(build, name);
                if (File.Exists(path) && !CanWriteExclusive(path)) {
                    Log("Studio desktop: skipping locked build slot " + path);
                    continue;
                }
                Stage("Building Studio desktop...");
                string stageDir = Path.Combine(build, "stage-" + Guid.NewGuid().ToString("N"));
                string temp = Path.Combine(stageDir, name);
                try {
                    Directory.CreateDirectory(stageDir);
                    var compilerArgs = new List<string> {
                        "/nologo", "/utf8output", "/platform:x64", "/optimize+", "/codepage:65001", "/langversion:5",
                        "/warnaserror+", "/target:winexe", "/out:" + temp,
                        "/win32icon:assets\\Studio.ico", "/resource:Main.xaml,Main.xaml",
                        "/resource:assets\\REV-31-1595.gz,1595.gz", "/resource:assets\\REV-31-1153.gz,1153.gz",
                        "/resource:ConfigureRobot.xaml,ConfigureRobot.xaml",
                        "/resource:assets\\Studio.ico,Studio.ico",
                        "/lib:" + Path.Combine(framework, "WPF"),
                        "/reference:WindowsBase.dll,PresentationCore.dll,PresentationFramework.dll",
                        "/reference:System.Xaml.dll,System.Windows.Forms.dll,System.Web.Extensions.dll",
                        "/reference:System.IO.Compression.dll,System.IO.Compression.FileSystem.dll"
                    };
                    foreach (string source in Directory.GetFiles(desktop, "*.cs", SearchOption.TopDirectoryOnly)
                        .OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                        compilerArgs.Add(Path.GetFileName(source));
                    RunTool("Studio desktop compile", csc, CommandLine.Join(compilerArgs), desktop, 180000, stageDir);
                    if (!File.Exists(temp))
                        throw new StartupFailureException(StartupFailureKind.BuildFailed,
                            "csc.exe reported success but did not produce " + temp);
                    if (File.Exists(path)) {
                        string old = Path.Combine(build, "previous-" + Guid.NewGuid().ToString("N") + ".exe");
                        try { File.Move(path, old); }
                        catch (Exception error) { throw FileFailure(error, "Cannot replace " + path); }
                        try { File.Move(temp, path); }
                        catch (Exception error) {
                            try { File.Move(old, path); } catch (Exception) { }
                            throw FileFailure(error, "Cannot publish " + path);
                        }
                        TryDelete(old);
                    } else {
                        try { File.Move(temp, path); }
                        catch (Exception error) { throw FileFailure(error, "Cannot publish " + path); }
                    }
                    WriteBuildStamp(path, signature);
                    Log("Studio desktop: built " + path);
                    return path;
                } catch (StartupFailureException) { throw; }
                catch (Exception error) {
                    if (IsAccessError(error))
                        throw new StartupFailureException(StartupFailureKind.PermissionDenied,
                            "Cannot write the Studio desktop build: " + error.Message, error);
                    throw new StartupFailureException(StartupFailureKind.BuildFailed,
                        "Studio desktop build failed: " + error.Message, error);
                } finally {
                    TryDelete(temp);
                    TryDeleteDirectory(stageDir);
                }
            }
            throw new StartupFailureException(StartupFailureKind.BuildFailed,
                "All Studio desktop build slots are in use. Close older Studio windows and retry.");
        }

        // Share desktop/build.ps1's .inputs format so either builder can reuse the other's output.
        string ComputeSignature(List<string> files)
        {
            int prefix = root.TrimEnd(Path.DirectorySeparatorChar).Length;
            var unique = files.Select(f => Path.GetFullPath(f)).Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(f => f, StringComparer.OrdinalIgnoreCase);
            var records = new List<string>();
            foreach (string file in unique) {
                string hash;
                using (var sha = SHA256.Create())
                using (var stream = File.OpenRead(file))
                    hash = BitConverter.ToString(sha.ComputeHash(stream));
                records.Add(file.Substring(prefix) + "|" + File.GetLastWriteTimeUtc(file).Ticks + "|" + hash);
            }
            return String.Join(Environment.NewLine, records);
        }

        static bool BuildStampMatches(string path, string signature)
        {
            try {
                string stamp = path + ".inputs";
                return File.Exists(stamp) && File.GetLastWriteTimeUtc(stamp) >= File.GetLastWriteTimeUtc(path)
                    && File.ReadAllText(stamp) == signature;
            } catch (Exception) { return false; }
        }

        static void WriteBuildStamp(string path, string signature)
        {
            try { File.WriteAllText(path + ".inputs", signature, new UTF8Encoding(false)); }
            catch (Exception) { }
        }

        static bool CanWriteExclusive(string path)
        {
            try {
                using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
                return true;
            } catch (Exception) { return false; }
        }

        bool HashMatches(string path, string expected)
        {
            return String.Equals(HashFile(path), expected, StringComparison.OrdinalIgnoreCase);
        }

        string HashFile(string path)
        {
            try {
                using (var sha = SHA256.Create())
                using (var stream = File.OpenRead(path))
                    return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
            } catch (Exception error) { throw FileFailure(error, "Cannot read " + path); }
        }

        static void ReplaceFile(string source, string destination, string context)
        {
            try {
                if (File.Exists(destination)) File.Copy(source, destination, true);
                else File.Move(source, destination);
            } catch (Exception error) { throw FileFailure(error, context); }
            TryDelete(source);
        }

        void WriteText(string path, string text)
        {
            try { File.WriteAllText(path, text, new UTF8Encoding(false)); }
            catch (Exception error) { throw FileFailure(error, "Cannot write " + path); }
        }

        static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch (Exception) { }
        }

        static void TryDeleteDirectory(string path)
        {
            try { if (Directory.Exists(path)) Directory.Delete(path, true); } catch (Exception) { }
        }

        static StartupFailureException FileFailure(Exception error, string context)
        {
            if (IsAccessError(error))
                return new StartupFailureException(StartupFailureKind.PermissionDenied,
                    context + ": " + error.Message, error);
            return new StartupFailureException(StartupFailureKind.BuildFailed,
                context + ": " + error.Message, error);
        }

        static bool IsAccessError(Exception error)
        {
            if (error is UnauthorizedAccessException) return true;
            if (error is IOException) {
                int code = error.HResult & 0xFFFF;
                return code == 5 || code == 32 || code == 33;
            }
            return false;
        }

        void RunTool(string display, string executable, string arguments, string workingDirectory, int timeoutMs,
            string tempDirectory = null)
        {
            Log("Running " + display + "...");
            var info = new ProcessStartInfo(executable, arguments) {
                WorkingDirectory = workingDirectory, CreateNoWindow = true, UseShellExecute = false,
                RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = new UTF8Encoding(false), StandardErrorEncoding = new UTF8Encoding(false)
            };
            // csc stages intermediate files in TEMP even when /out is writable.
            if (tempDirectory != null) {
                info.EnvironmentVariables["TEMP"] = tempDirectory;
                info.EnvironmentVariables["TMP"] = tempDirectory;
            }
            var output = new StringBuilder();
            var error = new StringBuilder();
            object sync = new object();
            using (var process = new Process { StartInfo = info }) {
                process.OutputDataReceived += delegate(object sender, DataReceivedEventArgs args) {
                    if (args.Data == null) return;
                    lock (sync) output.AppendLine(args.Data);
                    Log(args.Data);
                };
                process.ErrorDataReceived += delegate(object sender, DataReceivedEventArgs args) {
                    if (args.Data == null) return;
                    lock (sync) error.AppendLine(args.Data);
                    Log(args.Data);
                };
                try { process.Start(); }
                catch (Exception startError) {
                    throw new StartupFailureException(StartupFailureKind.BuildFailed,
                        "Could not start " + display + " (" + executable + "): " + startError.Message, startError);
                }
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();
                if (!process.WaitForExit(timeoutMs)) {
                    try { process.Kill(); } catch (Exception) { }
                    throw new StartupFailureException(StartupFailureKind.BuildFailed,
                        display + " timed out after " + (timeoutMs / 1000) + " seconds.");
                }
                process.WaitForExit();
                if (process.ExitCode != 0) {
                    string combined;
                    lock (sync) combined = (error.ToString() + "\n" + output.ToString()).Trim();
                    throw new StartupFailureException(StartupFailureKind.BuildFailed,
                        display + " failed (exit " + process.ExitCode + ")." + Environment.NewLine + Tail(combined, 3000));
                }
            }
        }

        static string Tail(string text, int length)
        {
            if (String.IsNullOrEmpty(text)) return "";
            return text.Length <= length ? text : text.Substring(text.Length - length);
        }
    }
}
