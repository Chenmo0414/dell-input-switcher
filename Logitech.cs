using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace DellInputSwitcher
{
    internal enum Peripheral { Mouse, Keyboard }

    internal sealed class LogitechDevice : IDisposable
    {
        private const ushort ChangeHostFeature = 0x1814;
        private const ushort HostsInfoFeature = 0x1815;
        private readonly HidTransport transport;
        private readonly byte address;
        private readonly string connection;
        private readonly Peripheral peripheral;
        private readonly bool watcher;
        private byte softwareId;
        private byte changeHost;
        internal int Current { get; private set; }
        internal int Count { get; private set; }
        internal readonly Dictionary<int, bool> Pairing = new Dictionary<int, bool>();
        internal readonly Dictionary<int, string> Names = new Dictionary<int, string>();

        internal static string Label(Peripheral kind) { return kind == Peripheral.Mouse ? "MX Anywhere 2S" : "Pebble K390"; }

        private LogitechDevice(HidInterface info, byte address, Peripheral peripheral, bool watcher)
        {
            this.address = address;
            this.peripheral = peripheral;
            this.watcher = watcher;
            softwareId = watcher ? (byte)12 : (byte)9;
            connection = info.IsReceiver ? "Unifying" : "蓝牙";
            transport = new HidTransport(info);
        }

        internal static LogitechDevice Open(Peripheral kind, IList<HidInterface> interfaces, Action<string> trace, bool names, bool watcher = false)
        {
            ushort pid = kind == Peripheral.Mouse ? (ushort)0xB01A : (ushort)0xB377;
            var errors = new List<string>();
            var direct = interfaces.Where(x => x.Pid == pid && x.UsagePage == 0xFF43 && x.Usage == 0x0202 && x.OutputLength >= 20).ToArray();
            if (direct.Length > 1) throw new InvalidOperationException("检测到多个同型号的 " + Label(kind) + "，请只连接要联动的那一只。");
            foreach (var hid in direct)
            {
                foreach (byte address in new byte[] { 0xFF, 0x00 })
                {
                    LogitechDevice device = null;
                    try
                    {
                        device = new LogitechDevice(hid, address, kind, watcher);
                        device.ReadState(names);
                        return device;
                    }
                    catch (Exception ex)
                    {
                        if (device != null) device.Dispose();
                        var error = "蓝牙 " + address.ToString("X2") + "：" + ex.Message;
                        errors.Add(error);
                        trace(error);
                    }
                }
            }

            if (kind == Peripheral.Mouse)
            {
                // A mouse paired over Bluetooth may currently be using its Unifying receiver.
                foreach (var receiver in interfaces.Where(x => x.IsReceiver && x.UsagePage == 0xFF00 && x.Usage == 2 && x.OutputLength >= 20))
                {
                    for (byte slot = 1; slot <= 6; slot++)
                    {
                        LogitechDevice device = null;
                        try
                        {
                            device = new LogitechDevice(receiver, slot, kind, watcher);
                            string name = device.ReadDeviceName();
                            trace("Unifying 槽 " + slot + "：" + name);
                            if (name.IndexOf(Label(kind), StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                device.ReadState(names);
                                return device;
                            }
                        }
                        catch (Exception ex) { trace("Unifying 槽 " + slot + "：" + ex.Message); }
                        if (device != null) device.Dispose();
                    }
                }
            }

            string detail = errors.Count == 0 ? "" : " " + errors[0];
            throw new InvalidOperationException(Label(kind) + " 未连接或未响应。请先唤醒设备，切到连接本机的档位后重试。" + detail);
        }

        private string ReadDeviceName()
        {
            byte feature = FindFeature(0x0005, 250);
            if (feature == 0) return "(未知设备)";
            int length = Call(feature, 0, 250)[4];
            if (length < 1 || length > 64) return "(未知设备)";
            var name = new List<byte>();
            while (name.Count < length)
            {
                var reply = Call(feature, 1, 300, (byte)name.Count);
                name.AddRange(reply.Skip(4).Take(length - name.Count));
            }
            return Encoding.UTF8.GetString(name.ToArray()).TrimEnd('\0');
        }

        private void ReadState(bool names)
        {
            changeHost = FindFeature(ChangeHostFeature, 650);
            if (changeHost == 0) throw new InvalidOperationException("设备未提供 Easy-Switch 控制。");
            var state = Call(changeHost, 0, 650);
            Count = state[4];
            Current = state[5] + 1;
            if (Count < 2 || Count > 3 || Current > Count) throw new InvalidDataException("设备返回了无法识别的 Easy-Switch 档位。");
            Pairing[Current] = true;
            byte hosts;
            try { hosts = FindFeature(HostsInfoFeature, 400); }
            catch (TimeoutException) { return; }
            catch (IOException) { return; }
            if (hosts == 0) return;
            byte[] overview;
            try { overview = Call(hosts, 0, 400); }
            catch (TimeoutException) { return; }
            catch (IOException) { return; }
            if ((overview[4] & 1) == 0 || overview[6] != Count) return;
            for (byte slot = 0; slot < Count; slot++)
            {
                try
                {
                    var details = Call(hosts, 1, 400, slot);
                    if (details[4] != slot) continue;
                    Pairing[slot + 1] = details[5] != 0;
                    if (!names || !Pairing[slot + 1]) continue;
                    int length = details[8];
                    if (length > 96) continue;
                    var name = new List<byte>();
                    while (name.Count < length)
                    {
                        var reply = Call(hosts, 3, 400, slot, (byte)name.Count);
                        if (reply[4] != slot || reply[5] != name.Count) break;
                        name.AddRange(reply.Skip(6).Take(length - name.Count));
                    }
                    if (name.Count == length) Names[slot + 1] = Encoding.UTF8.GetString(name.ToArray()).Trim();
                }
                catch (TimeoutException) { }
                catch (IOException) { }
            }
        }

        internal string Describe()
        {
            var slots = Enumerable.Range(1, Count).Select(i =>
            {
                string name;
                bool paired;
                return i + " 档：" + (i == Current ? "本机，" : "") +
                    (Pairing.TryGetValue(i, out paired) ? (paired ? "已配对" : "未配对") : "配对状态未知") +
                    (Names.TryGetValue(i, out name) && !string.IsNullOrEmpty(name) ? " / " + name : "");
            });
            return Label(peripheral) + "（" + connection + "） · " + string.Join("；", slots);
        }

        internal void Validate(int channel)
        {
            if (channel < 1 || channel > Count) throw new InvalidOperationException(Label(peripheral) + " 没有 " + channel + " 档。");
            bool paired;
            if (Pairing.TryGetValue(channel, out paired) && !paired)
                throw new InvalidOperationException(Label(peripheral) + " 的 " + channel + " 档尚未配对。请先配对到目标设备。");
        }

        internal void SwitchTo(int channel)
        {
            Validate(channel);
            if (channel == Current) return;
            // The old host may lose the HID link before the new host connects. A write is not a pairing confirmation.
            transport.Write(Packet(changeHost, 1, new byte[] { (byte)(channel - 1) }));
        }

        internal byte HostControlsFeature() { return FindFeature(0x1B04, 650); }

        internal Dictionary<ushort, int> ReadHostControls(byte feature, int channelMask)
        {
            var controls = new Dictionary<ushort, int>();
            int remaining = Pairing.Count(slot => slot.Value && slot.Key != Current && (channelMask & (1 << slot.Key)) != 0);
            if (remaining == 0) return controls;
            byte count = Call(feature, 0, 500)[4];
            for (byte index = 0; index < count; index++)
            {
                var row = Call(feature, 1, 500, index);
                if (row.Length < 13 || (row[12] & 0x04) == 0) continue;
                int task = (row[6] << 8) | row[7];
                int channel = task - 0xAE + 1;
                if (channel < 1 || channel > Count || channel == Current || (channelMask & (1 << channel)) == 0) continue;
                bool paired;
                if (!Pairing.TryGetValue(channel, out paired) || !paired) continue;
                controls[(ushort)((row[4] << 8) | row[5])] = channel;
                if (controls.Values.Distinct().Count() == remaining) break;
            }
            return controls;
        }

        internal bool IsHostControlReporting(byte feature, ushort control)
        {
            var reply = Call(feature, 2, 500, (byte)(control >> 8), (byte)control);
            if (reply.Length < 10 || ((reply[4] << 8) | reply[5]) != control)
                throw new InvalidDataException("K390 未返回 Easy-Switch 按钮状态。");
            return (reply[9] & 1) != 0;
        }

        internal void SetHostControlReporting(byte feature, ushort control, bool enabled)
        {
            // Change only the button's analytics reporting bit. The keyboard still switches itself.
            Call(feature, 3, 500, (byte)(control >> 8), (byte)control, 0, 0, 0, enabled ? (byte)3 : (byte)2);
        }

        internal int WaitForHostControl(byte feature, IDictionary<ushort, int> controls, Func<bool> active)
        {
            var timer = Stopwatch.StartNew();
            long nextPing = 0;
            long lastReply = 0;
            while (active())
            {
                if (timer.ElapsedMilliseconds >= nextPing)
                {
                    if (timer.ElapsedMilliseconds - lastReply > 10000) throw new TimeoutException("K390 已离开本机。");
                    transport.Write(new byte[] { 0x11, address, 0, 0x18, 0, 0, 0x42 });
                    nextPing = timer.ElapsedMilliseconds + 3000;
                }
                byte[] frame;
                try { frame = transport.Read(400); }
                catch (TimeoutException) { continue; }
                if (frame.Length < 7 || frame[1] != address) continue;
                if (frame[2] == 0 && frame[3] == 0x18 && frame[6] == 0x42) lastReply = timer.ElapsedMilliseconds;
                int target = DecodeHostControl(frame, address, feature, controls);
                if (target != 0) return target;
            }
            return 0;
        }

        internal static int DecodeHostControl(byte[] frame, byte address, byte feature, IDictionary<ushort, int> controls)
        {
            if (frame.Length < 7 || frame[0] != 0x11 || frame[1] != address || frame[2] != feature || frame[3] != 0x20) return 0;
            int target = 0;
            for (int i = 4; i < 19 && i + 2 < frame.Length; i += 3)
            {
                int channel;
                if (!controls.TryGetValue((ushort)((frame[i] << 8) | frame[i + 1]), out channel)) continue;
                if (target != 0 && target != channel) return 0;
                target = channel;
            }
            return target;
        }

        private byte FindFeature(ushort id, int timeout)
        {
            return Call(0, 0, timeout, (byte)(id >> 8), (byte)(id & 0xFF))[4];
        }

        private byte[] Packet(byte feature, byte function, byte[] parameters)
        {
            byte[] report = new byte[20];
            report[0] = 0x11;
            report[1] = address;
            report[2] = feature;
            report[3] = (byte)((function << 4) | softwareId);
            softwareId = watcher
                ? (byte)(softwareId == 15 ? 12 : softwareId + 1)
                : (byte)(softwareId == 11 ? 9 : softwareId + 1);
            Array.Copy(parameters, 0, report, 4, parameters.Length);
            return report;
        }

        private byte[] Call(byte feature, byte function, int timeout, params byte[] parameters)
        {
            byte[] request = Packet(feature, function, parameters);
            transport.Write(request);
            Stopwatch timer = Stopwatch.StartNew();
            for (;;)
            {
                int remaining = timeout - (int)timer.ElapsedMilliseconds;
                if (remaining <= 0) throw new TimeoutException("设备没有及时响应 HID++ 请求。");
                var reply = transport.Read(remaining);
                if (reply.Length < 7 || (reply[0] != 0x10 && reply[0] != 0x11) || reply[1] != address) continue;
                if (reply[2] == feature && reply[3] == request[3]) return reply;
                if ((reply[2] == 0xFF || reply[2] == 0x8F) && reply[3] == feature && reply[4] == request[3])
                    throw new IOException("设备返回 HID++ 错误 0x" + reply[5].ToString("X2") + "。");
            }
        }

        public void Dispose() { transport.Dispose(); }
    }
}
