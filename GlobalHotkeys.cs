using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DellInputSwitcher
{
    internal sealed class GlobalHotkeys : NativeWindow, IDisposable
    {
        private const int FirstId = 0x5100;
        private const int HotkeyMessage = 0x0312;
        private const uint Modifiers = 0x4003; // Ctrl + Alt + MOD_NOREPEAT.
        private readonly bool[] registered = new bool[DisplayInput.All.Length];
        private readonly Action<int> pressed;

        internal GlobalHotkeys(Action<int> pressed)
        {
            this.pressed = pressed;
            CreateHandle(new CreateParams { Parent = new IntPtr(-3) }); // HWND_MESSAGE.
        }

        internal static string Shortcut(int index) { return "Ctrl+Alt+" + (index + 1); }
        internal bool IsRegistered(int index) { return registered[index]; }

        internal void SetEnabled(bool enabled)
        {
            for (int i = 0; i < registered.Length; i++)
            {
                int id = FirstId + i;
                if (enabled && !registered[i])
                {
                    registered[i] = RegisterHotKey(Handle, id, Modifiers, (uint)(Keys.D1 + i));
                    if (!registered[i])
                        Settings.Log("无法注册 " + Shortcut(i) + "（Windows 错误 " + Marshal.GetLastWin32Error() + "）。");
                    else
                        Settings.Log("已启用快捷键 " + Shortcut(i) + " → " + DisplayInput.All[i].Label);
                }
                else if (!enabled && registered[i])
                {
                    UnregisterHotKey(Handle, id);
                    registered[i] = false;
                }
            }
        }

        protected override void WndProc(ref Message message)
        {
            if (message.Msg == HotkeyMessage)
            {
                long index = message.WParam.ToInt64() - FirstId;
                if (index >= 0 && index < registered.Length && registered[index]) pressed((int)index);
                return;
            }
            base.WndProc(ref message);
        }

        public void Dispose()
        {
            if (Handle == IntPtr.Zero) return;
            SetEnabled(false);
            DestroyHandle();
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UnregisterHotKey(IntPtr window, int id);
    }
}
