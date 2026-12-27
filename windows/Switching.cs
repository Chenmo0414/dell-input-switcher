using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace DellInputSwitcher
{
    internal enum Trigger { Manual, VideoOnly, Preflight, Physical, Return }

    // Only a session that sent a keyboard away may react to a later return.
    internal sealed class EchoGuard
    {
        private long quietUntil;
        private bool expectingReturn;

        internal bool Allow(bool returning, long milliseconds)
        {
            return milliseconds >= quietUntil && (!returning || expectingReturn);
        }

        internal void Complete(string input, bool sentKeyboard, long milliseconds)
        {
            quietUntil = milliseconds + 4000;
            expectingReturn = input == "USB-C" && sentKeyboard;
        }
    }

    internal sealed class PartialHandoff : Exception
    {
        internal readonly bool KeyboardSent;
        internal PartialHandoff(IEnumerable<string> failures, bool keyboardSent)
            : base("画面指令已处理。请手动切换未跟随的设备：" + string.Join("、", failures))
        {
            KeyboardSent = keyboardSent;
        }
    }

    internal static class Switching
    {
        internal static string Current(Settings settings, List<string> available = null)
        {
            using (var monitor = DdcMonitor.Open(settings, available))
            {
                uint code = monitor.ReadInput();
                var known = settings.Inputs.FirstOrDefault(x => x.Code == code);
                return known == null ? "未知 (0x" + code.ToString("X2") + ")" : known.Label;
            }
        }

        internal static string Switch(Settings settings, DisplayInput input, Trigger trigger)
        {
            using (var monitor = DdcMonitor.Open(settings))
            {
                uint current = monitor.ReadInput();
                var profile = settings.Profiles[input.Key];
                LogitechDevice keyboard = null, mouse = null;
                try
                {
                    return Dispatch(settings, input, current, trigger,
                        delegate {
                            var interfaces = HidTransport.Find();
                            if (profile.Keyboard != 0)
                            {
                                keyboard = LogitechDevice.Open(Peripheral.Keyboard, interfaces);
                                keyboard.Validate(profile.Keyboard);
                                if (keyboard.Current == profile.Keyboard || (settings.Profiles["DP"].Keyboard != 0 && keyboard.Current != settings.Profiles["DP"].Keyboard))
                                    throw new InvalidOperationException("键盘当前档位与 Windows / DP 不符，请核对设置。");
                            }
                            if (profile.Mouse != 0)
                            {
                                mouse = LogitechDevice.Open(Peripheral.Mouse, interfaces);
                                mouse.Validate(profile.Mouse);
                                if (mouse.Current == profile.Mouse || (settings.Profiles["DP"].Mouse != 0 && mouse.Current != settings.Profiles["DP"].Mouse))
                                    throw new InvalidOperationException("鼠标当前档位与 Windows / DP 不符，请核对设置。");
                            }
                        },
                        () => monitor.WriteInput(input),
                        channel => keyboard.SwitchTo(channel),
                        channel => {
                            // After a physical keyboard press the display must not depend on mouse availability.
                            if (trigger == Trigger.Physical)
                            {
                                mouse = LogitechDevice.Open(Peripheral.Mouse, HidTransport.Find());
                                if (mouse.Current == profile.Mouse || (settings.Profiles["DP"].Mouse != 0 && mouse.Current != settings.Profiles["DP"].Mouse))
                                    throw new InvalidOperationException("请核对鼠标本机档位。");
                            }
                            mouse.SwitchTo(channel);
                        });
                }
                finally
                {
                    if (keyboard != null) keyboard.Dispose();
                    if (mouse != null) mouse.Dispose();
                }
            }
        }

        // This exact ordering is also exercised with injected, in-memory actions in --self-test.
        internal static string Dispatch(Settings settings, DisplayInput input, uint current, Trigger trigger,
            Action prepare, Action display, Action<int> keyboard, Action<int> mouse)
        {
            var profile = settings.Profiles[input.Key];
            bool physical = trigger == Trigger.Physical;
            bool returning = trigger == Trigger.Return;
            if (physical || returning)
            {
                if (input.Key != (physical ? "USB-C" : "DP") ||
                    (current != settings.Inputs[0].Code && current != settings.Inputs[2].Code))
                    throw new InvalidOperationException("当前来源不明确或为 HDMI，已阻止自动联动。");
            }

            // DP is local on Windows. Never try to transfer a device to the host it is already using.
            bool linked = input.Key == "USB-C" && trigger != Trigger.VideoOnly && profile.IsLinked;
            if (linked && !physical) prepare();
            if (trigger == Trigger.Preflight) return "预检通过，未切换。目标 " + input.Label;
            if (current != input.Code) display();
            if (!linked) return "已处理画面指令 " + input.Label;
            bool keyboardSent = physical;
            var failures = new List<string>();
            if (profile.Mouse != 0)
            {
                try { mouse(profile.Mouse); }
                catch (Exception) { failures.Add(LogitechDevice.Label(Peripheral.Mouse) + " " + profile.Mouse + " 档"); }
            }
            if (profile.Keyboard != 0 && !physical)
            {
                try { keyboard(profile.Keyboard); keyboardSent = true; }
                catch (Exception) { failures.Add(LogitechDevice.Label(Peripheral.Keyboard) + " " + profile.Keyboard + " 档"); }
            }
            if (failures.Count != 0) throw new PartialHandoff(failures, keyboardSent);
            return "已处理联动指令 " + input.Label;
        }

        // Keep reports local and free of monitor descriptors, HID paths, serials and paired machine names.
        internal static string Diagnose(Settings settings, List<string> available = null)
        {
            var output = new StringBuilder();
            try { output.AppendLine("当前输入：" + Current(settings, available)); }
            catch (Exception) { output.AppendLine("显示器不可达，请核对唯一显示器名称、DDC/CI 及线缆。"); }
            try
            {
                var interfaces = HidTransport.Find();
                foreach (Peripheral kind in Enum.GetValues(typeof(Peripheral)))
                {
                    try
                    {
                        using (var device = LogitechDevice.Open(kind, interfaces)) output.AppendLine(device.Describe());
                    }
                    catch (Exception) { output.AppendLine(LogitechDevice.Label(kind) + " 无响应，请核对连接及 HID++ 支持。"); }
                }
            }
            catch (Exception) { output.AppendLine("无法查询键鼠，请检查连接。"); }
            return output.ToString();
        }
    }
}
