using System;
using System.IO;
using System.Text;

namespace Studio
{
    // Only a successful folder-picker selection is persisted. Command-line
    // overrides and the bundled project never become a user's last directory.
    public sealed class WorkspaceHistory
    {
        readonly string file;
        public readonly string TestProject;
        public bool Invalid { get; private set; }

        public WorkspaceHistory(string root) : this(root, Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "FTC Digital Twin Studio", "workspace.txt")) { }

        internal WorkspaceHistory(string root, string file)
        {
            TestProject = Path.GetFullPath(Path.Combine(root, "examples", "bench"));
            this.file = file;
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

        public string Restore()
        {
            Invalid = false;
            if (!File.Exists(file)) return TestProject;
            try {
                string path = File.ReadAllText(file, Encoding.UTF8);
                if (Path.IsPathRooted(path) && Path.GetFullPath(path) == path && HasTeamCode(path))
                    return path;
            } catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (ArgumentException) { }
            catch (NotSupportedException) { }
            Invalid = true;
            return TestProject;
        }

        internal void Remember(string project)
        {
            if (IsTest(project)) {
                if (File.Exists(file)) File.Delete(file);
                return;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            string temp = file + "." + Guid.NewGuid().ToString("N");
            try {
                File.WriteAllText(temp, Path.GetFullPath(project), new UTF8Encoding(false));
                if (File.Exists(file)) File.Replace(temp, file, null);
                else File.Move(temp, file);
            } finally { if (File.Exists(temp)) File.Delete(temp); }
        }
    }
}
