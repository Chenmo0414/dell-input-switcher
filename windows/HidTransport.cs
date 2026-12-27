using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace DellInputSwitcher
{
    internal sealed class HidInterface
    {
        internal string Path;
        internal ushort Pid, UsagePage, Usage, InputLength, OutputLength;
        internal bool IsReceiver { get { return Pid == 0xC52B || Pid == 0xC532; } }
    }

    internal sealed class HidTransport : IDisposable
    {
        private readonly SafeFileHandle handle;
        private readonly IntPtr signal, operation, buffer;
        private readonly HidInterface info;

        internal HidTransport(HidInterface info)
        {
            this.info = info;
            handle = Open(info.Path, 0xC0000000, 0x40000000);
            if (handle.IsInvalid)
            {
                var error = new Win32Exception();
                handle.Dispose();
                throw error;
            }
            signal = CreateEvent(IntPtr.Zero, true, false, IntPtr.Zero);
            if (signal == IntPtr.Zero)
            {
                var error = new Win32Exception();
                handle.Dispose();
                throw error;
            }
            operation = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(Overlapped)));
            buffer = Marshal.AllocHGlobal(Math.Max(info.InputLength, info.OutputLength));
        }

        internal void Write(byte[] report)
        {
            var padded = new byte[info.OutputLength];
            if (report.Length > padded.Length) throw new InvalidOperationException("HID 输出报告长度不匹配。");
            Array.Copy(report, padded, report.Length);
            Marshal.Copy(padded, 0, buffer, padded.Length);
            if (Transfer(true, padded.Length, 600) != padded.Length) throw new InvalidOperationException("HID 写入不完整。");
        }

        internal byte[] Read(int timeout)
        {
            int bytes = Transfer(false, info.InputLength, timeout);
            var result = new byte[bytes];
            Marshal.Copy(buffer, result, 0, bytes);
            return result;
        }

        private int Transfer(bool write, int size, int timeout)
        {
            if (!ResetEvent(signal)) throw new Win32Exception();
            Marshal.StructureToPtr(new Overlapped { Event = signal }, operation, false);
            uint bytes;
            bool success = write ? WriteFile(handle, buffer, (uint)size, out bytes, operation) : ReadFile(handle, buffer, (uint)size, out bytes, operation);
            if (success) return (int)bytes;
            int error = Marshal.GetLastWin32Error();
            if (error != 997) throw new Win32Exception(error); // ERROR_IO_PENDING
            uint wait = WaitForSingleObject(signal, (uint)timeout);
            if (wait != 0)
            {
                error = Marshal.GetLastWin32Error();
                CancelIoEx(handle, operation);
                // The buffer and OVERLAPPED must stay valid until Windows completes cancellation.
                GetOverlappedResult(handle, operation, out bytes, true);
                if (wait == 258) throw new TimeoutException("设备没有及时响应 HID++ 请求。");
                throw new Win32Exception(error);
            }
            if (!GetOverlappedResult(handle, operation, out bytes, false)) throw new Win32Exception();
            return (int)bytes;
        }

        internal static List<HidInterface> Find()
        {
            Guid guid;
            HidD_GetHidGuid(out guid);
            var result = new List<HidInterface>();
            IntPtr devices = SetupDiGetClassDevs(ref guid, IntPtr.Zero, IntPtr.Zero, 0x12);
            if (devices == new IntPtr(-1)) throw new Win32Exception();
            try
            {
                for (uint index = 0; ; index++)
                {
                    var data = new InterfaceData { Size = Marshal.SizeOf(typeof(InterfaceData)) };
                    if (!SetupDiEnumDeviceInterfaces(devices, IntPtr.Zero, ref guid, index, ref data))
                    {
                        int error = Marshal.GetLastWin32Error();
                        if (error != 259) throw new Win32Exception(error);
                        break;
                    }
                    int required;
                    SetupDiGetDeviceInterfaceDetail(devices, ref data, IntPtr.Zero, 0, out required, IntPtr.Zero);
                    if (required < 8 || required > 65536) continue;
                    IntPtr detail = Marshal.AllocHGlobal(required);
                    try
                    {
                        Marshal.WriteInt32(detail, IntPtr.Size == 8 ? 8 : 6);
                        if (!SetupDiGetDeviceInterfaceDetail(devices, ref data, detail, required, out required, IntPtr.Zero)) continue;
                        var path = Marshal.PtrToStringUni(IntPtr.Add(detail, 4));
                        if (path == null || path.IndexOf("046d", StringComparison.OrdinalIgnoreCase) < 0) continue;
                        using (var query = Open(path, 0, 0))
                        {
                            var attr = new Attributes { Size = Marshal.SizeOf(typeof(Attributes)) };
                            IntPtr prep;
                            if (query.IsInvalid || !HidD_GetAttributes(query, ref attr) || attr.Vid != 0x046D || !HidD_GetPreparsedData(query, out prep)) continue;
                            try
                            {
                                Caps caps;
                                if (HidP_GetCaps(prep, out caps) != 0x00110000 || caps.InputLength < 7 || caps.OutputLength < 7) continue;
                                result.Add(new HidInterface { Path = path, Pid = attr.Pid, UsagePage = caps.UsagePage, Usage = caps.Usage, InputLength = caps.InputLength, OutputLength = caps.OutputLength });
                            }
                            finally { HidD_FreePreparsedData(prep); }
                        }
                    }
                    finally { Marshal.FreeHGlobal(detail); }
                }
            }
            finally { SetupDiDestroyDeviceInfoList(devices); }
            return result;
        }

        private static SafeFileHandle Open(string path, uint access, uint flags)
        {
            return CreateFile(path, access, 3, IntPtr.Zero, 3, flags, IntPtr.Zero);
        }

        public void Dispose()
        {
            handle.Dispose();
            CloseHandle(signal);
            Marshal.FreeHGlobal(buffer);
            Marshal.FreeHGlobal(operation);
        }

        [StructLayout(LayoutKind.Sequential)] private struct InterfaceData { internal int Size; private Guid Guid; private uint Flags; private IntPtr Reserved; }
        [StructLayout(LayoutKind.Sequential)] private struct Attributes { internal int Size; internal ushort Vid, Pid; private ushort Version; }
        [StructLayout(LayoutKind.Sequential)] private struct Caps
        {
            internal ushort Usage, UsagePage, InputLength, OutputLength;
            private ushort FeatureLength;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)] private ushort[] Reserved;
            private ushort LinkNodes, InputButtons, InputValues, InputIndices, OutputButtons, OutputValues, OutputIndices, FeatureButtons, FeatureValues, FeatureIndices;
        }
        [StructLayout(LayoutKind.Sequential)] private struct Overlapped { private IntPtr Internal, InternalHigh; private uint Offset, OffsetHigh; internal IntPtr Event; }

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr SetupDiGetClassDevs(ref Guid guid, IntPtr enumerator, IntPtr parent, uint flags);
        [DllImport("setupapi.dll", SetLastError = true)] private static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr device, ref Guid guid, uint index, ref InterfaceData data);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr set, ref InterfaceData data, IntPtr detail, int size, out int needed, IntPtr device);
        [DllImport("setupapi.dll")] private static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
        [DllImport("hid.dll")] private static extern void HidD_GetHidGuid(out Guid guid);
        [DllImport("hid.dll")] [return: MarshalAs(UnmanagedType.U1)] private static extern bool HidD_GetAttributes(SafeFileHandle handle, ref Attributes attributes);
        [DllImport("hid.dll")] [return: MarshalAs(UnmanagedType.U1)] private static extern bool HidD_GetPreparsedData(SafeFileHandle handle, out IntPtr data);
        [DllImport("hid.dll")] [return: MarshalAs(UnmanagedType.U1)] private static extern bool HidD_FreePreparsedData(IntPtr data);
        [DllImport("hid.dll")] private static extern int HidP_GetCaps(IntPtr data, out Caps caps);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr CreateEvent(IntPtr security, bool manual, bool initial, IntPtr name);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool ReadFile(SafeFileHandle handle, IntPtr bytes, uint count, out uint transferred, IntPtr operation);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool WriteFile(SafeFileHandle handle, IntPtr bytes, uint count, out uint transferred, IntPtr operation);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetOverlappedResult(SafeFileHandle handle, IntPtr operation, out uint transferred, bool wait);
        [DllImport("kernel32.dll")] private static extern bool CancelIoEx(SafeFileHandle handle, IntPtr operation);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern uint WaitForSingleObject(IntPtr handle, uint timeout);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool ResetEvent(IntPtr handle);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
    }
}
