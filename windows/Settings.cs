using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace DellInputSwitcher
{
    internal sealed class Profile
    {
        internal readonly int Mouse, Keyboard;
        internal bool IsLinked { get { return Mouse != 0 || Keyboard != 0; } }
        internal Profile(int mouse, int keyboard)
        {
            if (mouse < 0 || mouse > 3 || keyboard < 0 || keyboard > 3)
                throw new ArgumentOutOfRangeException("档位必须在 0 至 3 之间。");
            Mouse = mouse;
            Keyboard = keyboard;
        }
    }

    internal sealed class Settings
    {
        // Keep the original per-user path. Resolving a path is never needed for the self-test.
        internal static string DirectoryPath { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DellInputSwitcher"); } }
        internal static string LogPath { get { return Path.Combine(DirectoryPath, "switch.log"); } }
        private static string SettingsPath { get { return Path.Combine(DirectoryPath, "profiles.xml"); } }
        private static readonly object LogLock = new object();
        internal bool HotkeysEnabled = true;
        internal bool EasySwitchEnabled;
        internal string Monitor = "";
        internal readonly DisplayInput[] Inputs = DisplayInput.All.ToArray();
        internal readonly Dictionary<string, Profile> Profiles = new Dictionary<string, Profile> {
            { "DP", new Profile(1, 1) }, { "HDMI", new Profile(0, 0) }, { "USB-C", new Profile(3, 3) }
        };

        internal static Settings Load()
        {
            try { return ReadFile(SettingsPath); }
            catch (FileNotFoundException) { return new Settings(); }
            catch (DirectoryNotFoundException) { return new Settings(); }
        }

        internal static Settings ReadFile(string path)
        {
            using (var stream = File.OpenRead(path))
            {
                if (stream.Length > 65536) throw Invalid();
                using (var text = new StreamReader(stream, new UTF8Encoding(false, true), false))
                    return Parse(text.ReadToEnd().TrimStart('\uFEFF'));
            }
        }

        private static InvalidDataException Invalid()
        {
            return new InvalidDataException("profiles.xml 配置无效，请核对输入名称、代码和键鼠档位。");
        }

        private static bool Flag(XElement element, string name, bool fallback)
        {
            var value = (string)element.Attribute(name);
            if (value == null) return fallback;
            if (value != "true" && value != "false") throw Invalid();
            return value == "true";
        }

        internal static uint Number(string value)
        {
            uint result;
            if (string.IsNullOrEmpty(value) || value.Any(c => c < '0' || c > '9') ||
                !uint.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out result) || result > 255)
                throw Invalid();
            return result;
        }

        private static bool Allowed(XElement e, params string[] names)
        {
            return e.Attributes().All(a => a.Name.Namespace == XNamespace.None && names.Contains(a.Name.LocalName));
        }

        internal static Settings Parse(string xml)
        {
            var policy = new XmlReaderSettings {
                DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 65536
            };
            XElement root;
            using (var input = new StringReader(xml))
            using (var reader = XmlReader.Create(input, policy)) root = XDocument.Load(reader).Root;
            if (root == null || root.Name != "profiles" ||
                !Allowed(root, "version", "monitor", "hotkeys", "easySwitch") ||
                ((string)root.Attribute("version") ?? "1") != "1" ||
                root.Elements().Count() != DisplayInput.All.Length ||
                root.Elements().Any(e => e.Name != "input" || e.HasElements || !Allowed(e, "name", "mouse", "keyboard", "code")) ||
                !string.IsNullOrWhiteSpace(root.Value)) throw Invalid();
            var settings = new Settings {
                Monitor = ((string)root.Attribute("monitor") ?? "").Trim(),
                HotkeysEnabled = Flag(root, "hotkeys", true),
                EasySwitchEnabled = Flag(root, "easySwitch", false)
            };
            for (int i = 0; i < settings.Inputs.Length; i++)
            {
                var input = DisplayInput.All[i];
                var rows = root.Elements("input").Where(x => (string)x.Attribute("name") == input.Key).ToArray();
                if (rows.Length != 1) throw Invalid();
                var row = rows[0];
                uint code = row.Attribute("code") == null ? input.Code : Number((string)row.Attribute("code"));
                settings.Inputs[i] = new DisplayInput(input.Key, input.Label, code);
                settings.Profiles[input.Key] = new Profile((int)Number((string)row.Attribute("mouse")), (int)Number((string)row.Attribute("keyboard")));
            }
            settings.Validate();
            return settings;
        }

        internal void Validate()
        {
            if (Monitor.Length > 128 || Monitor.Any(char.IsControl) || Inputs.Any(x => x.Code < 1 || x.Code > 255) ||
                Inputs.Select(x => x.Code).Distinct().Count() != Inputs.Length) throw Invalid();
            if (Profiles["HDMI"].IsLinked) throw new InvalidDataException("HDMI 仅切换画面。");
            if (Profiles.Values.Where(p => p.Mouse != 0).GroupBy(p => p.Mouse).Any(g => g.Count() > 1) ||
                Profiles.Values.Where(p => p.Keyboard != 0).GroupBy(p => p.Keyboard).Any(g => g.Count() > 1))
                throw new InvalidDataException("同一设备的非零档位不能重复使用。");
        }

        internal string ToXml()
        {
            Validate();
            return new XElement("profiles", new XAttribute("version", "1"), new XAttribute("monitor", Monitor),
                new XAttribute("hotkeys", HotkeysEnabled), new XAttribute("easySwitch", EasySwitchEnabled),
                Inputs.Select(input => {
                    var p = Profiles[input.Key];
                    return new XElement("input", new XAttribute("name", input.Key), new XAttribute("code", input.Code),
                        new XAttribute("mouse", p.Mouse), new XAttribute("keyboard", p.Keyboard));
                })).ToString() + Environment.NewLine;
        }

        internal void Save()
        {
            string xml = ToXml();
            Directory.CreateDirectory(DirectoryPath);
            var temp = Path.Combine(DirectoryPath, Path.GetRandomFileName());
            try
            {
                File.WriteAllText(temp, xml, new UTF8Encoding(false));
                if (File.Exists(SettingsPath)) File.Replace(temp, SettingsPath, SettingsPath + ".bak");
                else File.Move(temp, SettingsPath);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        internal DisplayInput InputForKeyboardChannel(int channel)
        {
            if (channel < 1 || channel > 3) return null;
            var matches = Inputs.Where(input => Profiles[input.Key].Keyboard == channel).ToArray();
            return matches.Length == 1 ? matches[0] : null;
        }

        internal static void Log(string message)
        {
            lock (LogLock)
            {
                try
                {
                    Directory.CreateDirectory(DirectoryPath);
                    if (File.Exists(LogPath) && new FileInfo(LogPath).Length > 256 * 1024)
                    {
                        var previous = LogPath + ".1";
                        if (File.Exists(previous)) File.Delete(previous);
                        File.Move(LogPath, previous);
                    }
                    File.AppendAllText(LogPath, DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture)
                        + " " + message + Environment.NewLine, new UTF8Encoding(false));
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }
}
