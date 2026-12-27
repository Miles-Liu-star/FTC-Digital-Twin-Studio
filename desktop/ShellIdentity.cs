using System;
using System.Runtime.InteropServices;

namespace Studio
{
    // Also loaded by Create-Shortcuts.ps1. Keep the property keys in one place.
    public static class ShellIdentity
    {
        public const string Name = "FTC Digital Twin Studio";
        public const string AppId = "FTCDigitalTwinStudio.Desktop";
        const uint Command = 2, Icon = 3, DisplayName = 4, Id = 5;

        [StructLayout(LayoutKind.Sequential, Pack = 4)]
        struct Key
        {
            public Guid Format;
            public uint Property;
        }

        [StructLayout(LayoutKind.Explicit, Size = 24)]
        struct Variant
        {
            [FieldOffset(0)] public ushort Type;
            [FieldOffset(8)] public IntPtr Value;
        }

        [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IPropertyStore
        {
            void GetCount(out uint count);
            void GetAt(uint index, out Key key);
            void GetValue(ref Key key, out Variant value);
            void SetValue(ref Key key, ref Variant value);
            void Commit();
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        static extern void SetCurrentProcessExplicitAppUserModelID(string id);
        [DllImport("shell32.dll", PreserveSig = false)]
        static extern void SHGetPropertyStoreForWindow(IntPtr hwnd, ref Guid iid, out IPropertyStore store);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        static extern void SHGetPropertyStoreFromParsingName(string path, IntPtr context, uint flags,
                                                            ref Guid iid, out IPropertyStore store);

        internal static void Initialize() { SetCurrentProcessExplicitAppUserModelID(AppId); }

        static void Set(IPropertyStore store, uint property, string text)
        {
            var key = new Key { Format = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), Property = property };
            var value = new Variant();
            if (text != null) {
                value.Type = 31; // VT_LPWSTR
                value.Value = Marshal.StringToCoTaskMemUni(text);
            }
            try { store.SetValue(ref key, ref value); }
            finally { Marshal.FreeCoTaskMem(value.Value); }
        }

        public static void StampShortcut(string path)
        {
            Guid iid = typeof(IPropertyStore).GUID;
            IPropertyStore store;
            SHGetPropertyStoreFromParsingName(path, IntPtr.Zero, 2, ref iid, out store); // GPS_READWRITE
            try {
                Set(store, Id, AppId);
                store.Commit();
            } finally { Marshal.ReleaseComObject(store); }
        }

        // Apply relaunch details before the window ID. Clear them with VT_EMPTY before destruction.
        internal static void ConfigureWindow(IntPtr hwnd, string launcher)
        {
            Guid iid = typeof(IPropertyStore).GUID;
            IPropertyStore store;
            SHGetPropertyStoreForWindow(hwnd, ref iid, out store);
            try {
                Set(store, Command, launcher == null ? null : "\"" + launcher + "\"");
                // The Framework C# compiler stores /win32icon as group ID 32512.
                Set(store, Icon, launcher == null ? null : launcher + ",-32512");
                Set(store, DisplayName, launcher == null ? null : Name);
                Set(store, Id, launcher == null ? null : AppId);
            } finally { Marshal.ReleaseComObject(store); }
        }
    }
}
