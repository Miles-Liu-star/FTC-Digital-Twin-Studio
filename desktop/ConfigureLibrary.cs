using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;

namespace Studio
{
    internal sealed partial class ConfigureRobot
    {
        enum NameAction { New, Duplicate, SaveAs, SaveAndActivate }
        NameAction naming;
        string duplicateSource;

        internal sealed class ProfileRow
        {
            public ProfileFile File { get; set; }
            public string Status { get; set; }
            public string Accent { get; set; }
            public bool CanDelete { get; set; }
            public string DeleteHint { get; set; }
        }

        ProfileRow LibraryRow(ProfileFile file)
        {
            bool active = ProfileStore.Same(file.Path, store.Active);
            bool locked = ProfileStore.Same(file.Path, store.Original);
            bool pending = active ? store.ActiveChanged : ProfileStore.Same(file.Path, store.Pending);
            bool invalid = active && store.RegistrationError;
            return new ProfileRow {
                File = file, CanDelete = !active && !locked,
                Status = (invalid ? "Configuration Error" : active ? "Active" : "Inactive") + (pending ? Ui.Pick("   ·   待应用", "   ·   Pending") : "") +
                    (locked ? Ui.Pick("   ·   启动配置", "   ·   Startup") : ""),
                Accent = invalid ? "#B40929" : pending ? "#955100" : active ? "#006C53" : "#5C6469",
                DeleteHint = locked ? Ui.Pick("启动配置受保护", "Protected launch configuration") : active ? Ui.Pick("请先激活其他配置", "Activate another configuration first") : Ui.Pick("删除此配置", "Delete configuration")
            };
        }

        void Library(string message = null)
        {
            draft = null;
            path = previous = null;
            dirty = false;
            hub = null;
            device = null;
            issues.ItemsSource = null;
            Navigate(Screen.Library);
            var profiles = Get<ItemsControl>("Profiles");
            profiles.ItemsSource = null;
            Run(delegate {
                bool empty = store.Empty && store.Pending == null && !store.RegistrationError;
                var rows = store.Files()
                    .Select(LibraryRow).ToArray();
                profiles.ItemsSource = rows;
                Label("Editing").Text = empty ? "No Robot Configuration" : "Available configurations   (" + rows.Length + ")";
                Label("PortHint").Visibility = Show(empty);
                if (empty) Label("PortHint").Text = Ui.Pick("No hardware has been configured yet.  点击 New Configuration 创建配置，或导入已有文件。", "No hardware yet. Create a configuration or import a file.");
                Label("Editing").ToolTip = null;
                Message(message ?? (rows.Length == 0 ? "" : store.Pending == null ? Ui.Pick("Edit 编辑配置。Activate 将所选配置应用到 Java HardwareMap。", "Edit a configuration or activate it in Java HardwareMap.") :
                    Ui.Pick("待应用配置为 “", "Pending profile “") + Path.GetFileNameWithoutExtension(store.Pending) + Ui.Pick("”。请选择 Activate 后再初始化。", "”. Activate before INIT.")));
            });
        }

        void BindFiles()
        {
            Btn("Back").Click += delegate { Back(); };
            Btn("Done").Click += delegate { Back(); };
            page.KeyDown += delegate(object sender, KeyEventArgs e) {
                if (e.Key == Key.Escape) {
                    if (!editor.IsEnabled) EndNaming();
                    else Back();
                    e.Handled = true;
                } else if (e.Key == Key.Enter && fileName.IsKeyboardFocused) {
                    Btn("ConfirmName").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    e.Handled = true;
                }
            };
            Get<ItemsControl>("Profiles").AddHandler(Button.ClickEvent, new RoutedEventHandler(ProfileCommand));
            Btn("RefreshProfiles").Click += delegate { Library(); };
            Btn("ReloadProfile").Click += delegate { if (CanLeave()) Run(() => Load(path)); };
            Btn("NewProfile").Click += delegate { Naming(NameAction.New); };
            Btn("SaveAs").Click += delegate { Naming(NameAction.SaveAs); };
            Btn("Save").Click += delegate {
                if (Original) Naming(NameAction.SaveAs);
                else Run(() => Save(path));
            };
            Btn("Apply").Click += async delegate {
                if (Original && dirty) { Naming(NameAction.SaveAndActivate); return; }
                try {
                    if (dirty) Save(path);
                    if (previous != File.ReadAllText(path)) throw new IOException(Ui.Pick("配置已在外部修改，请重新加载。", "File changed externally. Reload."));
                    await Activate(path);
                } catch (Exception error) { Message(error.Message, true); }
            };
            Btn("CancelName").Click += delegate { EndNaming(); };
            Btn("ConfirmName").Click += async delegate {
                string destination;
                try {
                    destination = store.Managed(fileName.Text);
                    if (File.Exists(destination)) throw new IOException(Ui.Pick("同名配置已存在，请更换名称。", "Name already exists."));
                    if (naming == NameAction.New) {
                        SetDraft(destination, RobotProfile.Create(), null);
                        Message(Ui.Pick("新草稿为空。添加硬件后点击 Save 保存到配置库。", "Empty draft. Add hardware and save to the library."));
                    } else if (naming == NameAction.Duplicate) {
                        string saved = File.ReadAllText(duplicateSource);
                        RobotProfile.Parse(saved);
                        string selected = store.Selected;
                        store.Save(destination, saved, null);
                        store.Select(selected);
                        Library(Ui.Pick("已复制为 “", "Copied to “") + fileName.Text + Ui.Pick("”。当前激活配置未改变。", "”. Active configuration unchanged."));
                    } else Save(destination);
                    EndNaming();
                } catch (Exception error) { Label("NameError").Text = error.Message; return; }
                if (naming == NameAction.SaveAndActivate) await Activate(destination);
            };
            Btn("ImportXml").Click += ChooseImport;
            Btn("ImportFromDraft").Click += ChooseImport;
            Btn("ExportXml").Click += delegate { Run(() => ExportConfiguration(draft, Name)); };
        }

        void ChooseImport(object sender, RoutedEventArgs args)
        {
            var dialog = new OpenFileDialog { Filter = "Robot Configuration (*.xml, *.json)|*.xml;*.json" };
            if (dialog.ShowDialog(window) == true) Run(() => ImportConfiguration(dialog.FileName));
        }

        async void ProfileCommand(object sender, RoutedEventArgs args)
        {
            var button = args.OriginalSource as Button;
            var row = button == null ? null : button.DataContext as ProfileRow;
            if (row == null || !editor.IsEnabled || screen != Screen.Library) return;
            var file = row.File;
            try {
                switch ((string)button.Tag) {
                    case "Edit": Load(file.Path); break;
                    case "Activate":
                        var candidate = RobotProfile.Parse(File.ReadAllText(file.Path));
                        var error = candidate.Validate().FirstOrDefault(i => i.Severity == "Error");
                        if (error != null) throw new InvalidDataException(error.Message);
                        await Activate(file.Path);
                        break;
                    case "Duplicate": Naming(NameAction.Duplicate, file.Path); break;
                    case "Export": ExportConfiguration(RobotProfile.Parse(File.ReadAllText(file.Path)), file.Name); break;
                    case "Delete":
                        if (!row.CanDelete || !confirm(Ui.Pick("删除已保存的配置 “", "Delete configuration “") + file.Name + Ui.Pick("”？此操作无法撤销。", "”? This cannot be undone."))) return;
                        store.Delete(file.Path);
                        Library(Ui.Pick("已删除 “", "Deleted “") + file.Name + "”。");
                        break;
                }
            } catch (Exception error) { Message("Configuration Error · " + file.Name + " · " + error.Message, true); }
        }

        void Naming(NameAction action, string source = null)
        {
            naming = action;
            duplicateSource = source;
            Label("NamingTitle").Text = action == NameAction.New ? "New Configuration" :
                action == NameAction.Duplicate ? "Duplicate Configuration" : "Save Configuration As";
            fileName.Text = action == NameAction.New ? "" : Path.GetFileNameWithoutExtension(source ?? path) + Ui.Pick(" 副本", " copy");
            Label("NameError").Text = "";
            editor.IsEnabled = false;
            Get<Grid>("Naming").Visibility = Visibility.Visible;
            fileName.Focus();
            fileName.SelectAll();
        }

        void EndNaming()
        {
            if (Get<Grid>("Naming").Visibility != Visibility.Visible) return;
            Get<Grid>("Naming").Visibility = Visibility.Collapsed;
            editor.IsEnabled = true;
            page.Focus();
        }

        void Load(string source)
        {
            string json = File.ReadAllText(source);
            var next = RobotProfile.Parse(json);
            SetDraft(source, next, json);
            Message(next.Legacy ? Ui.Pick("旧配置仅列出原文件声明的 Hub。请先检查建议接线，再另存为新配置。", "Check suggested wiring for this legacy profile before saving a copy.") :
                Ui.Pick("打开配置不会切换当前机器人。", "Opening a file does not switch robots."));
        }

        void SetDraft(string source, RobotProfile next, string json)
        {
            draft = next;
            path = source;
            previous = json;
            dirty = previous == null;
            hub = null;
            device = null;
            bank = null;
            slot = null;
            Navigate(Screen.Hubs);
        }

        void Save(string target)
        {
            string data = draft.Serialize();
            var saved = RobotProfile.Parse(data);
            store.Save(target, data, ProfileStore.Same(path, target) ? previous : null);
            // Follow the edited object through a rename without going back to the first Hub.
            if (hub != null) hub = saved.Hubs.Single(h => h.Id == hub.Id);
            if (device != null) device = saved.Devices.Single(d => d.Id == device.Id);
            path = target;
            previous = data;
            draft = saved;
            dirty = false;
            Draw(true);
            Message(Ui.Pick("已保存 “", "Saved “") + Name + Ui.Pick("”。点击 Activate 更新 HardwareMap。", "”. Activate to update HardwareMap."));
        }

        async Task Activate(string target)
        {
            editor.IsEnabled = false;
            Message(Ui.Pick("正在重新注册 HardwareMap…", "Registering hardware…"));
            try {
                await apply(target);
                Library(Ui.Pick("配置 “", "Profile “") + Path.GetFileNameWithoutExtension(target) + Ui.Pick("” 已应用，Java 已重新注册虚拟硬件。", "” applied. Hardware registered."));
            } catch (Exception error) {
                if (screen == Screen.Library) Library();
                else Draw(false);
                Message(error.Message, true);
            } finally { editor.IsEnabled = true; }
        }

        internal void ImportConfiguration(string file)
        {
            bool xml = ProfileStore.Same(Path.GetExtension(file), ".xml");
            RobotProfile baseline = draft;
            if (xml && baseline == null && File.Exists(store.Active)) {
                try { baseline = RobotProfile.Parse(File.ReadAllText(store.Active)); }
                catch (Exception error) {
                    if (!confirm(Ui.Pick("无法读取当前配置，无法沿用其仿真参数。继续仅导入 XML 接线吗？", "Cannot read current settings. Import XML wiring only?") +
                        Environment.NewLine + error.Message)) return;
                }
            }
            var candidate = xml ? RobotProfile.ImportXml(file, baseline) : RobotProfile.Parse(File.ReadAllText(file));
            string name = Path.GetFileNameWithoutExtension(file);
            if (name.Length > 55) name = name.Substring(0,55);
            string dest;
            int n = 1;
            do { dest = store.Managed(name + (xml ? " XML " : " JSON ") + n++); } while (File.Exists(dest));
            if (!CanLeave()) return;
            SetDraft(dest, candidate, null);
            Message(Ui.Pick("已作为新草稿载入。保存并激活后才会更新 HardwareMap。", "Draft loaded. Save and activate to update HardwareMap."));
        }

        void ExportConfiguration(RobotProfile profile, string name)
        {
            var dialog = new SaveFileDialog {
                Filter = "FTC Robot Configuration (*.xml)|*.xml|Studio Configuration (*.json)|*.json",
                AddExtension = true, FileName = name
            };
            if (dialog.ShowDialog(window) != true) return;
            WriteExport(profile, dialog.FileName);
        }

        internal void WriteExport(RobotProfile profile, string file)
        {
            file = Path.GetFullPath(file);
            bool xml = ProfileStore.Same(Path.GetExtension(file), ".xml");
            if (!xml && !ProfileStore.Same(Path.GetExtension(file), ".json"))
                throw new InvalidOperationException(Ui.Pick("仅可导出 .xml 或 .json 文件。", "Only .xml and .json exports are supported."));
            if (store.Files().Any(f => ProfileStore.Same(f.Path, file)) ||
                !xml && (ProfileStore.Same(Path.GetDirectoryName(file), Path.GetDirectoryName(store.Original)) ||
                    ProfileStore.Same(Path.GetDirectoryName(file), store.LibraryDirectory)))
                throw new InvalidOperationException(Ui.Pick("请导出到配置目录以外，避免覆盖启动文件、键位或已保存的机器人。", "Export outside the configuration directory to protect existing data."));
            File.WriteAllText(file, xml ? profile.ExportXml() : profile.Serialize(), new System.Text.UTF8Encoding(false));
            Message(xml ? Ui.Pick("已导出 FTC 接线 XML。安装、Pod 标定、输入值与场景只保存在 Studio JSON 中。", "Exported FTC XML. Mounts, calibration, inputs and scenes require JSON.") : Ui.Pick("已导出 Studio JSON。", "Exported Studio JSON."));
        }
    }
}
