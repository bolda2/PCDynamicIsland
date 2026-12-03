using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace PCDynamicIsland.Modules;

/// <summary>
/// Minimal HID access through hid.dll / setupapi.dll / kernel32.dll (no NuGet package). Enumerates HID interfaces and does overlapped
/// reads/writes with a timeout so a sleeping device can never block the app. NEVER compiled or run on Windows yet.
/// </summary>
internal static class HidNative
{
    private const uint GENERIC_READ = 0x80000000, GENERIC_WRITE = 0x40000000, FILE_SHARE_READ = 1, FILE_SHARE_WRITE = 2, OPEN_EXISTING = 3,
        FILE_FLAG_OVERLAPPED = 0x40000000, DIGCF_PRESENT = 0x2, DIGCF_DEVICEINTERFACE = 0x10, WAIT_OBJECT_0 = 0;
    private const int ERROR_IO_PENDING = 997, HIDP_STATUS_SUCCESS = 0x110000;
    private static readonly IntPtr InvalidHandle = new(-1);

    [StructLayout(LayoutKind.Sequential)] private struct SP_DEVICE_INTERFACE_DATA { public int cbSize; public Guid InterfaceClassGuid; public int Flags; public IntPtr Reserved; }
    [StructLayout(LayoutKind.Sequential)] private struct HIDD_ATTRIBUTES { public int Size; public ushort VendorID, ProductID, VersionNumber; }
    [StructLayout(LayoutKind.Sequential)]
    private struct HIDP_CAPS
    {
        public ushort Usage, UsagePage, InputReportByteLength, OutputReportByteLength, FeatureReportByteLength;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)] public ushort[] Reserved;
        public ushort NumberLinkCollectionNodes, NumberInputButtonCaps, NumberInputValueCaps, NumberInputDataIndices,
            NumberOutputButtonCaps, NumberOutputValueCaps, NumberOutputDataIndices, NumberFeatureButtonCaps, NumberFeatureValueCaps, NumberFeatureDataIndices;
    }
    [StructLayout(LayoutKind.Sequential)] private struct OVERLAPPED { public IntPtr Internal, InternalHigh; public uint Offset, OffsetHigh; public IntPtr hEvent; }

    [DllImport("hid.dll")] private static extern void HidD_GetHidGuid(out Guid g);
    [DllImport("hid.dll", SetLastError = true)] private static extern bool HidD_GetAttributes(IntPtr h, ref HIDD_ATTRIBUTES a);
    [DllImport("hid.dll", SetLastError = true)] private static extern bool HidD_GetPreparsedData(IntPtr h, out IntPtr data);
    [DllImport("hid.dll")] private static extern bool HidD_FreePreparsedData(IntPtr data);
    [DllImport("hid.dll")] private static extern int HidP_GetCaps(IntPtr data, out HIDP_CAPS caps);
    [DllImport("setupapi.dll", SetLastError = true)] private static extern IntPtr SetupDiGetClassDevs(ref Guid g, IntPtr enumerator, IntPtr hwnd, uint flags);
    [DllImport("setupapi.dll", SetLastError = true)] private static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr devInfo, ref Guid g, uint index, ref SP_DEVICE_INTERFACE_DATA data);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "SetupDiGetDeviceInterfaceDetailW")]
    private static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr set, ref SP_DEVICE_INTERFACE_DATA data, IntPtr detail, int size, out int required, IntPtr devInfoData);
    [DllImport("setupapi.dll")] private static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CreateFileW")]
    private static extern IntPtr CreateFile(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool ReadFile(IntPtr h, IntPtr buf, uint n, out uint read, IntPtr ov);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool WriteFile(IntPtr h, IntPtr buf, uint n, out uint written, IntPtr ov);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr CreateEvent(IntPtr security, bool manualReset, bool initial, string? name);
    [DllImport("kernel32.dll")] private static extern bool ResetEvent(IntPtr h);
    [DllImport("kernel32.dll")] private static extern uint WaitForSingleObject(IntPtr h, uint ms);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetOverlappedResult(IntPtr h, IntPtr ov, out uint n, bool wait);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool CancelIoEx(IntPtr h, IntPtr ov);

    internal sealed record HidInfo(string Path, ushort Vid, ushort Pid, ushort UsagePage, ushort Usage, int InputLen, int OutputLen);

    /// <summary>All present HID interfaces, with vendor/product and top-level usage (opened with zero access, so nothing is read or written).</summary>
    internal static List<HidInfo> Enumerate()
    {
        var result = new List<HidInfo>();
        HidD_GetHidGuid(out var guid);
        IntPtr set = SetupDiGetClassDevs(ref guid, IntPtr.Zero, IntPtr.Zero, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
        if (set == InvalidHandle || set == IntPtr.Zero) return result;
        try
        {
            for (uint i = 0; i < 512; i++)
            {
                var data = new SP_DEVICE_INTERFACE_DATA { cbSize = Marshal.SizeOf<SP_DEVICE_INTERFACE_DATA>() };
                if (!SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref guid, i, ref data)) break;
                string? path = DevicePath(set, ref data);
                if (path == null) continue;
                var info = Query(path);
                if (info != null) result.Add(info);
            }
        }
        finally { SetupDiDestroyDeviceInfoList(set); }
        return result;
    }

    private static string? DevicePath(IntPtr set, ref SP_DEVICE_INTERFACE_DATA data)
    {
        SetupDiGetDeviceInterfaceDetail(set, ref data, IntPtr.Zero, 0, out int required, IntPtr.Zero);   // first call only reports the size
        if (required <= 4) return null;
        IntPtr buf = Marshal.AllocHGlobal(required);
        try
        {
            Marshal.WriteInt32(buf, 0, IntPtr.Size == 8 ? 8 : 6);       // cbSize of SP_DEVICE_INTERFACE_DETAIL_DATA_W
            if (!SetupDiGetDeviceInterfaceDetail(set, ref data, buf, required, out _, IntPtr.Zero)) return null;
            return Marshal.PtrToStringUni(IntPtr.Add(buf, 4));
        }
        finally { Marshal.FreeHGlobal(buf); }
    }

    private static HidInfo? Query(string path)
    {
        IntPtr h = CreateFile(path, 0, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
        if (h == InvalidHandle) return null;
        try
        {
            var attr = new HIDD_ATTRIBUTES { Size = Marshal.SizeOf<HIDD_ATTRIBUTES>() };
            if (!HidD_GetAttributes(h, ref attr)) return null;
            if (!HidD_GetPreparsedData(h, out IntPtr pp)) return null;
            try
            {
                if (HidP_GetCaps(pp, out var caps) != HIDP_STATUS_SUCCESS) return null;
                return new HidInfo(path, attr.VendorID, attr.ProductID, caps.UsagePage, caps.Usage, caps.InputReportByteLength, caps.OutputReportByteLength);
            }
            finally { HidD_FreePreparsedData(pp); }
        }
        finally { CloseHandle(h); }
    }

    /// <summary>An open, overlapped read/write HID interface. Every transfer has a timeout; a timed-out transfer is cancelled.</summary>
    internal sealed class Device : IDisposable
    {
        private IntPtr _h, _ov, _evt;
        public int InputLen { get; }
        public int OutputLen { get; }

        private Device(IntPtr h, int inLen, int outLen)
        {
            _h = h; InputLen = inLen; OutputLen = outLen;
            _evt = CreateEvent(IntPtr.Zero, true, false, null);
            _ov = Marshal.AllocHGlobal(Marshal.SizeOf<OVERLAPPED>());
        }

        public static Device? Open(HidInfo info)
        {
            IntPtr h = CreateFile(info.Path, GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, FILE_FLAG_OVERLAPPED, IntPtr.Zero);
            return h == InvalidHandle ? null : new Device(h, info.InputLen, info.OutputLen);
        }

        public bool Write(byte[] report, int timeoutMs = 500)
        {
            int len = Math.Max(OutputLen, report.Length);
            IntPtr buf = Marshal.AllocHGlobal(len);
            try
            {
                for (int i = 0; i < len; i++) Marshal.WriteByte(buf, i, i < report.Length ? report[i] : (byte)0);
                return Transfer(true, buf, (uint)len, timeoutMs, out _);
            }
            finally { Marshal.FreeHGlobal(buf); }
        }

        /// <summary>One input report, or null on timeout / error.</summary>
        public byte[]? Read(int timeoutMs)
        {
            int len = Math.Max(InputLen, 1);
            IntPtr buf = Marshal.AllocHGlobal(len);
            try
            {
                if (!Transfer(false, buf, (uint)len, timeoutMs, out uint done) || done == 0) return null;
                var res = new byte[done];
                Marshal.Copy(buf, res, 0, (int)done);
                return res;
            }
            finally { Marshal.FreeHGlobal(buf); }
        }

        private bool Transfer(bool write, IntPtr buf, uint len, int timeoutMs, out uint done)
        {
            done = 0;
            Marshal.StructureToPtr(new OVERLAPPED { hEvent = _evt }, _ov, false);
            ResetEvent(_evt);
            bool ok = write ? WriteFile(_h, buf, len, out done, _ov) : ReadFile(_h, buf, len, out done, _ov);
            if (ok) return true;
            if (Marshal.GetLastWin32Error() != ERROR_IO_PENDING) return false;
            if (WaitForSingleObject(_evt, (uint)Math.Max(1, timeoutMs)) == WAIT_OBJECT_0)
                return GetOverlappedResult(_h, _ov, out done, false);
            CancelIoEx(_h, _ov);
            GetOverlappedResult(_h, _ov, out _, true);      // wait until the cancelled transfer is really finished before the buffer is freed
            return false;
        }

        public void Dispose()
        {
            if (_h != IntPtr.Zero) { CloseHandle(_h); _h = IntPtr.Zero; }
            if (_evt != IntPtr.Zero) { CloseHandle(_evt); _evt = IntPtr.Zero; }
            if (_ov != IntPtr.Zero) { Marshal.FreeHGlobal(_ov); _ov = IntPtr.Zero; }
        }
    }
}
