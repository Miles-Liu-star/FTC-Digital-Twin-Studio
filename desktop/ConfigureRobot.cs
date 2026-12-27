using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;

namespace Studio
{
    // Edit a draft only. The owning StudioWindow serializes all JVM commands.
    internal sealed class ConfigureRobot
    {
        readonly Window window;
        readonly Grid host, page;
        readonly DockPanel workspace, editor;
        readonly ProfileStore store;
        readonly Func<string, Task> apply;
        readonly Func<string, bool> confirm;
        readonly Action changed;
        readonly ListBox hubs, ports, issues;
        readonly ComboBox files, type, owner, port, direction;
        readonly TextBox deviceName, hubName, fileName;
        RobotProfile draft;
        RobotHub hub;
        RobotDevice device;
        string path, previous, bank;
        int? slot;
        bool dirty, syncing, namingNew, applyCopy;

        T Get<T>(string name) { return (T)page.FindName(name); }
        Button Btn(string name) { return Get<Button>(name); }
        TextBlock Label(string name) { return Get<TextBlock>(name); }
        static Visibility Show(bool show) { return show ? Visibility.Visible : Visibility.Collapsed; }
        public bool Open { get { return host.Visibility == Visibility.Visible; } }
        bool Original { get { return ProfileStore.Same(path, store.Original); } }
        string Name { get { return Path.GetFileNameWithoutExtension(path); } }

        public ConfigureRobot(Window window, ProfileStore store, Func<string, Task> apply, Action changed,
            Func<string, bool> confirm)
        {
            this.window = window;
            this.store = store;
            this.apply = apply;
            this.confirm = confirm ?? Confirm;
            this.changed = changed;
            host = (Grid)window.FindName("ConfigureHost");
            workspace = (DockPanel)window.FindName("Workspace");
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("ConfigureRobot.xaml"))
                page = (Grid)XamlReader.Load(stream);
            host.Children.Add(page);
            editor = Get<DockPanel>("Editor");
            hubs = Get<ListBox>("Hubs");
            ports = Get<ListBox>("Ports");
            issues = Get<ListBox>("Issues");
            files = Get<ComboBox>("Profiles");
            type = Get<ComboBox>("DeviceKind");
            owner = Get<ComboBox>("DeviceHub");
            port = Get<ComboBox>("DevicePort");
            direction = Get<ComboBox>("MotorDirection");
            deviceName = Get<TextBox>("DeviceName");
            hubName = Get<TextBox>("HubName");
            fileName = Get<TextBox>("FileName");
            direction.ItemsSource = new[] { "FORWARD", "REVERSE" };
            BindFiles();
            BindDevices();
        }

        public void Enter()
        {
            workspace.Visibility = Visibility.Collapsed;
            host.Visibility = Visibility.Visible;
            page.Focus();
            try { Load(store.Selected); }
            catch (Exception error) {
                // Never leave an earlier draft on screen after a failed reopen.
                path = store.Selected;
                dirty = false;
                Get<Grid>("DraftFields").Visibility = Visibility.Hidden;
                issues.ItemsSource = null;
                Btn("Save").IsEnabled = Btn("SaveAs").IsEnabled = Btn("Apply").IsEnabled = false;
                Btn("DeleteProfile").IsEnabled = false;
                Btn("ReloadProfile").IsEnabled = true;
                Label("Editing").Text = Name + "   ·   读取失败";
                Label("Active").Text = "当前配置   " + Path.GetFileNameWithoutExtension(store.Active);
                files.ItemsSource = null;
                Run(RefreshFiles);
                Message(error.Message + " 请重新加载、选择其他配置或新建。", true);
            }
        }

        public bool CanLeave()
        {
            return !Open || (editor.IsEnabled && (!dirty || confirm("还有未保存的修改，确定放弃这些修改吗？")));
        }

        bool Confirm(string message)
        {
            return MessageBox.Show(window, message, "Configure Robot", MessageBoxButton.YesNo,
                MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;
        }

        void Run(Action action)
        {
            try { action(); }
            catch (Exception error) { Message(error.Message, true); }
        }

        void Message(string text, bool error = false)
        {
            var label = Label("Feedback");
            label.Text = text;
            label.ToolTip = text;
            label.Foreground = error ? Brushes.Firebrick : Brushes.Teal;
        }

        void BindFiles()
        {
            Btn("Back").Click += delegate {
                if (!CanLeave()) return;
                dirty = false;
                host.Visibility = Visibility.Collapsed;
                workspace.Visibility = Visibility.Visible;
                workspace.Focus();
                changed();
            };
            Btn("LoadProfile").Click += delegate {
                var selected = files.SelectedItem as ProfileFile;
                if (selected != null && CanLeave()) Run(() => Load(selected.Path));
            };
            Btn("LoadProfile").IsEnabled = false;
            files.SelectionChanged += delegate { Btn("LoadProfile").IsEnabled = files.SelectedItem != null; };
            Btn("ReloadProfile").Click += delegate { if (CanLeave()) Run(() => Load(path)); };
            Btn("NewProfile").Click += delegate { if (CanLeave()) Naming(true, false); };
            Btn("SaveAs").Click += delegate { Naming(false, false); };
            Btn("Save").Click += delegate {
                if (Original) Naming(false, false);
                else Run(() => Save(path));
            };
            Btn("Apply").Click += async delegate { await Apply(); };
            Btn("DeleteProfile").Click += delegate {
                if (!CanLeave() || !confirm("删除已保存的配置 “" + Name + "”？此操作无法撤销。")) return;
                Run(delegate { store.Delete(path); Load(store.Active); });
            };
            Btn("CancelName").Click += delegate { EndNaming(); };
            Btn("ConfirmName").Click += async delegate {
                try {
                    string destination = store.Managed(fileName.Text);
                    if (File.Exists(destination)) throw new IOException("同名配置已存在，请更换名称。");
                    if (namingNew) {
                        SetDraft(destination, RobotProfile.Create(), null);
                        Message("已创建一个虚拟 Control Hub。选择空闲端口即可添加设备。");
                    } else Save(destination);
                    EndNaming();
                    if (applyCopy) await Apply();
                } catch (Exception error) { Label("NameError").Text = error.Message; }
            };
        }

        void Naming(bool create, bool thenApply)
        {
            namingNew = create;
            applyCopy = thenApply;
            Label("NamingTitle").Text = create ? "新建机器人配置" : "另存为新配置";
            fileName.Text = create ? "" : Name + " 副本";
            Label("NameError").Text = "";
            editor.IsEnabled = false;
            Get<Grid>("Naming").Visibility = Visibility.Visible;
            fileName.Focus();
            fileName.SelectAll();
        }

        void EndNaming()
        {
            Get<Grid>("Naming").Visibility = Visibility.Collapsed;
            editor.IsEnabled = true;
            page.Focus();
        }

        void Load(string source)
        {
            string json = File.ReadAllText(source);
            var next = RobotProfile.Parse(json);
            store.Select(source);
            SetDraft(source, next, json);
            Message(next.Legacy ? "旧版配置的虚拟接线为建议值。请核对并另存，原文件保持不变。" :
                store.Pending != null ? "已加载，点击应用配置以更新 HardwareMap。" : "已从磁盘加载。");
        }

        void SetDraft(string source, RobotProfile next, string json)
        {
            draft = next;
            path = source;
            previous = json;
            dirty = previous == null;
            hub = draft.Hubs.FirstOrDefault();
            device = null;
            bank = null;
            slot = null;
            Get<Grid>("DraftFields").Visibility = Visibility.Visible;
            Draw(true);
            RefreshFiles();
        }

        void RefreshFiles()
        {
            var library = store.Files().ToArray();
            files.ItemsSource = library;
            files.SelectedItem = library.FirstOrDefault(f => ProfileStore.Same(f.Path, path));
            files.ToolTip = path;
        }

        void Save(string target)
        {
            string data = draft.Serialize();
            store.Save(target, data, ProfileStore.Same(path, target) ? previous : null);
            SetDraft(target, RobotProfile.Parse(data), data);
            Message("已保存 “" + Name + "”。点击应用配置以更新 HardwareMap。");
        }

        async Task Apply()
        {
            if (Original && dirty) { Naming(false, true); return; }
            editor.IsEnabled = false;
            try {
                if (dirty) Save(path);
                if (previous != File.ReadAllText(path)) throw new IOException("配置已在外部修改，请重新加载。");
                Message("正在初始化 HardwareMap…");
                await apply(path);
                Draw(true);
                Message("配置 “" + Name + "” 已应用，Java 已重新注册虚拟硬件。");
            } catch (Exception error) {
                Message(error.Message, true);
            } finally { editor.IsEnabled = true; }
        }

        void BindDevices()
        {
            hubs.SelectionChanged += delegate {
                if (syncing || hubs.SelectedIndex < 0) return;
                Select(draft.Hubs[hubs.SelectedIndex], null);
            };
            ports.SelectionChanged += delegate {
                var row = ports.SelectedItem as PortRow;
                if (syncing || row == null) return;
                device = row.Device;
                bank = row.Bank;
                slot = row.Port;
                Sync(Inspect);
            };
            issues.SelectionChanged += delegate {
                var issue = issues.SelectedItem as ProfileIssue;
                if (syncing || issue == null || (issue.Hub == null && issue.Device == null)) return;
                Select(issue.Hub ?? draft.Hubs.FirstOrDefault(), issue.Device);
                if (device != null) { deviceName.Focus(); deviceName.SelectAll(); }
                else { hubName.Focus(); hubName.SelectAll(); }
            };
            Btn("EditHub").Click += delegate { Select(hub, null); hubName.Focus(); hubName.SelectAll(); };
            Btn("AddHub").Click += delegate {
                int n = 1;
                while (draft.Hubs.Any(h => h.Name == "Expansion Hub " + n)) n++;
                hub = RobotHub.Create(false, "Expansion Hub " + n);
                draft.Hubs.Add(hub);
                dirty = true;
                Select(hub, null);
                hubName.Focus();
                hubName.SelectAll();
            };
            Btn("DeleteHub").Click += delegate {
                if (hub == null || hub.Type != "ExpansionHub" || draft.Devices.Any(d => d.Hub == hub)) return;
                draft.Hubs.Remove(hub);
                dirty = true;
                Select(draft.Hubs.FirstOrDefault(), null);
            };
            hubName.TextChanged += delegate {
                if (syncing || hub == null) return;
                hub.Name = hubName.Text;
                Edit(false);
            };
            deviceName.TextChanged += delegate {
                if (syncing || device == null) return;
                device.Name = deviceName.Text;
                Edit(false);
            };
            type.SelectionChanged += delegate {
                if (syncing || type.SelectedIndex < 0 || bank == null) return;
                if (type.SelectedIndex == 0) { Remove(); return; }
                string kind = bank == "Motor" ? "Motor" : type.SelectedIndex == 1 ? "Servo" : "CRServo";
                if (device == null) {
                    device = RobotDevice.Create(kind, hub, slot, "");
                    draft.Devices.Add(device);
                } else device.Kind = kind;
                Edit(true);
                deviceName.Focus();
            };
            owner.SelectionChanged += delegate {
                if (syncing || device == null || owner.SelectedItem == null) return;
                hub = device.Hub = (RobotHub)owner.SelectedItem;
                Edit(true);
            };
            port.SelectionChanged += delegate {
                if (syncing || device == null || port.SelectedIndex < 0) return;
                slot = device.Port = port.SelectedIndex;
                Edit(true);
            };
            direction.SelectionChanged += delegate {
                if (syncing || device == null || direction.SelectedIndex < 0) return;
                device.Direction = (string)direction.SelectedItem;
                Edit(false);
            };
            Btn("RemoveDevice").Click += delegate { Remove(); };
        }

        void Select(RobotHub target, RobotDevice selected)
        {
            hub = target;
            device = selected;
            bank = selected == null ? null : selected.Bank;
            slot = selected == null ? null : selected.Port;
            Draw(true);
        }

        void Remove()
        {
            if (device == null) return;
            draft.Devices.Remove(device);
            if (device.PortCount == 0 || !slot.HasValue || slot < 0 || slot >= device.PortCount) bank = null;
            device = draft.Devices.FirstOrDefault(d => d.Hub == hub && d.Bank == bank && d.Port == slot);
            Edit(true);
        }

        void Edit(bool inspector)
        {
            dirty = true;
            Message("");
            Draw(inspector);
        }

        void Sync(Action update)
        {
            syncing = true;
            try { update(); }
            finally { syncing = false; }
        }

        void Draw(bool inspector)
        {
            Sync(delegate {
                var validation = draft.Validate();
                bool valid = !validation.Any(i => i.Severity == "Error");
                issues.ItemsSource = validation.OrderBy(i => i.Severity == "Error" ? 0 : i.Severity == "Warning" ? 1 : 2).ToArray();
                if (issues.Items.Count != 0) issues.ScrollIntoView(issues.Items[0]);
                string status = dirty ? "未保存" : store.Pending != null ? "未应用" : "当前配置";
                Label("Editing").Text = Name + "   ·   " + status;
                Label("Active").Text = "当前配置   " + Path.GetFileNameWithoutExtension(store.Active);
                Label("Active").ToolTip = store.Active;
                Btn("Save").IsEnabled = valid && dirty;
                Btn("Save").ToolTip = Original ? "启动配置受保护，修改会另存为副本。" : "保存当前配置";
                Btn("SaveAs").IsEnabled = valid;
                Btn("Apply").IsEnabled = valid;
                Btn("Apply").Content = dirty ? "保存并应用" : draft.Legacy ? "应用原始配置" : "应用配置";
                Btn("Apply").ToolTip = !dirty && draft.Legacy ? "沿用原文件接线。要应用建议端口，请先另存为。" :
                    "保存有效更改，再由 Java Runtime 重建 HardwareMap";
                Btn("ReloadProfile").IsEnabled = previous != null;
                Btn("DeleteProfile").IsEnabled = previous != null && !Original && !ProfileStore.Same(path, store.Active);
                Btn("DeleteProfile").ToolTip = Original ? "启动配置受保护" : "仅可删除已保存且未应用的配置";
                hubs.ItemsSource = draft.Hubs.Select(h => new {
                    Title = h.Name, Detail = HubType(h) + "  ·  " + draft.Devices.Count(d => d.Hub == h) + " 设备"
                }).ToArray();
                hubs.SelectedItem = null;
                hubs.SelectedIndex = draft.Hubs.IndexOf(hub);
                if (hubs.SelectedItem != null) hubs.ScrollIntoView(hubs.SelectedItem);
                Label("HubTitle").Text = hub == null ? "未配置 Hub" : hub.Name;
                Btn("EditHub").IsEnabled = hub != null;
                var rows = Rows(validation).ToArray();
                ports.ItemsSource = rows;
                ports.SelectedItem = rows.FirstOrDefault(r => device != null ? r.Device == device :
                    bank != null && r.Device == null && r.Bank == bank && r.Port == slot);
                if (ports.SelectedItem != null) ports.ScrollIntoView(ports.SelectedItem);
                if (inspector) Inspect();
            });
        }

        string HubType(RobotHub h)
        {
            return h.Type == "ControlHub" ? "Control Hub" : h.Type == "ExpansionHub" ? "Expansion Hub" : "未知 Hub";
        }

        IEnumerable<PortRow> Rows(List<ProfileIssue> validation)
        {
            if (hub == null) yield break;
            foreach (string group in new[] { "Motor", "Servo" }) {
                for (int index = 0; index < (group == "Motor" ? 4 : 6); index++) {
                    var occupants = draft.Devices.Where(d => d.Hub == hub && d.Bank == group && d.Port == index);
                    foreach (var d in occupants.DefaultIfEmpty()) yield return new PortRow(group, index, d, validation);
                }
            }
            foreach (var d in draft.Devices.Where(d => (d.Hub ?? draft.Hubs.First()) == hub &&
                (d.PortCount == 0 || d.Hub == null || !d.Port.HasValue || d.Port < 0 || d.Port >= d.PortCount)))
                yield return new PortRow(d.Bank, d.Port, d, validation);
        }

        void Inspect()
        {
            bool editing = device != null || bank != null;
            Get<StackPanel>("HubFields").Visibility = Show(!editing && hub != null);
            Get<StackPanel>("DeviceFields").Visibility = Show(editing);
            Label("InspectorTitle").Text = editing ? (device == null ? "添加设备" : "编辑设备") : "Hub 属性";
            Label("InspectorHint").Text = "";
            if (!editing) {
                if (hub == null) return;
                hubName.Text = hub.Name;
                Label("HubId").Text = hub.Id;
                Label("HubType").Text = HubType(hub);
                int motors = draft.Devices.Count(d => d.Hub == hub && d.Bank == "Motor");
                int servos = draft.Devices.Count(d => d.Hub == hub && d.Bank == "Servo");
                Label("HubSlots").Text = "电机  " + motors + " / 4     舵机  " + servos + " / 6";
                Btn("DeleteHub").Visibility = Show(hub.Type == "ExpansionHub");
                Btn("DeleteHub").IsEnabled = !draft.Devices.Any(d => d.Hub == hub);
                Btn("DeleteHub").ToolTip = "请先移除或转移该 Hub 上的设备。";
                Label("InspectorHint").Text = "在中间选择端口，右侧即可添加或编辑设备。";
                return;
            }
            bool motor = bank == "Motor";
            bool actuator = motor || bank == "Servo";
            type.ItemsSource = motor ? new[] { "未连接", "DC Motor" } :
                actuator ? new[] { "未连接", "Servo", "Continuous Rotation Servo" } : new[] { bank };
            type.SelectedIndex = device == null || !actuator ? 0 : device.Kind == "CRServo" ? 2 : 1;
            type.IsEnabled = actuator;
            deviceName.IsEnabled = device != null;
            deviceName.Text = device == null ? "" : device.Name;
            Get<Grid>("Wiring").Visibility = Show(actuator);
            owner.ItemsSource = draft.Hubs.ToArray();
            owner.SelectedItem = device == null ? hub : device.Hub;
            port.ItemsSource = Enumerable.Range(0, motor ? 4 : 6).ToArray();
            port.SelectedItem = slot;
            owner.IsEnabled = port.IsEnabled = device != null;
            Get<StackPanel>("DirectionField").Visibility = Show(motor && device != null);
            direction.SelectedItem = device == null ? null : device.Direction;
            Btn("RemoveDevice").Visibility = Show(device != null);
            Label("Support").Text = device == null ? "空闲端口 · 请先选择设备类型" :
                device.Kind == "CRServo" ? "支持功率与方向指令，未模拟实体转速。" :
                !actuator ? "已支持仿真 · 保留原传感器参数" : "已支持仿真";
            Label("InspectorHint").Text = !actuator && device != null && device.Hub == null ?
                "配置未提供此传感器的 Hub 接线。此处仅展示已有设备。" : "";
        }

        sealed class PortRow
        {
            public RobotDevice Device;
            public string Bank;
            public int? Port;
            public string Title { get; private set; }
            public string Kind { get; private set; }
            public string PortLabel { get; private set; }
            public string Status { get; private set; }
            public string Accent { get; private set; }
            public string Color { get; private set; }
            public string Icon { get; private set; }
            public string Tip { get; private set; }

            public PortRow(string bank, int? port, RobotDevice device, List<ProfileIssue> validation)
            {
                Bank = bank;
                Port = port;
                Device = device;
                bool error = device != null && validation.Any(i => i.Device == device && i.Severity == "Error");
                bool motor = bank == "Motor";
                PortLabel = (motor ? "M" : bank == "Servo" ? "S" : "") + (port.HasValue ? port.ToString() : "—");
                Kind = motor ? "DC Motor" : device != null && device.Kind == "CRServo" ? "CR Servo" : bank;
                Title = device == null ? "＋  添加设备" : String.IsNullOrWhiteSpace(device.Name) ? "待命名" : device.Name;
                Status = error ? "错误" : device == null ? "空闲" : device.Hub == null ? "未接线" : "已占用";
                Accent = error ? "#BB0B28" : device == null ? "#71839B" : "#077660";
                Color = device == null ? "#5D76A3" : "#172944";
                Icon = motor ? "M0,5 H15 V17 H0 Z M15,11 H21 M3,2 H12 M3,20 H12" :
                    bank == "Servo" ? "M1,9 H19 V19 H1 Z M10,9 V3 M2,3 H18" : "M1,1 H19 V19 H1 Z M6,6 H14 V14 H6 Z";
                Tip = Title + " · " + Kind + " · " + PortLabel;
            }
        }
    }
}
