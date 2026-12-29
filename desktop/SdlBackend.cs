using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace Studio
{
    // The WPF dispatcher owns this backend. Only the SDL gamepad subsystem is needed.
    internal sealed class SdlBackend : IControllerBackend
    {
        const string Library = "SDL3.dll";
        const CallingConvention Cdecl = CallingConvention.Cdecl;
        const uint GamepadSubsystem = 0x2000;

        // SDL3 uses one-byte C bool. SDL maps each device's native layout to these positions.
        enum Button {
            South, East, West, North, Back, Guide, Start, LeftStick, RightStick,
            LeftShoulder, RightShoulder, DpadUp, DpadDown, DpadLeft, DpadRight
        }
        enum Axis { LeftX, LeftY, RightX, RightY, LeftTrigger, RightTrigger }

        [DllImport(Library, CallingConvention = Cdecl)] static extern void SDL_SetMainReady();
        [DllImport(Library, CallingConvention = Cdecl)] static extern byte SDL_InitSubSystem(uint flags);
        [DllImport(Library, CallingConvention = Cdecl)] static extern void SDL_QuitSubSystem(uint flags);
        [DllImport(Library, CallingConvention = Cdecl)] static extern IntPtr SDL_GetError();
        [DllImport(Library, CallingConvention = Cdecl)] static extern void SDL_UpdateGamepads();
        [DllImport(Library, CallingConvention = Cdecl)] static extern void SDL_FlushEvents(uint min, uint max);
        [DllImport(Library, CallingConvention = Cdecl)] static extern IntPtr SDL_GetGamepads(out int count);
        [DllImport(Library, CallingConvention = Cdecl)] static extern void SDL_free(IntPtr memory);
        [DllImport(Library, CallingConvention = Cdecl)] static extern IntPtr SDL_OpenGamepad(uint id);
        [DllImport(Library, CallingConvention = Cdecl)] static extern void SDL_CloseGamepad(IntPtr pad);
        [DllImport(Library, CallingConvention = Cdecl)] static extern byte SDL_GamepadConnected(IntPtr pad);
        [DllImport(Library, CallingConvention = Cdecl)] static extern IntPtr SDL_GetJoystickNameForID(uint id);
        [DllImport(Library, CallingConvention = Cdecl)] static extern IntPtr SDL_GetGamepadName(IntPtr pad);
        [DllImport(Library, CallingConvention = Cdecl)] static extern int SDL_GetGamepadType(IntPtr pad);
        [DllImport(Library, CallingConvention = Cdecl)] static extern byte SDL_GamepadHasButton(IntPtr pad, Button button);
        [DllImport(Library, CallingConvention = Cdecl)] static extern byte SDL_GetGamepadButton(IntPtr pad, Button button);
        [DllImport(Library, CallingConvention = Cdecl)] static extern short SDL_GetGamepadAxis(IntPtr pad, Axis axis);

        sealed class Device
        {
            public IntPtr Handle;
            public string Name, Profile;
            public bool GuideObserved;
        }

        // An instance ID survives reordering and changes on reconnect, even for two identical pads.
        readonly Dictionary<uint, Device> devices = new Dictionary<uint, Device>();
        bool initialized;
        string failure;

        public SdlBackend()
        {
            if (!File.Exists(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, Library))) {
                failure = Ui.Pick("缺少 SDL3.dll，实体手柄不可用。", "Missing SDL3.dll. Physical controllers unavailable.");
                return;
            }
            try {
                SDL_SetMainReady();
                initialized = SDL_InitSubSystem(GamepadSubsystem) != 0;
                if (!initialized) failure = Ui.Pick("SDL3 初始化失败 · ", "SDL3 startup failed · ") + Error();
            } catch (DllNotFoundException ex) { failure = ex.Message; }
              catch (EntryPointNotFoundException ex) { failure = ex.Message; }
              catch (BadImageFormatException ex) { failure = ex.Message; }
        }

        static string Utf8(IntPtr value)
        {
            if (value == IntPtr.Zero) return "";
            int n = 0;
            while (Marshal.ReadByte(value, n) != 0) n++;
            var data = new byte[n];
            Marshal.Copy(value, data, 0, n);
            return Encoding.UTF8.GetString(data);
        }

        internal static string Error() { return Utf8(SDL_GetError()); }

        static string Profile(int type)
        {
            switch (type) {
                case 2: case 3: return "xbox"; // SDL_GAMEPAD_TYPE_XBOX360 / XBOXONE
                case 5: return "ps4";
                case 6: return "ps5";
                default: return "generic";
            }
        }

        public ControllerPoll Poll()
        {
            if (!initialized) return new ControllerPoll { Status = failure ?? Ui.Pick("SDL3 已关闭", "SDL3 closed") };
            // We read state directly. Drain only SDL joystick/gamepad events to bound its queue.
            SDL_UpdateGamepads();
            SDL_FlushEvents(0x600, 0x6ff);
            int count;
            IntPtr ids = SDL_GetGamepads(out count);
            if (ids == IntPtr.Zero) return new ControllerPoll { Status = Ui.Pick("SDL3 枚举失败 · ", "SDL3 enumeration failed · ") + Error() };
            var live = new HashSet<uint>();
            try {
                for (int i = 0; i < count; i++) live.Add(unchecked((uint)Marshal.ReadInt32(ids, i * 4)));
            } finally { SDL_free(ids); }

            var result = new ControllerPoll();
            var errors = new List<string>();
            foreach (uint id in devices.Keys.Where(i => !live.Contains(i)).ToArray()) Close(id);
            foreach (uint id in live.OrderBy(i => i)) {
                Device device;
                if (!devices.TryGetValue(id, out device)) {
                    IntPtr handle = SDL_OpenGamepad(id);
                    if (handle == IntPtr.Zero) {
                        errors.Add(Ui.Pick("无法打开 #", "Cannot open #") + id + " · " + Error());
                        continue;
                    }
                    device = new Device {
                        Handle = handle, Name = Utf8(SDL_GetJoystickNameForID(id)),
                        Profile = Profile(SDL_GetGamepadType(handle))
                    };
                    // SDL's gamepad mapping can share one friendly name across multiple devices.
                    if (String.IsNullOrWhiteSpace(device.Name)) device.Name = Utf8(SDL_GetGamepadName(handle));
                    if (String.IsNullOrWhiteSpace(device.Name)) device.Name = "SDL #" + id;
                    devices.Add(id, device);
                }

                var sample = Read(id, device);
                if (SDL_GamepadConnected(device.Handle) == 0) {
                    errors.Add(device.Name + Ui.Pick(" 已断开", " disconnected"));
                    Close(id);
                    continue;
                }
                result.Devices.Add(sample);
            }
            result.Status = String.Join(" / ", errors);
            return result;
        }

        static double Stick(IntPtr pad, Axis axis)
        {
            short value = SDL_GetGamepadAxis(pad, axis);
            return value / (value < 0 ? 32768.0 : 32767.0);
        }

        static ControllerSample Read(uint id, Device device)
        {
            IntPtr pad = device.Handle;
            // HasButton describes SDL's mapping. Only an actual press verifies the Guide path.
            bool mapped = SDL_GamepadHasButton(pad, Button.Guide) != 0;
            bool guide = mapped && SDL_GetGamepadButton(pad, Button.Guide) != 0;
            device.GuideObserved = mapped && (device.GuideObserved || guide);
            return new ControllerSample {
                Id = id.ToString(CultureInfo.InvariantCulture), Name = device.Name, Profile = device.Profile,
                GuideAvailable = mapped, GuideObserved = device.GuideObserved,
                Pad = new PadState {
                    left_stick_x = Stick(pad, Axis.LeftX), left_stick_y = Stick(pad, Axis.LeftY),
                    right_stick_x = Stick(pad, Axis.RightX), right_stick_y = Stick(pad, Axis.RightY),
                    left_trigger = SDL_GetGamepadAxis(pad, Axis.LeftTrigger) / 32767.0,
                    right_trigger = SDL_GetGamepadAxis(pad, Axis.RightTrigger) / 32767.0,
                    a = SDL_GetGamepadButton(pad, Button.South) != 0, b = SDL_GetGamepadButton(pad, Button.East) != 0,
                    x = SDL_GetGamepadButton(pad, Button.West) != 0, y = SDL_GetGamepadButton(pad, Button.North) != 0,
                    guide = guide, start = SDL_GetGamepadButton(pad, Button.Start) != 0,
                    back = SDL_GetGamepadButton(pad, Button.Back) != 0,
                    left_stick_button = SDL_GetGamepadButton(pad, Button.LeftStick) != 0,
                    right_stick_button = SDL_GetGamepadButton(pad, Button.RightStick) != 0,
                    left_bumper = SDL_GetGamepadButton(pad, Button.LeftShoulder) != 0,
                    right_bumper = SDL_GetGamepadButton(pad, Button.RightShoulder) != 0,
                    dpad_up = SDL_GetGamepadButton(pad, Button.DpadUp) != 0,
                    dpad_down = SDL_GetGamepadButton(pad, Button.DpadDown) != 0,
                    dpad_left = SDL_GetGamepadButton(pad, Button.DpadLeft) != 0,
                    dpad_right = SDL_GetGamepadButton(pad, Button.DpadRight) != 0
                }
            };
        }

        void Close(uint id)
        {
            SDL_CloseGamepad(devices[id].Handle);
            devices.Remove(id);
        }

        public void Dispose()
        {
            if (!initialized) return;
            foreach (uint id in devices.Keys.ToArray()) Close(id);
            SDL_QuitSubSystem(GamepadSubsystem);
            initialized = false;
        }
    }
}
