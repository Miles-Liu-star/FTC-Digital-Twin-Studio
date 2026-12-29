using System;
using System.IO;
using System.Text;
using System.Runtime.InteropServices;
using System.Threading;

namespace Studio
{
    // Only a successful folder-picker selection is persisted. Command-line
    // overrides and the bundled project never become a user's last directory.
    public sealed class WorkspaceHistory
    {
        readonly string file, legacy;
        public readonly string TestProject;
        public bool Invalid { get; private set; }
        public string ReadError { get; private set; }
        public string StoragePath { get { return file; } }

        static string UserDirectory()
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData,
                Environment.SpecialFolderOption.DoNotVerify);
            if (String.IsNullOrEmpty(local)) throw new IOException("无法定位当前用户的 LocalAppData。");
            return Path.Combine(local, "FTC Digital Twin Studio");
        }

        public WorkspaceHistory(string root) : this(root,
            Path.Combine(UserDirectory(), "config", "workspace.path"),
            Path.Combine(UserDirectory(), "workspace.txt")) { }

        internal WorkspaceHistory(string root, string file, string legacy = null)
        {
            TestProject = Path.GetFullPath(Path.Combine(root, "examples", "bench"));
            this.file = file;
            this.legacy = legacy;
        }

        public bool IsTest(string project)
        {
            return String.Equals(Path.GetFullPath(project).TrimEnd('\\', '/'), TestProject,
                StringComparison.OrdinalIgnoreCase);
        }

        public static bool HasTeamCode(string project)
        {
            return Directory.Exists(Path.Combine(project, "TeamCode", "src", "main", "java")) ||
                Directory.Exists(Path.Combine(project, "src", "main", "java"));
        }

        static string Read(string path)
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
                if (path == null && legacy != null) path = Read(legacy);
                // An explicit reset must supersede a legacy selection, even after an upgrade.
                if (path == null || path == "@bench") return TestProject;
                if (Path.IsPathRooted(path) && String.Equals(Path.GetFullPath(path), path,
                    StringComparison.OrdinalIgnoreCase) && HasTeamCode(path)) return path;
            } catch (IOException e) { ReadError = e.Message; }
            catch (UnauthorizedAccessException e) { ReadError = e.Message; }
            catch (ArgumentException) { }
            catch (NotSupportedException) { }
            Invalid = true;
            return TestProject;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool MoveFileEx(string source, string destination, int flags);

        internal void Remember(string project)
        {
            string directory = Path.GetDirectoryName(file);
            Directory.CreateDirectory(directory);
            string temp = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".tmp");
            try {
                byte[] data = Encoding.UTF8.GetBytes(IsTest(project) ? "@bench" : Path.GetFullPath(project));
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
