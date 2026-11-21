using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace DellInputSwitcher
{
    internal sealed class DisplayInput
    {
        internal static readonly DisplayInput[] All = {
            new DisplayInput("DP", "DisplayPort", 0x0F),
            new DisplayInput("HDMI", "HDMI", 0x11),
            new DisplayInput("USB-C", "USB-C", 0x1B)
        };
        internal readonly string Key, Label;
        internal readonly uint Code;
        private DisplayInput(string key, string label, uint code) { Key = key; Label = label; Code = code; }
    }

    internal sealed class DellMonitor : IDisposable
    {
        private const byte InputFeature = 0x60;
        private static readonly Regex Model = new Regex(@"\bU2720QM?\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private Physical[] handles;
        private readonly int index;

        private DellMonitor(Physical[] all, int index) { handles = all; this.index = index; }
        internal string Name { get { return handles[index].Description; } }
        private IntPtr Handle { get { return handles[index].Handle; } }

        internal static DellMonitor Open()
        {
            var matches = new List<DellMonitor>();
            var seen = new List<string>();
            EnumMonitor callback = delegate(IntPtr logical, IntPtr dc, IntPtr rect, IntPtr data)
            {
                uint count;
                if (!GetNumberOfPhysicalMonitorsFromHMONITOR(logical, out count) || count == 0 || count > 64) return true;
                var found = new Physical[count];
                if (!GetPhysicalMonitorsFromHMONITOR(logical, count, found)) return true;
                var targets = new List<int>();
                for (int i = 0; i < found.Length; i++)
                {
                    var name = found[i].Description ?? "";
                    seen.Add(name);
                    if (Model.IsMatch(name)) targets.Add(i);
                }
                if (targets.Count == 1) matches.Add(new DellMonitor(found, targets[0]));
                else
                {
                    DestroyPhysicalMonitors(count, found);
                    if (targets.Count > 1) matches.Add(null);
                }
                return true;
            };
            if (!EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, callback, IntPtr.Zero))
            {
                var error = NativeError("无法枚举显示器");
                foreach (var match in matches.Where(x => x != null)) match.Dispose();
                throw error;
            }
            if (matches.Count == 1 && matches[0] != null) return matches[0];
            foreach (var match in matches.Where(x => x != null)) match.Dispose();
            if (matches.Count != 0) throw new InvalidOperationException("检测到多台 U2720Q/QM，无法唯一定位显示器。");
            throw new InvalidOperationException("未检测到可控制的 Dell U2720Q/QM。" + (seen.Count == 0 ? "" : " 当前显示器：" + string.Join("、", seen)));
        }

        internal uint ReadInput()
        {
            uint current, max, type;
            if (!GetVCPFeatureAndVCPFeatureReply(Handle, InputFeature, out type, out current, out max))
                throw NativeError("无法读取输入源，请检查显示器菜单里的 DDC/CI 是否开启");
            // U2720QM firmware can return the same selector in both bytes (e.g. 0x0F0F).
            if (current <= 0xFFFF && (current >> 8) == (current & 0xFF)) return current & 0xFF;
            return current;
        }

        internal void WriteInput(DisplayInput input)
        {
            if (!SetVCPFeature(Handle, InputFeature, input.Code)) throw NativeError("显示器未确认切换到 " + input.Label);
        }

        internal string Capabilities()
        {
            Exception error = null;
            for (int i = 0; i < 2; i++)
            {
                Thread.Sleep(120);
                uint length;
                if (!GetCapabilitiesStringLength(Handle, out length) || length == 0 || length > 65536)
                {
                    error = NativeError("无法读取显示器能力长度");
                    continue;
                }
                var result = new StringBuilder((int)length);
                if (CapabilitiesRequestAndCapabilitiesReply(Handle, result, length)) return result.ToString();
                error = NativeError("无法读取显示器能力");
            }
            throw error;
        }

        private static Exception NativeError(string context)
        {
            int code = Marshal.GetLastWin32Error();
            return new Win32Exception(code, context + "（Windows 错误 0x" + unchecked((uint)code).ToString("X8") + "）。");
        }

        public void Dispose()
        {
            if (handles == null) return;
            DestroyPhysicalMonitors((uint)handles.Length, handles);
            handles = null;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct Physical
        {
            internal IntPtr Handle;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] internal string Description;
        }
        private delegate bool EnumMonitor(IntPtr monitor, IntPtr dc, IntPtr rect, IntPtr data);
        [DllImport("user32.dll", SetLastError = true)] private static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr rect, EnumMonitor callback, IntPtr data);
        [DllImport("dxva2.dll", SetLastError = true)] private static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr monitor, out uint count);
        [DllImport("dxva2.dll", SetLastError = true)] private static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr monitor, uint count, [Out] Physical[] handles);
        [DllImport("dxva2.dll", SetLastError = true)] private static extern bool DestroyPhysicalMonitors(uint count, [In] Physical[] handles);
        [DllImport("dxva2.dll", SetLastError = true)] private static extern bool GetVCPFeatureAndVCPFeatureReply(IntPtr monitor, byte feature, out uint type, out uint current, out uint max);
        [DllImport("dxva2.dll", SetLastError = true)] private static extern bool SetVCPFeature(IntPtr monitor, byte feature, uint value);
        [DllImport("dxva2.dll", SetLastError = true)] private static extern bool GetCapabilitiesStringLength(IntPtr monitor, out uint length);
        [DllImport("dxva2.dll", SetLastError = true, CharSet = CharSet.Ansi)] private static extern bool CapabilitiesRequestAndCapabilitiesReply(IntPtr monitor, StringBuilder result, uint length);
    }
}
