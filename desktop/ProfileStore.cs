using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Studio
{
    internal sealed class ProfileFile
    {
        public string Path { get; private set; }
        public string Name { get { return System.IO.Path.GetFileNameWithoutExtension(Path); } }
        public ProfileFile(string path) { Path = path; }
    }

    // Keep the launch profile and input map outside the editable library. Only
    // the basename of an applied, managed profile can be restored at startup.
    internal sealed class ProfileStore
    {
        readonly string directory, marker;
        // Report the registry confirmed by Java, including legacy devices without Hub wiring.
        public bool Empty { get; set; }
        public bool RegistrationError { get; set; }
        public string ActiveLabel {
            get {
                if (Active == null) return "Not Configured";
                if (RegistrationError) return "Configuration Error";
                if (ActiveChanged) return Path.GetFileNameWithoutExtension(Active) + Ui.Pick("   ·   待重新激活", "   ·   Reactivate");
                return Empty ? "Not Configured" : Path.GetFileNameWithoutExtension(Active);
            }
        }
        public bool ActiveChanged { get; private set; }
        public readonly string Original;
        // Model selection belongs to this profile library, independent of pending
        // hardware edits and of whether a hardware profile has been activated.
        internal readonly RobotModelStore Models;
        internal ModelEntry CurrentModel { get; set; }
        internal string LibraryDirectory { get { return directory; } }
        public string Active { get; private set; }
        public string Pending { get; private set; }
        public string StartupError { get; private set; }
        public string Selected { get { return Pending ?? Active; } }

        public ProfileStore(string original, bool restoreSelection = true, string configDirectory = null)
        {
            Active = Original = String.IsNullOrEmpty(original) ? null : Path.GetFullPath(original);
            Empty = Active == null;
            // Keep existing user libraries and active markers, even without a launch file.
            directory = Original == null ? Path.Combine(configDirectory, "robots", "default")
                : Path.Combine(Path.GetDirectoryName(Original), "robots", Path.GetFileNameWithoutExtension(Original));
            Models = new RobotModelStore(this);
            CurrentModel = Models.Default;
            marker = Path.Combine(directory, "active.txt");
            if (!restoreSelection) return;
            try {
                if (!File.Exists(marker)) return;
                string[] lines = File.ReadAllLines(marker);
                if (lines.Length == 0) return;
                string name = lines[0];
                string path = Managed(name);
                if (!File.Exists(path)) throw new FileNotFoundException(Ui.Pick("找不到已应用的配置 ", "Missing active profile ") + name);
                Active = path;
                if (lines.Length > 1) {
                    ActiveChanged = true;
                    Pending = path;
                }
            } catch (Exception error) {
                StartupError = error.Message + Ui.Pick("。请检查配置库。", ". Check the configuration library.");
            }
        }

        public static bool Same(string a, string b)
        {
            return String.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }

        public IEnumerable<ProfileFile> Files()
        {
            if (Original != null) yield return new ProfileFile(Original);
            if (!Directory.Exists(directory)) yield break;
            foreach (string file in Directory.GetFiles(directory, "*.json").OrderBy(f => f)) {
                if (Same(Path.GetExtension(file), ".json")) yield return new ProfileFile(file);
            }
        }

        internal static void ValidateName(string name)
        {
            if (String.IsNullOrWhiteSpace(name) || name != name.Trim() || name.Length > 70 || name.EndsWith(".") ||
                name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                Regex.IsMatch(name, @"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(\.|$)", RegexOptions.IgnoreCase))
                throw new ArgumentException(Ui.Pick("请输入有效的 Windows 文件名，不需要 .json 后缀。", "Enter a valid Windows filename without .json."));
        }

        public string Managed(string name)
        {
            ValidateName(name);
            if (Same(name, Path.GetFileNameWithoutExtension(Original)))
                throw new ArgumentException(Ui.Pick("该名称已用于启动配置，请换一个名称。", "Name reserved by launch profile."));
            return Path.Combine(directory, name + ".json");
        }

        internal static void Write(string path, string data, bool replace)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try {
                File.WriteAllText(temp, data, new UTF8Encoding(false));
                if (replace && File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            } finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        public void Select(string path)
        {
            Pending = Same(path, Active) && !ActiveChanged ? null : path;
        }

        public void Save(string path, string content, string previous)
        {
            RequireManaged(path);
            if (previous != null && File.ReadAllText(path) != previous)
                throw new IOException(Ui.Pick("磁盘配置已经改变，请重新加载或另存为。", "File changed on disk. Reload or save a copy."));
            // Mark the old selection pending before replacing its file. A crash
            // between Save and Apply must never activate the edit on startup.
            if (Same(path, Active) && !ActiveChanged) {
                Write(marker, Path.GetFileNameWithoutExtension(path) + "\nPENDING", true);
                ActiveChanged = true;
                Pending = path;
            }
            Write(path, content, previous != null);
            Pending = path;
            if (previous!=null) RetireDevices(previous);
        }

        // A saved copy can legitimately share device IDs. Retire an ID only
        // after the last profile using it has explicitly removed the device.
        void RetireDevices(string previous)
        {
            try {
                if (!Directory.Exists(Path.Combine(directory,"models"))) return;
                var old=RobotProfile.Parse(previous);
                if (old.Legacy) return;
                var removed=old.Devices.Where(d=>d.Kind=="Motor" || d.Bank=="Servo").ToList();
                foreach (var file in Files()) {
                    var current=RobotProfile.Parse(File.ReadAllText(file.Path));
                    removed.RemoveAll(d=>current.Devices.Any(x=>x.Id==d.Id && x.Kind==d.Kind));
                    if (removed.Count==0) return;
                }
                Models.Retire(removed,this);
            } catch (Exception error) {
                // A damaged unrelated profile cannot authorize destructive cleanup.
                // Resolve still excludes the missing device at every installation.
                FieldAsset.Log("Deferred wiring cleanup: "+error.Message);
            }
        }

        public void Applied(string path)
        {
            if (!Same(path, Original)) RequireManaged(path);
            Active = path;
            ActiveChanged = false;
            Pending = null;
            Write(marker, Same(path, Original) ? "" : Path.GetFileNameWithoutExtension(path), true);
        }

        void RequireManaged(string path)
        {
            if (!Same(path, Managed(Path.GetFileNameWithoutExtension(path))))
                throw new InvalidOperationException(Ui.Pick("只能修改配置库内的用户配置。", "Only library profiles can be modified."));
        }

        public void Delete(string path)
        {
            RequireManaged(path);
            if (Same(path, Active)) throw new InvalidOperationException(Ui.Pick("请先应用其他配置。", "Apply another profile first."));
            File.Delete(path);
            if (Same(path, Pending)) Pending = ActiveChanged ? Active : null;
        }
    }
}
