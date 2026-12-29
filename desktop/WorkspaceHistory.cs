using System;
using System.IO;
using System.Text;
using System.Runtime.InteropServices;
using System.Threading;

namespace Studio
{
    // Only a successful folder-picker selection is persisted. Command-line
    // overrides never become a user's last directory.
    public sealed class WorkspaceHistory
    {
        readonly string file, legacy;
        readonly string previous;

        // LocalLow is writable by both low- and medium-integrity desktop processes.
        [DllImport("shell32.dll")]
        static extern int SHGetKnownFolderPath(ref Guid folder, uint flags, IntPtr token,
            [MarshalAs(UnmanagedType.LPWStr)] out string path);

        internal static string SettingsDirectory()
        {
            Guid low = new Guid("A520A1A4-1780-4FF6-BD18-167343C5AF16");
            string path;
            int hr = SHGetKnownFolderPath(ref low, 0x4000, IntPtr.Zero, out path);
            if (hr < 0 || String.IsNullOrEmpty(path)) return Path.Combine(UserDirectory(), "config");
            return Path.Combine(path, "FTC Digital Twin Studio", "config");
        }

        public bool Invalid { get; private set; }
        public string ReadError { get; private set; }
        public string StoragePath { get { return file; } }

        internal static string UserDirectory()
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData,
                Environment.SpecialFolderOption.DoNotVerify);
            if (String.IsNullOrEmpty(local)) throw new IOException("无法定位当前用户的 LocalAppData。");
            return Path.Combine(local, "FTC Digital Twin Studio");
        }

        public WorkspaceHistory(string root) : this(root,
            Path.Combine(SettingsDirectory(), "workspace.path"),
            Path.Combine(UserDirectory(), "workspace.txt")) {
            previous = Path.Combine(UserDirectory(), "config", "workspace.path");
        }

        internal WorkspaceHistory(string root, string file, string legacy = null)
        {
            this.file = file;
            this.legacy = legacy;
        }

        public static bool HasTeamCode(string project)
        {
            return Directory.Exists(Path.Combine(project, "TeamCode", "src", "main", "java")) ||
                Directory.Exists(Path.Combine(project, "src", "main", "java"));
        }

        internal static string Read(string path)
        {
            try {
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
                using (var reader = new StreamReader(stream, Encoding.UTF8))
                    return reader.ReadToEnd().TrimEnd('\r', '\n');
            } catch (FileNotFoundException) { return null; }
            catch (DirectoryNotFoundException) { return null; }
        }

        public string Restore()
        {
            Invalid = false;
            ReadError = null;
            try {
                string path = Read(file);
                if (path == null && previous != null) path = Read(previous);
                if (path == null && legacy != null) path = Read(legacy);
                // An explicit reset must supersede a legacy selection, even after an upgrade.
                if (path == null || path == "@bench" || path == "@none") return null;
                if (Path.IsPathRooted(path) && String.Equals(Path.GetFullPath(path), path,
                    StringComparison.OrdinalIgnoreCase) && HasTeamCode(path)) return path;
            } catch (IOException e) { ReadError = e.Message; }
            catch (UnauthorizedAccessException e) { ReadError = e.Message; }
            catch (System.Security.SecurityException e) { ReadError = e.Message; }
            catch (ArgumentException) { }
            catch (NotSupportedException) { }
            Invalid = true;
            return null;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool MoveFileEx(string source, string destination, int flags);

        internal void Remember(string project)
        {
            WriteSetting(file, project == null ? "@none" : Path.GetFullPath(project));
        }

        internal static void WriteSetting(string file, string value)
        {
            string directory = Path.GetDirectoryName(file);
            Directory.CreateDirectory(directory);
            string temp = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".tmp");
            try {
                byte[] data = Encoding.UTF8.GetBytes(value);
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None)) {
                    stream.Write(data, 0, data.Length);
                    stream.Flush(true);
                }
                // Same-volume rename, REPLACE_EXISTING | WRITE_THROUGH. No check-then-create race.
                for (int attempt = 0; ; attempt++) {
                    if (MoveFileEx(temp, file, 1 | 8)) return;
                    int error = Marshal.GetLastWin32Error();
                    if (attempt >= 4 || (error != 32 && error != 33 && error != 5))
                        throw new IOException(new System.ComponentModel.Win32Exception(error).Message + " (" + error + ")");
                    Thread.Sleep(15 << attempt);
                }
            } finally { if (File.Exists(temp)) File.Delete(temp); }
        }
    }
}
