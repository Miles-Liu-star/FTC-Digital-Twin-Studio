using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Input;

namespace Studio
{
    // Drive the same event and polling API as the WPF window. Save the actual wire
    // packets for an independent run through the JVM and the SDK Gamepad objects.
    internal sealed class RoutingTest
    {
        readonly JavaScriptSerializer json = new JavaScriptSerializer();
        readonly List<string> frames = new List<string>();
        InputRouter router;

        public static void Run(string settingsPath, string outputPath)
        {
            var test = new RoutingTest();
            test.router = new InputRouter(InputSettings.Load(settingsPath));
            test.Keyboard();
            test.Hybrid();
            test.Dual();
            test.HotplugAndFocus();
            test.BetweenSteps();
            test.Settings(settingsPath);
            File.WriteAllLines(outputPath, test.frames, new UTF8Encoding(false));
            Console.WriteLine("PASS three input modes, exclusive routing, shortcuts, hotplug, settings: "
                + test.frames.Count + " desktop frames");
        }

        static void Check(bool passed, string why)
        {
            if (!passed) throw new Exception("Gamepad routing: " + why);
        }

        void Owners(string first, string second)
        {
            var view = router.View;
            Check(view.Mode == router.Mode && view.Source1.Contains(first) && view.Source2.Contains(second),
                "expected " + first + " / " + second + ", got " + view.Source1 + " / " + view.Source2);
        }

        void Expect(string stage, PadState one = null, PadState two = null)
        {
            var view = router.View;
            string line = json.Serialize(router.Frame("step"));
            var packet = (Dictionary<string, object>)json.DeserializeObject(line);
            Check((string)packet["cmd"] == "step", stage + " command");
            for (int i = 1; i <= 2; i++) {
                var expected = (i == 1 ? one : two) ?? new PadState();
                var shown = i == 1 ? view.One : view.Two;
                var wire = (Dictionary<string, object>)packet["gamepad" + i];
                foreach (var field in PadState.Fields) {
                    var target = field.GetValue(expected);
                    object sent = wire[field.Name];
                    object displayed = field.GetValue(shown);
                    string detail = stage + " P" + i + "." + field.Name + " expected " + target
                        + ", sent " + sent + ", displayed " + displayed;
                    if (field.FieldType == typeof(bool))
                        Check(target.Equals(sent) && target.Equals(displayed), detail);
                    else
                        Check(Math.Abs((double)target - Convert.ToDouble(sent)) < 1e-8
                            && Math.Abs((double)target - (double)displayed) < 1e-8, detail);
                }
            }
            frames.Add(line);
        }

        void Down(params Key[] keys) { foreach (Key key in keys) router.KeyDown(key); }
        void Up(params Key[] keys) { foreach (Key key in keys) router.KeyUp(key); }

        void Keyboard()
        {
            Check(router.Mode == InputMode.KeyboardOnly, "default mode");
            Owners("键盘", "未分配");
            Expect("initial");
            var keys = new Dictionary<Key, PadState> {
                {Key.W, new PadState {left_stick_y = -1}}, {Key.S, new PadState {left_stick_y = 1}},
                {Key.A, new PadState {left_stick_x = -1}}, {Key.D, new PadState {left_stick_x = 1}},
                {Key.Up, new PadState {right_stick_y = 1}}, {Key.Down, new PadState {right_stick_y = -1}},
                {Key.Left, new PadState {right_stick_x = -1}}, {Key.Right, new PadState {right_stick_x = 1}},
                {Key.J, new PadState {a = true}}, {Key.K, new PadState {b = true}},
                {Key.U, new PadState {x = true}}, {Key.I, new PadState {y = true}},
                {Key.Q, new PadState {left_bumper = true}}, {Key.E, new PadState {right_bumper = true}},
                {Key.Z, new PadState {left_trigger = 1}}, {Key.C, new PadState {right_trigger = 1}},
                {Key.T, new PadState {dpad_up = true}}, {Key.G, new PadState {dpad_down = true}},
                {Key.F, new PadState {dpad_left = true}}, {Key.H, new PadState {dpad_right = true}},
                {Key.V, new PadState {left_stick_button = true}}, {Key.B, new PadState {right_stick_button = true}},
                {Key.Return, new PadState {start = true}}, {Key.Back, new PadState {back = true}}
            };
            foreach (var key in keys) {
                Down(key.Key);
                Expect("press " + key.Key, key.Value);
                Up(key.Key);
                Expect("release " + key.Key);
            }
            Down(Key.W, Key.S, Key.A, Key.D, Key.Up, Key.Down, Key.Left, Key.Right);
            Expect("opposites cancel");
            Up(Key.S, Key.D, Key.Up, Key.Left);
            Down(Key.J, Key.E, Key.C);
            var held = new PadState {left_stick_y = -1, left_stick_x = -1, right_stick_y = -1,
                right_stick_x = 1, a = true, right_bumper = true, right_trigger = 1};
            Expect("simultaneous keys", held);
            Expect("held keys", held);
            Down(Key.LeftCtrl, Key.LeftShift, Key.F);
            Owners("未分配", "键盘");
            Expect("keyboard transfer");
            Down(Key.F, Key.F, Key.F);
            Owners("未分配", "键盘");
            Up(Key.F, Key.LeftShift, Key.LeftCtrl);
            Expect("no held inputs migrate");
            Up(Key.W, Key.A, Key.Down, Key.Right, Key.J, Key.E, Key.C);
            Down(Key.W, Key.Z);
            Expect("keyboard P2", null, new PadState {left_stick_y = -1, left_trigger = 1});
            Down(Key.RightCtrl, Key.RightShift, Key.F);
            Owners("键盘", "未分配");
            Expect("return to P1");
            Up(Key.F, Key.RightShift, Key.RightCtrl, Key.W, Key.Z);
            Down(Key.J);
            Expect("before focus loss", new PadState {a = true});
            router.Clear();
            Expect("lost focus");
            Up(Key.J);
            Poll(A(), B());
            Poll(A(Claim1()), B(Claim2()));
            Expect("keyboard ignores controllers");
            Poll();
        }

        static ControllerSample Sample(string id, PadState state)
        {
            // Same model names, different persistent device IDs.
            return new ControllerSample {Id = id, Name = "Test pad", Profile = "generic",
                GuideAvailable = true, GuideObserved = true, Pad = state ?? new PadState()};
        }

        static ControllerSample A(PadState state = null) { return Sample("7", state); }
        static ControllerSample B(PadState state = null) { return Sample("93", state); }
        static PadState Claim1() { return new PadState {start = true, a = true}; }
        static PadState Claim2() { return new PadState {start = true, b = true}; }

        void Poll(params ControllerSample[] devices)
        {
            var snapshot = new ControllerPoll();
            snapshot.Devices.AddRange(devices);
            router.Poll(snapshot);
            Check(router.View.Count == devices.Length, "connected count");
        }

        void Hybrid()
        {
            Down(Key.W);
            router.ChangeMode(InputMode.OneControllerKeyboard);
            Up(Key.W);
            Expect("mode clears keyboard");
            Poll(A(Claim2()));
            Owners("键盘", "未分配");
            Expect("ignore held shortcut at connection");
            Poll(A());
            Poll(A(Claim1()));
            Owners("A", "键盘");
            Expect("claim P1");
            Poll(A(Claim1()));
            Expect("held assignment");
            Poll(A(new PadState {a = true}));
            Expect("release Start before A");
            Poll(A());
            Down(Key.W, Key.K);
            var keys = new PadState {left_stick_y = -1, b = true};
            var physical = new PadState {left_stick_x = -0.366, left_stick_y = -0.8,
                right_stick_x = 0.7, right_stick_y = 0.26, left_trigger = 0.125, right_trigger = 0.88,
                x = true, y = true, left_bumper = true, right_bumper = true, start = true, back = true,
                dpad_up = true, dpad_right = true, left_stick_button = true, right_stick_button = true};
            Poll(A(physical));
            Expect("independent hybrid", physical, keys);
            Poll(A(new PadState {left_stick_x = 0.04, right_stick_y = -0.05}));
            Expect("dead zones", null, keys);
            Poll(A(Claim2()));
            Owners("键盘", "A");
            Expect("hybrid transfer");
            Up(Key.W, Key.K);
            Poll(A(new PadState {start = true}));
            Poll(A(Claim1()));
            Owners("键盘", "A");
            Expect("no rearm with Start held");
            Poll(A());
            Down(Key.J);
            var face = new PadState {a = true};
            Poll(A(physical));
            Expect("physical P2", face, physical);
            Poll();
            Owners("键盘", "未分配");
            Expect("disconnect preserves keyboard", face);
            Up(Key.J);
            Poll(A(physical));
            Expect("reconnected pad unassigned");
            Poll(A());
            Poll(A(Claim1()));
            Owners("A", "键盘");
            Expect("explicit reclaim");
            Poll(A());
            Poll(A(physical));
            Expect("before keyboard swap", physical);
            Down(Key.J, Key.LeftCtrl, Key.LeftShift, Key.F, Key.F);
            Owners("键盘", "A");
            Poll(A(physical));
            Expect("swap clears held inputs");
            Up(Key.F, Key.LeftShift, Key.LeftCtrl, Key.J);
            Poll(A());
            Down(Key.J);
            Poll(A(physical));
            Expect("swapped hybrid controls", face, physical);
            Up(Key.J);
            Down(Key.LeftCtrl, Key.LeftShift, Key.F);
            Up(Key.F, Key.LeftShift, Key.LeftCtrl);
            Owners("A", "键盘");
            Expect("swap back");
        }

        void Dual()
        {
            router.ChangeMode(InputMode.TwoControllers);
            Owners("未分配", "未分配");
            Expect("mode clears physical");
            Down(Key.J, Key.W, Key.Z);
            Poll(A(), B());
            Expect("no keyboard gameplay");
            Poll(A(Claim1()), B(Claim2()));
            Owners("A", "B");
            Expect("dual claim");
            Poll(A(), B());
            var a = new PadState {left_stick_x = -0.72, left_trigger = 0.4, a = true, dpad_left = true};
            var b = new PadState {right_stick_y = 0.63, right_trigger = 0.87, b = true, dpad_down = true};
            Poll(B(b), A(a));
            Owners("A", "B");
            Expect("identity after reorder", a, b);
            Poll(A(), B(b));
            Poll(A(Claim2()), B(b));
            Owners("未分配", "A");
            Expect("A takes P2, B unassigned");
            Poll(A(), B(b));
            Poll(A(a), B(b));
            Expect("B cannot auto-fill P1 or merge", null, a);
            Poll(A(a), B());
            Poll(A(a), B(Claim1()));
            Owners("B", "A");
            Expect("B explicitly takes P1", null, a);
            Poll(B(), A(a));
            Poll(B(b), A(a));
            Expect("both reassigned", b, a);
            Poll(B(b));
            Owners("B", "未分配");
            Expect("A removed, B uninterrupted", b);
            Poll(B(b), A());
            Owners("B", "未分配");
            Expect("A reconnect needs claim", b);
            Poll(B(b), A(Claim1()));
            Owners("A", "未分配");
            Expect("A replaces B on P1");
            Poll(B(b), A());
            Poll(B(b), A(a));
            Expect("only new owner", a);
            router.ChangeMode(InputMode.KeyboardOnly);
            Up(Key.J, Key.W, Key.Z);
            Expect("return to keyboard");
            Owners("键盘", "未分配");
        }

        void HotplugAndFocus()
        {
            router.ChangeMode(InputMode.TwoControllers);
            Poll();
            var unsupported = A();
            unsupported.GuideAvailable = unsupported.GuideObserved = false;
            Poll(unsupported);
            Check(!router.View.DeviceA.Contains("无法分配"), "Guide is optional");
            unsupported.Pad = new PadState {a = true, start = true};
            Poll(unsupported);
            Owners("A", "未分配");
            Expect("Start works without Guide");
            Poll();
            Check(router.View.DeviceA.Contains("已断开"), "disconnect not shown");

            Poll(A(), B());
            Poll(A(new PadState {start = true, a = true, b = true}), B());
            Owners("未分配", "未分配");
            Expect("contradictory assignment");
            Poll(A(), B());
            Poll(B(Claim1()), A(Claim1()));
            Owners("B", "未分配");
            Check(router.View.Status.Contains("冲突"), "conflict not shown");
            Expect("same poll, B acts last regardless of enumeration");
            Poll(A(), B());
            Poll(A(Claim1()), B());
            Owners("A", "未分配");
            Expect("A displaces B");
            Poll(A(), B());
            var live = new PadState {left_stick_x = 0.61, right_stick_y = -0.5, x = true};
            Poll(A(live), B());
            Expect("before suspension", live);
            router.Suspend(true);
            Poll(A(live), B(Claim1()));
            Expect("suspended");
            router.Suspend(false);
            Poll(A(live), B(Claim1()));
            Owners("A", "未分配");
            Expect("held across focus loss");
            Poll(A(new PadState {left_stick_x = 0.03, right_stick_y = 0.01}), B());
            Expect("in dead zone counts as released");
            Poll(A(live), B());
            Expect("real stick can move after noisy release", live);
            router.Poll(new ControllerPoll {Status = "backend failure"});
            Check(router.View.Status.Contains("backend failure"), "backend failure was hidden");
            Expect("backend failure clears stale values");
        }

        void BetweenSteps()
        {
            router.ChangeMode(InputMode.TwoControllers);
            Poll(A(), B());
            Poll(A(Claim1()), B());
            Expect("P1 assigned");
            Poll(A(), B());
            var held = new PadState { x = true };
            Poll(A(held), B());
            Expect("old owner holds X", held);
            // The monitor can observe several events while the SDK is paused.
            Poll(A(held), B(Claim1()));
            Poll(A(held), B());
            Poll(A(held), B(held));
            Owners("B", "未分配");
            var line = json.Serialize(router.Frame("step"));
            var frame = (Dictionary<string, object>)json.DeserializeObject(line);
            Check(!(bool)((Dictionary<string, object>)frame["gamepad1"])["x"], "missing ownership release edge");
            frames.Add(line);
            Expect("new owner presses X after release", held);
            Poll(A(), B());
            Expect("released");
            Poll(A(new PadState { start = true }), B(new PadState { start = true }));
            Poll(A(Claim1()), B(Claim1()));
            Owners("B", "未分配");
            Expect("simultaneous claims with Start pre-held");
        }

        void Settings(string path)
        {
            string folder = Directory.CreateDirectory(".build/sdk-test").FullName;
            string file = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".json");
            var settings = InputSettings.Load(path);
            try {
                settings.assignment.keyboardInitial = 2;
                settings.assignment.keyboardSwitch = "Ctrl+Alt+F";
                settings.keyboard["a"] = "P";
                settings.assignment.gamepad1Button = "x";
                var c = settings.controller;
                c.leftStickDeadZone = 0.4;
                c.leftTrigger.min = 0.1;
                c.leftTrigger.max = 0.9;
                c.profiles["ps5"].axes["right_stick_y"] = "-right_stick_y";
                c.profiles["ps5"].buttons["left_bumper"] = "right_bumper";
                c.profiles["ps5"].buttons["right_bumper"] = "left_bumper";
                File.WriteAllText(file, json.Serialize(settings));
                router = new InputRouter(InputSettings.Load(file));
                Owners("未分配", "键盘");
                Down(Key.P);
                Expect("custom binding", null, new PadState {a = true});
                Up(Key.P);
                Down(Key.LeftCtrl, Key.LeftAlt, Key.F);
                Owners("键盘", "未分配");
                Expect("switch consumes D-pad F");
                Up(Key.LeftAlt, Key.LeftCtrl);
                Expect("shortcut key held after modifiers");
                Up(Key.F);
                Down(Key.F);
                Expect("unmodified F", new PadState {dpad_left = true});
                Up(Key.F);
                router.ChangeMode(InputMode.OneControllerKeyboard);
                Poll(A());
                Poll(A(new PadState {start = true, x = true, left_trigger = 0.65}));
                Owners("A", "键盘");
                Expect("custom claim");
                Poll(A(new PadState {left_trigger = 0.65}));
                Expect("held trigger cannot transfer");
                Poll(A(new PadState {left_trigger = 0.08}));
                Expect("calibrated trigger release");
                var pad = A(new PadState {left_bumper = true, left_stick_x = 0.31,
                    right_stick_y = 0.64, left_trigger = 0.3});
                pad.Profile = "ps5";
                Poll(pad);
                Expect("profile and calibration", new PadState {right_bumper = true,
                    right_stick_y = -0.64, left_trigger = 0.25});

                settings.version++;
                File.WriteAllText(file, json.Serialize(settings));
                try {
                    InputSettings.Load(file);
                    throw new Exception("Unsupported input version accepted");
                } catch (InvalidDataException) { }
            } finally { File.Delete(file); }
        }
    }
}
