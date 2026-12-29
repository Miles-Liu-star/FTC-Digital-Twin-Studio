using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Web.Script.Serialization;
using System.Windows.Input;

namespace Studio
{
    internal sealed class AssignmentSettings
    {
        public int keyboardInitial { get; set; }
        public string keyboardSwitch { get; set; }
        public string gamepad1Button { get; set; }
        public string gamepad2Button { get; set; }
    }

    internal sealed class TriggerRange
    {
        public double min { get; set; }
        public double max { get; set; }
        internal bool Valid { get { return min >= 0 && min < max && max <= 1; } }
        internal double Apply(double value) { return Math.Max(0, Math.Min(1, (value - min) / (max - min))); }
    }

    internal class ControllerMap
    {
        public Dictionary<string, string> buttons { get; set; }
        public Dictionary<string, string> axes { get; set; }
    }

    internal sealed class ControllerSettings : ControllerMap
    {
        public double leftStickDeadZone { get; set; }
        public double rightStickDeadZone { get; set; }
        public TriggerRange leftTrigger { get; set; }
        public TriggerRange rightTrigger { get; set; }
        public Dictionary<string, ControllerMap> profiles { get; set; }
    }

    internal sealed class InputSettings
    {
        public int version { get; set; }
        public string mode { get; set; }
        public AssignmentSettings assignment { get; set; }
        public Dictionary<string, string> keyboard { get; set; }
        public ControllerSettings controller { get; set; }

        internal InputMode InitialMode;
        internal KeyGesture Shortcut;
        internal readonly Dictionary<Key, string> Keys = new Dictionary<Key, string>();
        internal readonly Dictionary<string, Action<PadState, PadState>> Profiles =
            new Dictionary<string, Action<PadState, PadState>>();
        internal FieldInfo ClaimOne, ClaimTwo;
        internal Func<string> Legend;

        internal static InputSettings Load(string file)
        {
            try {
                var settings = new JavaScriptSerializer().Deserialize<InputSettings>(File.ReadAllText(file));
                if (settings == null || settings.version != 1) throw new InvalidDataException(Ui.Pick("需要 version 1", "Requires version 1"));
                settings.Validate();
                return settings;
            } catch (Exception error) {
                throw new InvalidDataException(Ui.Pick("输入配置错误 · ", "Input configuration error · ") + file + Environment.NewLine + error.Message, error);
            }
        }

        internal static bool IsModifier(Key key)
        {
            return key == Key.LeftCtrl || key == Key.RightCtrl || key == Key.LeftShift || key == Key.RightShift ||
                   key == Key.LeftAlt || key == Key.RightAlt || key == Key.LWin || key == Key.RWin;
        }

        static FieldInfo Button(string name)
        {
            var field = name == null ? null : typeof(PadState).GetField(name);
            if (field == null || name == "guide" || field.FieldType != typeof(bool))
                throw new InvalidDataException(Ui.Pick("无效的按钮 ", "Invalid button ") + name);
            return field;
        }

        void Validate()
        {
            if (!Enum.GetNames(typeof(InputMode)).Contains(mode)) throw new InvalidDataException(Ui.Pick("mode 无效", "Invalid mode"));
            InitialMode = (InputMode)Enum.Parse(typeof(InputMode), mode);
            if (assignment == null || (assignment.keyboardInitial != 1 && assignment.keyboardInitial != 2))
                throw new InvalidDataException(Ui.Pick("keyboardInitial 应为 1 或 2", "keyboardInitial must be 1 or 2"));
            Shortcut = (KeyGesture)new KeyGestureConverter().ConvertFromInvariantString(assignment.keyboardSwitch);
            if (Shortcut.Key == Key.None || IsModifier(Shortcut.Key)) throw new InvalidDataException(Ui.Pick("keyboardSwitch 无效", "Invalid keyboardSwitch"));
            ClaimOne = Button(assignment.gamepad1Button);
            ClaimTwo = Button(assignment.gamepad2Button);
            if (ClaimOne.Name == "start" || ClaimTwo.Name == "start") throw new InvalidDataException(Ui.Pick("分配按钮不能与 Start 重复", "Assignment cannot use Start"));
            if (ClaimOne.Name == ClaimTwo.Name) throw new InvalidDataException(Ui.Pick("分配组合键不可相同", "Identical assignment shortcuts"));
            var converter = new KeyConverter();
            var names = new List<string> {
                "left_stick_up", "left_stick_down", "left_stick_left", "left_stick_right",
                "right_stick_up", "right_stick_down", "right_stick_left", "right_stick_right"
            };
            names.AddRange(PadState.Fields.Where(f => f.Name != "guide" &&
                (f.FieldType == typeof(bool) || f.Name.EndsWith("_trigger"))).Select(f => f.Name));
            if (keyboard == null || names.Count != keyboard.Count || names.Any(n => !keyboard.ContainsKey(n)))
                throw new InvalidDataException(Ui.Pick("keyboard 键位不完整或包含未知键位", "Missing or unknown keyboard bindings"));
            foreach (var pair in keyboard) {
                var key = (Key)converter.ConvertFromInvariantString(pair.Value);
                if (key == Key.None || IsModifier(key) || Keys.ContainsKey(key) ||
                    (Shortcut.Key == key && Shortcut.Modifiers == ModifierKeys.None))
                    throw new InvalidDataException(Ui.Pick("键位无效或重复 ", "Invalid or duplicate key ") + pair.Value);
                Keys.Add(key, pair.Key);
            }
            Legend = () => Ui.Pick("左摇杆 ↑↓←→ ", "Left ↑↓←→ ") + Labels(names.Take(4)) + Ui.Pick("   右摇杆 ", "   Right ↑↓←→ ") + Labels(names.Skip(4).Take(4))
                + "   ABXY " + Labels(new[] { "a", "b", "x", "y" }) + "   LB/RB " + Pair("bumper")
                + "   LT/RT " + Pair("trigger") + Ui.Pick("   十字 ↑↓←→ ", "   D-pad ↑↓←→ ") +
                Labels(new[] { "dpad_up", "dpad_down", "dpad_left", "dpad_right" })
                + "   LS/RS " + Pair("stick_button") + "   Start " + keyboard["start"] + "   Back " + keyboard["back"];
            var c = controller;
            if (c == null || !(c.leftStickDeadZone >= 0 && c.leftStickDeadZone < 1 &&
                c.rightStickDeadZone >= 0 && c.rightStickDeadZone < 1) || c.leftTrigger == null ||
                c.rightTrigger == null || !c.leftTrigger.Valid || !c.rightTrigger.Valid)
                throw new InvalidDataException(Ui.Pick("检查摇杆死区与扳机范围", "Check dead zones and trigger range"));
            Profiles.Add("generic", CompileMapping(null));
            if (c.profiles != null)
                foreach (var entry in c.profiles) Profiles[entry.Key] = CompileMapping(entry.Value);
        }

        string Pair(string control) { return keyboard["left_" + control] + "/" + keyboard["right_" + control]; }
        string Labels(IEnumerable<string> names)
        {
            string[] values = names.Select(n => keyboard[n].Replace("Up", "↑").Replace("Down", "↓")
                .Replace("Left", "←").Replace("Right", "→")).ToArray();
            return String.Join(values.All(v => v.Length == 1) ? "" : "/", values);
        }

        // Validate overrides once. SDL names describe sources, FTC wire names describe destinations.
        Action<PadState, PadState> CompileMapping(ControllerMap overrides)
        {
            var writers = new List<Action<PadState, PadState>>();
            foreach (bool digital in new[] { true, false }) {
                var mapping = new Dictionary<string, string>(digital ? controller.buttons : controller.axes);
                var extra = overrides == null ? null : (digital ? overrides.buttons : overrides.axes);
                if (extra != null) foreach (var pair in extra) mapping[pair.Key] = pair.Value;
                var fields = PadState.Fields.Where(f => f.Name != "guide" && (f.FieldType == typeof(bool)) == digital);
                var used = new HashSet<string>();
                foreach (FieldInfo target in fields) {
                    string value;
                    if (!mapping.TryGetValue(target.Name, out value) || String.IsNullOrEmpty(value))
                        throw new InvalidDataException(Ui.Pick("缺少手柄映射 ", "Missing mapping ") + target.Name);
                    bool invert = value.StartsWith("-");
                    string name = invert ? value.Substring(1) : value;
                    if (!used.Add(name) || !fields.Any(f => f.Name == name) ||
                        name.EndsWith("_trigger") != target.Name.EndsWith("_trigger") ||
                        (invert && (digital || name.EndsWith("_trigger"))))
                        throw new InvalidDataException(Ui.Pick("手柄映射无效或重复 ", "Invalid or duplicate mapping ") + value);
                    var source = typeof(PadState).GetField(name);
                    if (source == target && !invert) continue;
                    writers.Add((from, to) => {
                        object raw = source.GetValue(from);
                        target.SetValue(to, invert ? (object)(-(double)raw) : raw);
                    });
                }
                if (mapping.Count != used.Count) throw new InvalidDataException(Ui.Pick("未知手柄映射", "Unknown mapping"));
            }
            return (from, to) => { foreach (var writer in writers) writer(from, to); };
        }

        internal PadState Map(string profile, PadState source)
        {
            var pad = source.Copy();
            Action<PadState, PadState> mapping;
            if (!Profiles.TryGetValue(profile ?? "", out mapping)) mapping = Profiles["generic"];
            mapping(source, pad);
            var c = controller;
            if (Within(pad.left_stick_x, pad.left_stick_y, c.leftStickDeadZone))
                pad.left_stick_x = pad.left_stick_y = 0;
            if (Within(pad.right_stick_x, pad.right_stick_y, c.rightStickDeadZone))
                pad.right_stick_x = pad.right_stick_y = 0;
            pad.left_trigger = c.leftTrigger.Apply(pad.left_trigger);
            pad.right_trigger = c.rightTrigger.Apply(pad.right_trigger);
            return pad;
        }

        static bool Within(double x, double y, double radius) { return x*x + y*y <= radius*radius; }
    }
}
