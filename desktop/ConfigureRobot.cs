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
    internal sealed partial class ConfigureRobot
    {
        readonly Window window;
        readonly Grid host, page;
        readonly DockPanel workspace, editor;
        readonly ProfileStore store;
        readonly Func<string, Task> apply;
        readonly Func<string, bool> confirm;
        readonly Action changed;
        readonly ListBox issues;
        readonly ComboBox type, owner, port, direction;
        readonly TextBox deviceName, hubName, fileName;
        RobotProfile draft;
        RobotHub hub;
        RobotDevice device;
        string path, previous, bank;
        int? slot;
        bool dirty, syncing;

        T Get<T>(string name) { return (T)page.FindName(name); }
        Button Btn(string name) { return Get<Button>(name); }
        TextBlock Label(string name) { return Get<TextBlock>(name); }
        static Visibility Show(bool show) { return show ? Visibility.Visible : Visibility.Collapsed; }
        internal ResourceDictionary EditorStyles { get { return page.Resources; } }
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
            issues = Get<ListBox>("Issues");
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
            BindSensors();
        }

        public void Enter()
        {
            workspace.Visibility = Visibility.Collapsed;
            host.Visibility = Visibility.Visible;
            Library();
        }

        public bool CanLeave()
        {
            return !Open || (editor.IsEnabled && (!dirty || confirm(Ui.Pick("还有未保存的修改，确定放弃这些修改吗？", "Discard unsaved changes?"))));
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
            label.Visibility = Show(!String.IsNullOrEmpty(text));
            label.Text = text;
            label.ToolTip = text;
            label.Foreground = error ? Brushes.Firebrick : Brushes.Teal;
        }

        enum Screen { Library, Hubs, Categories, Ports, HubSettings, DeviceSettings }
        Screen screen;
        int category;

        void Back()
        {
            if (!editor.IsEnabled) return;
            switch (screen) {
                case Screen.Library:
                    host.Visibility = Visibility.Collapsed;
                    workspace.Visibility = Visibility.Visible;
                    workspace.Focus();
                    changed();
                    break;
                case Screen.Hubs:
                    if (CanLeave()) Library();
                    break;
                case Screen.HubSettings:
                case Screen.Categories:
                    hub = null;
                    Navigate(Screen.Hubs);
                    break;
                case Screen.Ports:
                    Navigate(Screen.Categories);
                    break;
                case Screen.DeviceSettings:
                    device = null;
                    bank = null;
                    slot = null;
                    Navigate(Screen.Ports);
                    break;
            }
        }

        void Navigate(Screen target)
        {
            screen = target;
            bool library = target == Screen.Library;
            Get<StackPanel>("LibraryActions").Visibility = Show(library);
            Get<StackPanel>("EditActions").Visibility = Show(!library);
            Get<ItemsControl>("Profiles").Visibility = Show(library);
            Get<Grid>("DraftFields").Visibility = issues.Visibility = Show(!library);
            Get<ItemsControl>("Hubs").Visibility = Show(target == Screen.Hubs);
            Get<ItemsControl>("Categories").Visibility = Show(target == Screen.Categories);
            Get<StackPanel>("PortList").Visibility = Show(target == Screen.Ports);
            Get<StackPanel>("Settings").Visibility = Show(target == Screen.HubSettings || target == Screen.DeviceSettings);
            Btn("ImportFromDraft").Visibility = Show(target == Screen.Hubs);
            Btn("EditHub").Visibility = Show(target == Screen.Categories);
            Btn("Done").Visibility = Show(target == Screen.HubSettings || target == Screen.DeviceSettings);
            Label("BackLabel").Text = library ? "Driver Station" : "Back";
            Label("PageTitle").Text = library ? "Robot Configurations" : target == Screen.Hubs ? "Hub List" :
                target == Screen.Categories ? "Device Categories" : target == Screen.Ports ? CategoryTitles[category] :
                target == Screen.HubSettings ? "Hub Settings" : "Device Settings";
            Label("Active").ToolTip = store.Active;
            Label("Active").Text = store.ActiveLabel;
            Label("DraftStatus").Visibility = Show(!library);
            Label("PortHint").Visibility = Show(target == Screen.Ports);
            Message("");
            if (library) {
                Btn("ReviewWiring").Visibility = Btn("AddHub").Visibility = Visibility.Collapsed;
            } else Draw(true);
            Get<ScrollViewer>("PageScroll").ScrollToTop();
            page.Focus();
        }

        void BindRows(string name, Action<int> open)
        {
            var list = Get<ItemsControl>(name);
            list.AddHandler(Button.ClickEvent, new RoutedEventHandler(delegate(object sender, RoutedEventArgs args) {
                var button = args.OriginalSource as Button;
                if (button == null || !button.IsEnabled || list.Visibility != Visibility.Visible) return;
                int index = list.Items.IndexOf(button.DataContext);
                if (index >= 0) open(index);
            }));
        }

        bool CanDeleteHub {
            get {
                return hub != null && !draft.Legacy && (hub.Type == "ExpansionHub" || draft.Hubs.Count == 1)
                    && !draft.Devices.Any(d => d.Hub == hub && (d.Kind != "IMU" || hub.Type != "ControlHub"));
            }
        }

        void BindDevices()
        {
            BindRows("Hubs", index => {
                hub = draft.Hubs[index];
                Navigate(Screen.Categories);
            });
            BindRows("Categories", index => {
                category = index;
                Navigate(Screen.Ports);
            });
            BindRows("Ports", index => {
                var row = (PortRow)Get<ItemsControl>("Ports").Items[index];
                device = row.Device;
                bank = row.Bank;
                slot = row.Port;
                Navigate(Screen.DeviceSettings);
            });
            issues.SelectionChanged += delegate {
                var issue = issues.SelectedItem as ProfileIssue;
                if (syncing || issue == null || (issue.Hub == null && issue.Device == null)) return;
                hub = issue.Hub ?? draft.Hubs.FirstOrDefault();
                if (hub == null) return;
                device = issue.Device;
                if (device != null) {
                    bank = device.Bank;
                    slot = device.Port;
                    category = CategoryOf(device);
                    Navigate(Screen.DeviceSettings);
                    deviceName.Focus();
                    deviceName.SelectAll();
                } else {
                    Navigate(Screen.HubSettings);
                    hubName.Focus();
                    hubName.SelectAll();
                }
            };
            Btn("ReviewWiring").Click += delegate {
                Run(delegate {
                    draft = RobotProfile.Parse(draft.Serialize());
                    dirty = true;
                    Navigate(Screen.Hubs);
                    Message(Ui.Pick("以下为旧版配置的虚拟接线建议，尚未保存或应用。请核对 Hub、设备端口和 IMU。", "Unsaved wiring suggestions. Verify Hubs, ports and IMU."));
                });
            };
            Btn("EditHub").Click += delegate { Navigate(Screen.HubSettings); };
            Btn("AddHub").Click += delegate {
                hub = draft.AddHub();
                dirty = true;
                Navigate(Screen.HubSettings);
                hubName.Focus();
                hubName.SelectAll();
            };
            Btn("DeleteHub").Click += delegate {
                if (!CanDeleteHub) return;
                draft.Devices.RemoveAll(d => d.Hub == hub && d.Kind == "IMU");
                draft.Hubs.Remove(hub);
                dirty = true;
                Back();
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
                if (syncing || type.SelectedIndex < 0 || bank == null || BuiltIn) return;
                if (type.SelectedIndex == 0) { Remove(); return; }
                string kind = Kinds()[type.SelectedIndex - 1];
                if (device == null) {
                    device = RobotDevice.Create(kind, hub, slot, "");
                    draft.Devices.Add(device);
                }
                device.Defaults(kind);
                category = CategoryOf(device);
                Edit(true);
                deviceName.Focus();
            };
            owner.SelectionChanged += delegate {
                if (syncing || device == null || BuiltIn || owner.SelectedItem == null) return;
                hub = device.Hub = (RobotHub)owner.SelectedItem;
                Edit(true);
            };
            port.SelectionChanged += delegate {
                if (syncing || device == null || BuiltIn || port.SelectedIndex < 0) return;
                slot = port.SelectedIndex;
                device.SetPort(slot);
                Edit(true);
            };
            direction.SelectionChanged += delegate {
                if (syncing || device == null || direction.SelectedIndex < 0) return;
                device.Direction = (string)direction.SelectedItem;
                Edit(false);
            };
            Btn("RemoveDevice").Click += delegate { Remove(); };
        }

        void Remove()
        {
            if (device == null || BuiltIn) return;
            draft.Devices.Remove(device);
            dirty = true;
            Back();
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
                if (draft.Legacy) {
                    foreach (var info in validation.Where(i => i.Severity == "Info"))
                        info.Message = Ui.Pick("原文件声明 ", "Declared: ") + draft.DeclaredHubCount + Ui.Pick(" 个 Hub，建议接线使用 ", " Hubs, suggested wiring uses ") + draft.Hubs.Count + Ui.Pick(" 个虚拟 Hub。", " virtual Hubs.");
                }
                bool valid = !validation.Any(i => i.Severity == "Error");
                issues.ItemsSource = validation.OrderBy(i => i.Severity == "Error" ? 0 : i.Severity == "Warning" ? 1 : 2).ToArray();
                if (issues.Items.Count != 0) issues.ScrollIntoView(issues.Items[0]);
                bool active = ProfileStore.Same(path, store.Active);
                string context = Name;
                if (hub != null) context += "    ›    " + hub.Name;
                if (screen == Screen.Ports || screen == Screen.DeviceSettings) context += "    ›    " + CategoryTitles[category];
                if (screen == Screen.DeviceSettings) context += "    ›    Port " + slot;
                Label("Editing").Text = context;
                Label("Editing").ToolTip = context;
                Label("DraftStatus").Text = dirty ? Ui.Pick("未保存", "Unsaved") : active && store.ActiveChanged ? Ui.Pick("待重新激活", "Reactivate") :
                    active ? "Active" : ProfileStore.Same(path, store.Pending) ? Ui.Pick("已保存 · 待应用", "Saved · Pending") : "Inactive";
                Label("Active").Text = store.ActiveLabel;
                Btn("Save").IsEnabled = valid && dirty;
                Btn("Save").ToolTip = Original ? Ui.Pick("启动配置受保护，修改会另存为副本。", "Protected startup file. Changes require a copy.") : Ui.Pick("保存当前配置", "Save configuration");
                Btn("ExportXml").IsEnabled = Btn("SaveAs").IsEnabled = valid;
                Btn("Apply").IsEnabled = valid;
                Btn("Apply").Content = dirty ? "Save & Activate" : "Activate";
                Btn("Apply").ToolTip = !dirty && draft.Legacy ? Ui.Pick("使用原始文件。应用建议端口前，请先另存为。", "Original file. Save a copy before applying suggested ports.") :
                    Ui.Pick("由 Java Runtime 重建 HardwareMap", "Rebuild HardwareMap in Java");
                Btn("ReloadProfile").IsEnabled = previous != null;
                Btn("ReviewWiring").Visibility = Show(screen == Screen.Hubs && draft.Legacy);
                Btn("AddHub").Visibility = Show(screen == Screen.Hubs && !draft.Legacy);
                Btn("AddHub").Content = draft.Hubs.Any(h => h.Type == "ControlHub")
                    ? "Add Expansion Hub" : "Add Control Hub + IMU";
                if (screen == Screen.Hubs) {
                    Get<ItemsControl>("Hubs").ItemsSource = draft.Hubs.Take(draft.DeclaredHubCount).Select(h => new {
                        Hub = h, Detail = HubType(h) + "   ·   " + h.Id,
                        Status = validation.Any(i => i.Hub == h && i.Severity == "Error") ? Ui.Pick("配置错误", "Configuration error") :
                            draft.Devices.Count(d => d.Hub == h) + Ui.Pick(" 个设备", " devices") + (draft.Legacy ? Ui.Pick("   ·   建议接线", "   ·   Suggested wiring") : "")
                    }).ToArray();
                    Label("PortHint").Visibility = Show(draft.DeclaredHubCount == 0);
                    if (draft.DeclaredHubCount == 0) {
                        Label("PortHint").Text = draft.Legacy ? Ui.Pick("原文件未声明 Hub。点击 Review Wiring 检查旧版配置的虚拟接线建议。", "No Hubs declared. Review wiring suggestions.") : Ui.Pick("No hardware has been configured yet.  点击 Add Control Hub + IMU 开始配置。", "No hardware yet. Choose Add Control Hub + IMU.");
                    }
                } else if (screen == Screen.Categories) {
                    Get<ItemsControl>("Categories").ItemsSource = CategoryTitles.Select((title, index) => {
                        int count = draft.Devices.Count(d => d.Hub == hub && CategoryOf(d) == index);
                        return new { Title = title, CountText = count + (count == 1 ? " Device" : " Devices") };
                    }).ToArray();
                } else if (screen == Screen.Ports) {
                    Label("PortHint").Text = CategoryHints[category];
                    Get<ItemsControl>("Ports").ItemsSource = Rows(validation).ToArray();
                } else {
                    if (inspector) Inspect();
                    Label("RegistrationState").Text = RegistrationText(device);
                }
            });
        }

        string HubType(RobotHub h)
        {
            return h.Type == "ControlHub" ? "Control Hub" : h.Type == "ExpansionHub" ? "Expansion Hub" : Ui.Pick("未知 Hub", "Unknown Hub");
        }

        string RegistrationText(RobotDevice target)
        {
            if (target == null) return "";
            if (dirty || store.ActiveChanged || !ProfileStore.Same(path, store.Active) || draft.Legacy)
                return Ui.Pick("未核对注册状态 · 激活保存的接线后可查看 Java 注册结果", "Activate saved wiring to check registration");
            var registry = (ItemsControl)window.FindName("Registry");
            var row = registry.Items.Cast<Registration>().FirstOrDefault(r =>
                r.id == target.Id && r.name == target.Name && r.hub == hub.Name && r.port == target.Port &&
                (target.Bank != "I2C" || (r.bus == target.Port && Object.Equals(r.address, Value(target.Wiring, "address")))));
            return row == null ? Ui.Pick("无匹配的注册记录", "No matching registration") : Ui.Pick("最近一次 HardwareMap · ", "Last HardwareMap · ") + row.status +
                (String.IsNullOrEmpty(row.reason) ? "" : "   ·   " + row.reason);
        }

        IEnumerable<PortRow> Rows(List<ProfileIssue> validation)
        {
            string group = Banks[category];
            for (int index = 0; index < SensorCatalog.Count(group); index++) {
                var occupants = draft.Devices.Where(d => d.Hub == hub && d.Bank == group && d.Port == index).ToArray();
                foreach (var d in occupants) yield return new PortRow(group, index, d, validation, false);
                bool reserved = group == "I2C" && hub.Type == "ControlHub" && index == 0;
                if (occupants.Length == 0 || group == "I2C" && !reserved)
                    yield return new PortRow(group, index, null, validation, reserved);
            }
            foreach (var d in draft.Devices.Where(d => (d.Hub ?? draft.Hubs.First()) == hub &&
                d.Bank == group && (d.Hub == null || !d.Port.HasValue || d.Port < 0 || d.Port >= d.PortCount)))
                yield return new PortRow(group, d.Port, d, validation, false);
        }

        void Inspect()
        {
            bool editing = screen == Screen.DeviceSettings;
            Get<StackPanel>("HubFields").Visibility = Show(!editing && hub != null);
            Get<Grid>("DeviceFields").Visibility = Show(editing);
            Label("InspectorTitle").Text = editing ? (device == null ? "Add Device" : SensorCatalog.Labels[device.Kind]) : Ui.Pick("Hub 属性", "Hub settings");
            Label("InspectorHint").Text = "";
            if (!editing) {
                if (hub == null) return;
                hubName.Text = hub.Name;
                Get<TextBox>("SceneTargets").Text = draft.SceneText;
                Label("HubId").Text = hub.Id;
                Label("HubType").Text = HubType(hub);
                int motors = draft.Devices.Count(d => d.Hub == hub && d.Bank == "Motor");
                int servos = draft.Devices.Count(d => d.Hub == hub && d.Bank == "Servo");
                Label("HubSlots").Text = Ui.Pick("电机  ", "Motors  ") + motors + Ui.Pick(" / 4     舵机  ", " / 4     Servos  ") + servos + " / 6";
                Btn("DeleteHub").Content = Ui.Pick("删除 ", "Remove ") + HubType(hub);
                Btn("DeleteHub").IsEnabled = CanDeleteHub;
                Btn("DeleteHub").ToolTip = CanDeleteHub ? Ui.Pick("从草稿移除此 Hub 及内置 IMU", "Remove Hub and internal IMU") : Ui.Pick("请先移除外接设备和下级 Hub。", "Remove external devices and child Hubs first.");
                return;
            }
            bool motor = bank == "Motor";
            bool actuator = motor || bank == "Servo";
            var kinds = Kinds();
            type.ItemsSource = BuiltIn ? new[] { "Built-in Device · " + SensorCatalog.Model(hub) } :
                new[] { Ui.Pick("未连接", "Disconnected") }.Concat(kinds.Select(k => SensorCatalog.Labels[k])).ToArray();
            type.SelectedIndex = device == null || BuiltIn ? 0 : Array.IndexOf(kinds, device.Kind) + 1;
            type.IsEnabled = !BuiltIn;
            deviceName.IsEnabled = device != null;
            deviceName.Text = device == null ? "" : device.Name;
            Label("BusAddress").Visibility = Show(bank == "I2C" && device != null);
            if (bank == "I2C" && device != null)
                Label("BusAddress").Text = "I2C Bus " + Value(device.Wiring, "bus") + Ui.Pick("   ·   固定 7 位地址 ", "   ·   Fixed 7-bit address ") + device.AddressText;
            owner.ItemsSource = draft.Hubs.ToArray();
            owner.SelectedItem = device == null ? hub : device.Hub;
            port.ItemsSource = Enumerable.Range(0, SensorCatalog.Count(bank)).ToArray();
            port.SelectedItem = slot;
            owner.IsEnabled = port.IsEnabled = device != null && !BuiltIn;
            Get<StackPanel>("DirectionField").Visibility = Show(motor && device != null);
            direction.SelectedItem = device == null ? null : device.Direction;
            Btn("RemoveDevice").Visibility = Show(device != null && !BuiltIn);
            Label("Support").Text = device == null ? Ui.Pick("空闲端口 · 请先选择设备类型", "Free port · Select device type") :
                device.Kind == "Servo" ? Ui.Pick("标准舵机 · 与连续旋转舵机共用 PWM 端口。", "Standard servo · Shares PWM ports with CR servos.") :
                device.Kind == "CRServo" ? Ui.Pick("支持功率与方向指令，未模拟实体转速。", "Power and direction supported. Speed is not simulated.") :
                !actuator ? SensorCatalog.Support(device.Kind) : Ui.Pick("已支持仿真", "Simulated");
            SensorInspector();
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
            public bool Editable { get; private set; }
            public string Tip { get; private set; }
            public string Detail { get; private set; }
            public Visibility DetailVisibility { get { return Show(Detail != null); } }

            public PortRow(string bank, int? port, RobotDevice device, List<ProfileIssue> validation, bool reserved)
            {
                Bank = bank;
                Port = port;
                Device = device;
                bool error = device != null && validation.Any(i => i.Device == device && i.Severity == "Error");
                Editable = !reserved;
                PortLabel = port.HasValue ? port.ToString() : "—";
                Kind = device == null ? "Not attached" : SensorCatalog.Labels[device.Kind];
                Title = device == null ? Ui.Pick("＋  添加设备", "＋  Add device") : String.IsNullOrWhiteSpace(device.Name) ? Ui.Pick("待命名", "Unnamed") : device.Name;
                Status = error ? Ui.Pick("错误", "Error") : device == null ? Ui.Pick("空闲", "Free") : device.Hub == null ? Ui.Pick("未接线", "Unwired") : Ui.Pick("已配置", "Configured");
                Accent = error ? "#BB0B28" : device == null ? "#62696C" : "#006956";
                if (device != null && bank == "Motor") Detail = device.Direction;
                if (bank == "I2C" || bank == "Digital" || bank == "AnalogInput") {
                    if (device != null && device.Kind == "IMU") Kind = "IMU · " + SensorCatalog.Model(device.Hub);
                    if (bank == "I2C") {
                        if (device == null) Status = Ui.Pick("可添加", "Available");
                        Detail = "I2C Bus " + port + (device == null ? Ui.Pick("   ·   添加外接设备", "   ·   Add device") :
                            "   ·   " + (device.Kind == "IMU" ? "Built-in Device" : Ui.Pick("外接", "External")) + "   ·   " +
                            device.AddressText + "   ·   " + SensorCatalog.Support(device.Kind));
                    } else if (device != null) {
                        object mode, source, initial;
                        device.Details.TryGetValue("mode", out mode);
                        device.Details.TryGetValue("source", out source);
                        device.Details.TryGetValue("initial", out initial);
                        Detail = mode + "   ·   " + (Object.Equals(source, "SCENE") ? Ui.Pick("场景联动", "Scene") :
                            Ui.Pick("初值 ", "Initial ") + initial + (bank == "AnalogInput" ? " V" : "")) + "   ·   " + SensorCatalog.Support(device.Kind);
                    }
                }
                if (reserved) { Status = Ui.Pick("保留", "Reserved"); Title = Ui.Pick("内置 IMU", "Built-in IMU"); Detail = "I2C Bus 0"; }
                Tip = "Port " + PortLabel + " · " + Kind + " · " + Title;
            }
        }
    }
}
