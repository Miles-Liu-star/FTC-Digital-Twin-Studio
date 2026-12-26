using System;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace Studio
{
    // Test the actual SDL DLL and P/Invoke declarations with process-local virtual joysticks.
    internal static class SdlTest
    {
        const string Library = "SDL3.dll";
        const CallingConvention Cdecl = CallingConvention.Cdecl;

        // SDL_VirtualJoystickDesc v3.2. All optional callbacks are null.
        [StructLayout(LayoutKind.Sequential)]
        struct Description
        {
            public uint Size;
            public ushort Type, Reserved, Vendor, Product, Axes, Buttons, Balls, Hats, Touchpads, Sensors;
            public uint Padding, ButtonMask, AxisMask;
            public IntPtr Name, TouchpadData, SensorData, User, Update, Player, Rumble, Triggers, Led,
                          Effect, SensorsEnabled, Cleanup;
        }

        [DllImport(Library, CallingConvention = Cdecl)] static extern uint SDL_AttachVirtualJoystick(ref Description desc);
        [DllImport(Library, CallingConvention = Cdecl)] static extern byte SDL_DetachVirtualJoystick(uint id);
        [DllImport(Library, CallingConvention = Cdecl)] static extern IntPtr SDL_OpenJoystick(uint id);
        [DllImport(Library, CallingConvention = Cdecl)] static extern void SDL_CloseJoystick(IntPtr joystick);
        [DllImport(Library, CallingConvention = Cdecl)] static extern byte SDL_SetJoystickVirtualAxis(IntPtr joystick, int axis, short value);
        [DllImport(Library, CallingConvention = Cdecl)] static extern byte SDL_SetJoystickVirtualButton(IntPtr joystick, int button, byte down);

        internal sealed class VirtualPad : IDisposable
        {
            readonly uint instance;
            IntPtr handle;
            public string Id { get { return instance.ToString(CultureInfo.InvariantCulture); } }

            public VirtualPad(string name, bool guide = true)
            {
                var bytes = Encoding.UTF8.GetBytes(name + "\0");
                var ptr = Marshal.AllocHGlobal(bytes.Length);
                try {
                    Marshal.Copy(bytes, 0, ptr, bytes.Length);
                    // SDL caches mappings by joystick GUID. Keep identical models on the same GUID
                    // and give the no-Guide model a different product ID, even with a shared prefix.
                    var desc = new Description {
                        Size = (uint)Marshal.SizeOf(typeof(Description)), Type = 1, Name = ptr,
                        Vendor = 0xface, Product = (ushort)(guide ? 1 : 2),
                        Axes = 6, Buttons = (ushort)(guide ? 15 : 14),
                        ButtonMask = guide ? 0x7fffu : 0x7fdfu
                    };
                    instance = SDL_AttachVirtualJoystick(ref desc);
                } finally { Marshal.FreeHGlobal(ptr); }
                Check(instance != 0, "attach");
                handle = SDL_OpenJoystick(instance);
                if (handle == IntPtr.Zero) {
                    var reason = SdlBackend.Error();
                    SDL_DetachVirtualJoystick(instance);
                    throw new InvalidOperationException("SDL open virtual joystick: " + reason);
                }
            }

            public void Axis(int index, short value)
            {
                Check(SDL_SetJoystickVirtualAxis(handle, index, value) != 0, "set axis");
            }

            public void Button(int index, bool down)
            {
                Check(SDL_SetJoystickVirtualButton(handle, index, (byte)(down ? 1 : 0)) != 0, "set button");
            }

            public void Dispose()
            {
                if (handle == IntPtr.Zero) return;
                SDL_CloseJoystick(handle);
                handle = IntPtr.Zero;
                Check(SDL_DetachVirtualJoystick(instance) != 0, "detach");
            }
        }

        static void Check(bool ok, string operation)
        {
            if (!ok) throw new InvalidOperationException("SDL " + operation + " failed: " + SdlBackend.Error());
        }

        public static void Run()
        {
            using (var backend = new SdlBackend()) {
                var physical = backend.Poll();
                Check(String.IsNullOrEmpty(physical.Status), "discovery " + physical.Status);
                Console.WriteLine("SDL gamepads before virtual test: " + physical.Devices.Count);
                foreach (var device in physical.Devices)
                    Console.WriteLine("  #{0} {1} ({2}), Guide mapped={3} observed={4}",
                        device.Id, device.Name, device.Profile, device.GuideAvailable, device.GuideObserved);

                const string name = "Studio virtual 测试";
                string id1, id2;
                using (var one = new VirtualPad(name))
                using (var two = new VirtualPad(name)) {
                    id1 = one.Id;
                    id2 = two.Id;
                    var connected = backend.Poll();
                    Check(one.Id != two.Id, "independent IDs");
                    var first = connected.Devices.Single(p => p.Id == one.Id);
                    Check(first.GuideAvailable && !first.GuideObserved && !first.Pad.guide, "mapping vs observed");
                    Check(first.Name == name, "UTF-8 device name");
                    Check(first.Pad.left_trigger == 0 && first.Pad.right_trigger == 0, "triggers at rest");

                    one.Button(5, true); one.Button(0, true);
                    two.Button(5, true); two.Button(1, true);
                    one.Axis(0, -16384); one.Axis(1, 8192);
                    one.Axis(2, 32767); one.Axis(3, -32768);
                    one.Axis(4, 0); one.Axis(5, 16384);
                    var held = backend.Poll();
                    first = held.Devices.Single(p => p.Id == one.Id);
                    var a = first.Pad;
                    var b = held.Devices.Single(p => p.Id == two.Id).Pad;
                    Check(first.GuideObserved && a.guide && a.a && !a.b, "Guide + south");
                    Check(b.guide && b.b && !b.a && b.left_stick_x == 0, "Guide + east isolation");
                    Check(a.left_stick_x == -0.5 && Math.Abs(a.left_stick_y - 0.25) < 0.0001 &&
                          a.right_stick_x == 1 && a.right_stick_y == -1, "analog stick resolution");
                    Check(Math.Abs(a.left_trigger - 0.50) < 0.0001 && Math.Abs(a.right_trigger - 0.75) < 0.0001,
                          "analog triggers");
                    one.Button(5, false); one.Button(0, false);
                    var released = backend.Poll().Devices.Single(p => p.Id == one.Id);
                    Check(!released.Pad.guide && !released.Pad.a && released.GuideObserved, "release");
                    var buttons = new[] { "a", "b", "x", "y", "back", "guide", "start", "left_stick_button",
                        "right_stick_button", "left_bumper", "right_bumper", "dpad_up", "dpad_down", "dpad_left", "dpad_right" };
                    for (int i = 0; i < buttons.Length; i++) {
                        one.Button(i, true);
                        var single = backend.Poll().Devices.Single(p => p.Id == one.Id).Pad;
                        foreach (var key in buttons)
                            Check((bool)typeof(PadState).GetField(key).GetValue(single) == (key == buttons[i]),
                                  "button " + i + " maps to " + buttons[i]);
                        one.Button(i, false);
                    }
                    one.Dispose();
                    var after = backend.Poll();
                    Check(after.Devices.All(p => p.Id != one.Id) &&
                          after.Devices.Single(p => p.Id == two.Id).Pad.b, "disconnect isolation");
                    using (var reconnected = new VirtualPad(name + " B")) {
                        var sample = backend.Poll().Devices.Single(p => p.Id == reconnected.Id);
                        Check(sample.Id != one.Id && sample.Name == name + " B" && !sample.GuideObserved
                              && sample.Pad.left_stick_x == 0, "new device state after reconnect");
                    }
                    using (var limited = new VirtualPad("Studio virtual without Guide", false)) {
                        var sample = backend.Poll().Devices.Single(p => p.Id == limited.Id);
                        Check(limited.Id != one.Id && !sample.GuideAvailable && !sample.GuideObserved,
                              "missing Guide mapping");
                    }
                }
                Check(backend.Poll().Devices.All(p => p.Id != id1 && p.Id != id2), "removal");
                Console.WriteLine("PASS native SDL3 virtual devices: Guide combinations, absent Guide, axes, identity, hot-plug");
            }
        }
    }
}
