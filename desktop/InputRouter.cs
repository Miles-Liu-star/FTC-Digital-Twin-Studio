using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Windows.Input;

namespace Studio
{
    // A controller's instance ID is its identity. A/B are stable display labels, never slot numbers.
    internal sealed class PhysicalSource
    {
        public readonly string Label;
        public ControllerSample Device;
        public int Slot;
        public int Request;
        public PadState Output = new PadState();
        readonly List<FieldInfo> blocked = new List<FieldInfo>();
        bool chordLatched;
        PadState current = new PadState();
        string lastName;

        public PhysicalSource(string label) { Label = label; }

        public string Description()
        {
            if (Device == null) return Label + "  ·  " + (lastName == null ? Ui.Pick("未连接", "Disconnected") : lastName + Ui.Pick(" 已断开", " disconnected"));
            string state = Device.Pad.start ? Ui.Pick("Start 已按下", "Start held") : Ui.Pick("已连接", "Connected");
            return Label + "  ·  " + Device.Name + "  ·  " + state + "  ·  " +
                   (Slot == 0 ? Ui.Pick("未分配", "Unassigned") : "Gamepad " + Slot);
        }

        public void Disconnect()
        {
            lastName = Device.Name;
            Device = null;
            Slot = Request = 0;
            current = Output = new PadState();
            blocked.Clear();
            chordLatched = false;
        }

        static bool Active(FieldInfo field, PadState pad)
        {
            return field.FieldType == typeof(bool) ? (bool)field.GetValue(pad) : (double)field.GetValue(pad) != 0;
        }

        // A control held across an ownership boundary must return to neutral before it can
        // affect the new owner. Other controls remain immediately usable.
        public void Reset()
        {
            Output = new PadState();
            blocked.Clear();
            blocked.AddRange(PadState.Fields.Where(f => Active(f, current)));
            chordLatched = chordLatched || Device != null && Device.Pad.start;
        }

        public void Read(InputSettings settings, ControllerSample sample, bool enabled)
        {
            bool connected = Device == null;
            Device = sample;
            var raw = sample.Pad.Copy();
            // Gate held sticks against calibrated neutral. Real sticks rarely settle at raw zero.
            current = settings.Map(sample.Profile, raw);
            // Check the native Start + face positions before any gameplay remapping.
            bool one = (bool)settings.ClaimOne.GetValue(raw);
            bool two = (bool)settings.ClaimTwo.GetValue(raw);
            if (!raw.start && !one && !two) chordLatched = false;
            Request = 0;
            if (!enabled || connected) {
                Reset();
                return;
            }
            if (raw.start && !chordLatched && (one || two)) {
                chordLatched = true;
                Request = one && two ? -1 : one ? 1 : 2;
            }
            if (chordLatched) {
                raw.start = false;
                settings.ClaimOne.SetValue(raw, false);
                settings.ClaimTwo.SetValue(raw, false);
            }
            raw.guide = false;
            Output = settings.Map(sample.Profile, raw);
            for (int i = blocked.Count - 1; i >= 0; i--) {
                FieldInfo field = blocked[i];
                if (!Active(field, current)) blocked.RemoveAt(i);
                else field.SetValue(Output, field.FieldType == typeof(bool) ? (object)false : 0.0);
            }
        }
    }

    internal sealed class InputRouter
    {
        readonly InputSettings settings;
        readonly PhysicalSource[] devices = { new PhysicalSource("A"), new PhysicalSource("B") };
        readonly HashSet<Key> held = new HashSet<Key>();
        readonly HashSet<string> actions = new HashSet<string>();
        readonly bool[] needsRelease = new bool[2];
        readonly bool[] sentInput = new bool[2];
        int keyboard, count;
        string notice = "", backendStatus = "";
        bool suspended;
        public InputMode Mode { get; private set; }
        public InputView View { get; private set; }

        public InputRouter(InputSettings settings)
        {
            this.settings = settings;
            ChangeMode(settings.InitialMode);
        }

        public void ChangeMode(InputMode mode)
        {
            switching = false;
            held.Clear();
            Mode = mode;
            keyboard = mode == InputMode.TwoControllers ? 0 : settings.assignment.keyboardInitial;
            actions.Clear();
            foreach (var device in devices) { device.Slot = 0; device.Reset(); }
            RefreshLabels();
        }

        internal void RefreshLabels()
        {
            notice = keyboard == 0 ? Ui.Pick("等待手柄分配", "Waiting for assignment") : Ui.Pick("键盘 → Gamepad ", "Keyboard → Gamepad ") + keyboard;
            Publish();
        }

        bool switching;
        public bool ShortcutHeld(Key key) { return switching && key == settings.Shortcut.Key; }

        public void ClearKeyboard()
        {
            switching = false;
            held.Clear();
            actions.Clear();
            Publish();
        }

        public void Clear()
        {
            ClearKeyboard();
            foreach (var device in devices) device.Reset();
            Publish();
        }

        public void Suspend(bool value)
        {
            suspended = value;
            Clear();
        }

        ModifierKeys Modifiers()
        {
            ModifierKeys result = ModifierKeys.None;
            if (held.Contains(Key.LeftCtrl) || held.Contains(Key.RightCtrl)) result |= ModifierKeys.Control;
            if (held.Contains(Key.LeftShift) || held.Contains(Key.RightShift)) result |= ModifierKeys.Shift;
            if (held.Contains(Key.LeftAlt) || held.Contains(Key.RightAlt)) result |= ModifierKeys.Alt;
            if (held.Contains(Key.LWin) || held.Contains(Key.RWin)) result |= ModifierKeys.Windows;
            return result;
        }

        public void SwitchKeyboard()
        {
            if (Mode == InputMode.TwoControllers) return;
            actions.Clear();
            foreach (var device in devices) {
                if (device.Slot == 0) continue;
                device.Slot = keyboard;
                device.Reset();
            }
            keyboard = 3 - keyboard;
            notice = Ui.Pick("键盘已切换 → Gamepad ", "Keyboard switched → Gamepad ") + keyboard;
            Publish();
        }

        public void KeyDown(Key key, ModifierKeys modifiers = ModifierKeys.None)
        {
            if (suspended || !held.Add(key) || keyboard == 0) return;
            if (key == settings.Shortcut.Key &&
                (modifiers | Modifiers()) == settings.Shortcut.Modifiers) {
                switching = true;
                SwitchKeyboard();
                return;
            }
            string action;
            if (settings.Keys.TryGetValue(key, out action) && actions.Add(action)) Publish();
        }

        public void KeyUp(Key key)
        {
            if (key == settings.Shortcut.Key) switching = false;
            held.Remove(key);
            string action;
            if (settings.Keys.TryGetValue(key, out action) && actions.Remove(action)) Publish();
        }

        int Digital(string key) { return actions.Contains(key) ? 1 : 0; }

        PadState Keyboard()
        {
            var pad = new PadState {
                left_stick_x = Digital("left_stick_right") - Digital("left_stick_left"),
                left_stick_y = Digital("left_stick_up") - Digital("left_stick_down"),
                right_stick_x = Digital("right_stick_right") - Digital("right_stick_left"),
                right_stick_y = Digital("right_stick_up") - Digital("right_stick_down"),
                left_trigger = Digital("left_trigger"), right_trigger = Digital("right_trigger")
            };
            foreach (var field in PadState.Fields)
                if (field.FieldType == typeof(bool) && actions.Contains(field.Name)) field.SetValue(pad, true);
            return pad;
        }

        public void Poll(ControllerPoll poll)
        {
            count = poll.Devices.Count;
            backendStatus = poll.Status;
            var live = poll.Devices.ToDictionary(d => d.Id);
            foreach (var source in devices) {
                if (source.Device != null && !live.ContainsKey(source.Device.Id)) {
                    notice = Ui.Pick("手柄 ", "Controller ") + source.Label + Ui.Pick(" 已断开，输入已清零", " disconnected, inputs cleared");
                    source.Disconnect();
                }
            }
            var fresh = new Queue<ControllerSample>(poll.Devices.Where(d =>
                !devices.Any(s => s.Device != null && s.Device.Id == d.Id)));
            // Sample both before resolving requests. A transfer must not mask another
            // controller's new chord when it was already holding Guide.
            foreach (var source in devices) {
                if (source.Device == null && fresh.Count == 0) continue;
                var sample = source.Device == null ? fresh.Dequeue() : live[source.Device.Id];
                source.Read(settings, sample, !suspended && Mode != InputMode.KeyboardOnly);
            }
            // Fixed label order resolves simultaneous claims deterministically. B acts last.
            foreach (var source in devices) {
                if (source.Request < 0) notice = Ui.Pick("同时请求两个位置，请松开后重试", "Both slots requested. Release and retry.");
                if (source.Request > 0) Assign(source, source.Request);
            }
            Publish();
        }

        void Assign(PhysicalSource claimant, int target)
        {
            if (claimant.Slot == target) return;
            var other = devices.First(d => d != claimant);
            bool displace = other.Slot == target || (Mode == InputMode.OneControllerKeyboard && other.Slot != 0);
            if (displace) { other.Slot = 0; other.Reset(); }
            claimant.Slot = target;
            claimant.Reset();
            if (Mode == InputMode.OneControllerKeyboard && keyboard != 3 - target) {
                actions.Clear();
                keyboard = 3 - target;
            }
            notice = (displace ? Ui.Pick("冲突已解决 · ", "Conflict resolved · ") + other.Label + Ui.Pick(" 已释放，", " released, ") : "") +
                     claimant.Label + " → Gamepad " + target;
        }

        string Source(int slot)
        {
            if (keyboard == slot) return Ui.Pick("键盘", "Keyboard");
            var owner = devices.FirstOrDefault(s => s.Slot == slot);
            return owner == null ? Ui.Pick("未分配", "Unassigned") : Ui.Pick("手柄 ", "Controller ") + owner.Label;
        }

        PadState Sample(int slot)
        {
            if (suspended) return new PadState();
            if (keyboard == slot) return Keyboard();
            var owner = devices.FirstOrDefault(s => s.Slot == slot);
            return owner == null ? new PadState() : owner.Output;
        }

        static string Face(string name)
        {
            return name == "a" ? "×/A" : name == "b" ? "○/B" : name.ToUpperInvariant();
        }

        readonly object sampleLock = new object();

        void Publish()
        {
            string status = suspended ? Ui.Pick("窗口未激活 · 输入已清零", "Inactive · inputs cleared") : notice;
            if (!suspended && count > 0 && Mode == InputMode.KeyboardOnly) status = Ui.Pick("键盘 → Gamepad ", "Keyboard → Gamepad ") + keyboard + Ui.Pick(" · 手柄未启用", " · controllers disabled");
            if (count > 2) status = Ui.Pick("仅接收前两个手柄 · ", "Only two controllers supported · ") + status;
            if (!String.IsNullOrEmpty(backendStatus)) status = backendStatus + " · " + status;
            var next = new InputView {
                Mode = Mode, Count = count, DeviceA = devices[0].Description(), DeviceB = devices[1].Description(),
                Source1 = Source(1), Source2 = Source(2), One = Sample(1), Two = Sample(2),
                KeyboardMap = keyboard == 0 ? "" : settings.Legend(), Status = status,
                Hint = Mode == InputMode.KeyboardOnly ? settings.assignment.keyboardSwitch + Ui.Pick(" 切换键盘归属", " switches keyboard") :
                    (Mode == InputMode.OneControllerKeyboard ? settings.assignment.keyboardSwitch + Ui.Pick(" 键盘 · ", " keyboard · ") : "") +
                    "Start / Menu + " + Face(settings.ClaimOne.Name) + " → 1   ·   + " + Face(settings.ClaimTwo.Name) + " → 2"
            };
            // Monitoring continues during a pause. Even if ownership changes twice before
            // the next SDK step, the previous owner must generate a release edge.
            lock (sampleLock) {
                if (View != null) {
                    if (View.Mode != Mode || View.Source1 != next.Source1 || suspended) needsRelease[0] |= sentInput[0];
                    if (View.Mode != Mode || View.Source2 != next.Source2 || suspended) needsRelease[1] |= sentInput[1];
                }
                View = next;
            }
        }

        PadState ForSdk(int index, PadState value, bool starting)
        {
            if (!starting && needsRelease[index]) value = new PadState();
            needsRelease[index] = false;
            sentInput[index] = PadState.Fields.Any(f => f.FieldType == typeof(bool)
                ? (bool)f.GetValue(value) : (double)f.GetValue(value) != 0);
            return value;
        }

        public object Frame(string command)
        {
            lock (sampleLock) return new { cmd = command,
                gamepad1 = ForSdk(0, View.One, command == "start"),
                gamepad2 = ForSdk(1, View.Two, command == "start") };
        }
    }
}
