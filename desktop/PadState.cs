using System;
using System.Collections.Generic;
using System.Reflection;

namespace Studio
{
    internal enum InputMode { KeyboardOnly, OneControllerKeyboard, TwoControllers }

    // Wire format consumed by studio.Gamepads.sample. Always send a complete pair of samples.
    internal sealed class PadState
    {
        public double left_stick_x, left_stick_y, right_stick_x, right_stick_y, left_trigger, right_trigger;
        public bool a, b, x, y, guide, start, back, dpad_up, dpad_down, dpad_left, dpad_right,
                    left_bumper, right_bumper, left_stick_button, right_stick_button;

        internal static readonly FieldInfo[] Fields = typeof(PadState).GetFields(BindingFlags.Instance | BindingFlags.Public);
        internal PadState Copy() { return (PadState)MemberwiseClone(); }
    }

    internal sealed class ControllerSample
    {
        public string Id, Name, Profile;
        public bool GuideAvailable, GuideObserved;
        public PadState Pad = new PadState();
    }

    internal sealed class ControllerPoll
    {
        public List<ControllerSample> Devices = new List<ControllerSample>();
        public string Status = "";
    }

    internal interface IControllerBackend : IDisposable
    {
        ControllerPoll Poll();
    }

    internal sealed class InputView
    {
        public InputMode Mode;
        public int Count;
        public string DeviceA, DeviceB, Source1, Source2, Hint, Status, KeyboardMap;
        public PadState One, Two;
    }
}
