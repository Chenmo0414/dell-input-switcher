using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;

namespace DellInputSwitcher
{
    internal sealed class DisplayInput
    {
        internal static readonly DisplayInput[] All = {
            new DisplayInput("DP", "1 Windows / DP", 0x0F),
            new DisplayInput("HDMI", "2 HDMI", 0x11),
            new DisplayInput("USB-C", "3 Mac / USB-C", 0x1B)
        };
        internal readonly string Key, Label;
        internal readonly uint Code;
        internal DisplayInput(string key, string label, uint code) { Key = key; Label = label; Code = code; }
    }

    internal sealed class DdcMonitor : IDisposable
    {
        private const byte InputFeature = 0x60;
        private static readonly Regex Model = new Regex(@"\bU2720QM?\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private Physical[] handles;
        private readonly int index;
        private readonly Settings settings;

        internal static bool Matches(string name, string selected)
        {
            return string.IsNullOrEmpty(selected) ? Model.IsMatch(name) :
                string.Equals(name.Trim(), selected, StringComparison.OrdinalIgnoreCase);
        }

        private DdcMonitor(Physical[] all, int index, Settings settings) { handles = all; this.index = index; this.settings = settings; }
        internal string Name { get { return handles[index].Description; } }
        private IntPtr Handle { get { return handles[index].Handle; } }

        internal static DdcMonitor Open(Settings settings, List<string> available = null)
        {
            var matches = new List<DdcMonitor>();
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
                    // Local UI discovery only. Do not write monitor names to diagnostics or logs.
                    if (available != null && !string.IsNullOrWhiteSpace(name)) available.Add(name.Trim());
                    if (Matches(name, settings.Monitor)) targets.Add(i);
                }
                if (targets.Count == 1) matches.Add(new DdcMonitor(found, targets[0], settings));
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
            if (matches.Count != 0) throw new InvalidOperationException("检测到多个匹配的显示器，请指定唯一名称。");
            throw new InvalidOperationException("未找到目标显示器，请在设置中输入与 Windows 一致的显示器名称。");
        }

        internal uint ReadInput()
        {
            uint current, max, type;
            if (!GetVCPFeatureAndVCPFeatureReply(Handle, InputFeature, out type, out current, out max))
            {
                // A monitor can take a moment to answer after a source/wake transition.
                Thread.Sleep(120);
                if (!GetVCPFeatureAndVCPFeatureReply(Handle, InputFeature, out type, out current, out max))
                    throw NativeError("无法读取输入源，请检查显示器菜单里的 DDC/CI 是否开启");
            }
            // No write or source change is performed by this retry.
            // U2720QM firmware can return the same selector in both bytes (e.g. 0x0F0F).
            return Model.IsMatch(Name ?? "") ? NormalizeInput(current, settings) : current;
        }

        internal static uint NormalizeInput(uint current, Settings settings)
        {
            if (current > 0xFFFF) return current;
            uint high = current >> 8, low = current & 0xFF;
            if (high == low) return low;
            // U2720QM may report mixed known selectors, for example 0x0F1B for USB-C.
            if (settings.Inputs.Any(x => x.Code == high) &&
                settings.Inputs.Any(x => x.Code == low)) return low;
            return current;
        }

        internal void WriteInput(DisplayInput input)
        {
            if (!SetVCPFeature(Handle, InputFeature, input.Code)) throw NativeError("显示器未确认切换到 " + input.Label);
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
    }
}
