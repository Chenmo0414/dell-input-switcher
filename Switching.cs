using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Linq;

namespace DellInputSwitcher
{
    internal sealed class Profile
    {
        internal readonly int Mouse, Keyboard;
        internal bool IsLinked { get { return Mouse != 0 || Keyboard != 0; } }
        internal Profile(int mouse, int keyboard)
        {
            if (mouse < 0 || mouse > 3 || keyboard < 0 || keyboard > 3) throw new ArgumentOutOfRangeException("档位必须在 1 至 3 之间。");
            Mouse = mouse;
            Keyboard = keyboard;
        }
    }

    internal sealed class Settings
    {
        internal static readonly string DirectoryPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DellInputSwitcher");
        internal static readonly string LogPath = Path.Combine(DirectoryPath, "switch.log");
        private static readonly string SettingsPath = Path.Combine(DirectoryPath, "profiles.xml");
        internal bool HotkeysEnabled = true;
        internal bool EasySwitchEnabled;
        internal readonly Dictionary<string, Profile> Profiles = new Dictionary<string, Profile> {
            { "DP", new Profile(1, 1) }, { "HDMI", new Profile(0, 0) }, { "USB-C", new Profile(3, 3) }
        };

        internal static Settings Load()
        {
            var settings = new Settings();
            if (!File.Exists(SettingsPath)) return settings;
            var root = XElement.Load(SettingsPath);
            if (root.Name != "profiles") throw new InvalidDataException("档位配置文件格式不正确。");
            settings.HotkeysEnabled = (bool?)root.Attribute("hotkeys") ?? true;
            settings.EasySwitchEnabled = (bool?)root.Attribute("easySwitch") ?? false;
            foreach (var input in DisplayInput.All)
            {
                var row = root.Elements("input").Single(x => (string)x.Attribute("name") == input.Key);
                settings.Profiles[input.Key] = new Profile((int)row.Attribute("mouse"), (int)row.Attribute("keyboard"));
            }
            return settings;
        }

        internal void Save()
        {
            Directory.CreateDirectory(DirectoryPath);
            var temp = SettingsPath + ".new";
            var root = new XElement("profiles", new XAttribute("hotkeys", HotkeysEnabled), new XAttribute("easySwitch", EasySwitchEnabled), DisplayInput.All.Select(input => {
                var p = Profiles[input.Key];
                return new XElement("input", new XAttribute("name", input.Key), new XAttribute("mouse", p.Mouse), new XAttribute("keyboard", p.Keyboard));
            }));
            File.WriteAllText(temp, root.ToString() + Environment.NewLine, new UTF8Encoding(false));
            if (File.Exists(SettingsPath)) File.Replace(temp, SettingsPath, null);
            else File.Move(temp, SettingsPath);
        }

        internal DisplayInput InputForKeyboardChannel(int channel)
        {
            var matches = DisplayInput.All.Where(input => Profiles[input.Key].Keyboard == channel).ToArray();
            return matches.Length == 1 ? matches[0] : null;
        }

        internal static void Log(string message)
        {
            try
            {
                Directory.CreateDirectory(DirectoryPath);
                if (File.Exists(LogPath) && new FileInfo(LogPath).Length > 256 * 1024) File.WriteAllText(LogPath, "", new UTF8Encoding(false));
                File.AppendAllText(LogPath, DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss zzz") + " " + message + Environment.NewLine, new UTF8Encoding(false));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    internal static class Switching
    {
        internal static string Current()
        {
            using (var monitor = DellMonitor.Open())
            {
                uint code = monitor.ReadInput();
                var known = DisplayInput.All.FirstOrDefault(x => x.Code == code);
                return known == null ? "未知 (0x" + code.ToString("X2") + ")" : known.Label;
            }
        }

        internal static string Switch(DisplayInput input, Profile profile, bool checkOnly)
        {
            using (var monitor = DellMonitor.Open())
            {
                uint current = monitor.ReadInput();
                var interfaces = profile.IsLinked ? HidTransport.Find() : new List<HidInterface>();
                Action<string> trace = delegate { };
                using (var keyboard = profile.Keyboard == 0 ? null : LogitechDevice.Open(Peripheral.Keyboard, interfaces, trace, false))
                using (var mouse = profile.Mouse == 0 ? null : LogitechDevice.Open(Peripheral.Mouse, interfaces, trace, false))
                {
                    if (keyboard != null) keyboard.Validate(profile.Keyboard);
                    if (mouse != null) mouse.Validate(profile.Mouse);
                    if (checkOnly)
                    {
                        return "预检通过，未发送切换命令。\n显示器：" + monitor.Name + "，当前 0x" + current.ToString("X2") + "，目标 " + input.Label + " (0x" + input.Code.ToString("X2") + ")" +
                            (mouse == null ? "" : "\n鼠标目标 " + profile.Mouse + " 档 · " + mouse.Describe()) +
                            (keyboard == null ? "" : "\n键盘目标 " + profile.Keyboard + " 档 · " + keyboard.Describe());
                    }

                    // Complete all checks before switching. A failure here leaves both peripherals on this host.
                    if (current != input.Code) monitor.WriteInput(input);
                    var failures = new List<string>();
                    TrySwitch(keyboard, profile.Keyboard, Peripheral.Keyboard, failures);
                    TrySwitch(mouse, profile.Mouse, Peripheral.Mouse, failures);
                    if (failures.Count > 0)
                        throw new InvalidOperationException("画面目标为 " + input.Label + "；部分鼠键切换命令未能发出：" + string.Join("；", failures));
                    return "画面目标：" + input.Label +
                        (keyboard == null ? "" : "；键盘 " + profile.Keyboard + " 档") +
                        (mouse == null ? "" : "；鼠标 " + profile.Mouse + " 档") + "（已发出所需命令）";
                }
            }
        }

        private static void TrySwitch(LogitechDevice device, int channel, Peripheral kind, List<string> failures)
        {
            if (device == null) return;
            try { device.SwitchTo(channel); }
            catch (Exception ex) { failures.Add(LogitechDevice.Label(kind) + "：" + ex.Message); }
        }

        internal static string Diagnose(bool verbose)
        {
            var output = new StringBuilder();
            try
            {
                using (var monitor = DellMonitor.Open())
                {
                    uint current = monitor.ReadInput();
                    var source = DisplayInput.All.FirstOrDefault(x => x.Code == current);
                    output.AppendLine(monitor.Name + " · 当前输入：" + (source == null ? "未知" : source.Label) + " (0x" + current.ToString("X2") + ")");
                    if (verbose)
                    {
                        try { output.AppendLine(monitor.Capabilities()); }
                        catch (Exception ex) { output.AppendLine(ex.Message); }
                    }
                }
            }
            catch (Exception ex) { output.AppendLine(ex.Message); }

            try
            {
                var interfaces = HidTransport.Find();
                foreach (Peripheral kind in Enum.GetValues(typeof(Peripheral)))
                {
                    try
                    {
                        using (var device = LogitechDevice.Open(kind, interfaces, text => { if (verbose) output.AppendLine(text); }, true))
                            output.AppendLine(device.Describe());
                    }
                    catch (Exception ex) { output.AppendLine(ex.Message); }
                }
            }
            catch (Exception ex) { output.AppendLine("无法查询鼠键：" + ex.Message); }
            return output.ToString();
        }
    }
}
