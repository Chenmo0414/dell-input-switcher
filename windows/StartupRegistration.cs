using System;
using System.Windows.Forms;
using Microsoft.Win32;

namespace DellInputSwitcher
{
    internal static class StartupRegistration
    {
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string ValueName = "DellInputSwitcher";

        internal static bool IsEnabled()
        {
            using (var key = Registry.CurrentUser.OpenSubKey(RunKey))
            {
                var command = key == null ? null : key.GetValue(ValueName) as string;
                var legacy = "\"" + Application.ExecutablePath + "\"";
                return System.IO.File.Exists(Application.ExecutablePath) &&
                    (string.Equals(command, legacy, StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(command, legacy + " --startup", StringComparison.OrdinalIgnoreCase));
            }
        }

        internal static void SetEnabled(bool enabled)
        {
            using (var key = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (enabled)
                    key.SetValue(ValueName, "\"" + Application.ExecutablePath + "\" --startup", RegistryValueKind.String);
                else
                    key.DeleteValue(ValueName, false);
            }
        }
    }
}
