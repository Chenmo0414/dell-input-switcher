using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyTitle("Dell 输入切换")]
[assembly: System.Reflection.AssemblyProduct("Dell Input Switcher")]
[assembly: System.Reflection.AssemblyVersion("1.1.0.0")]
[assembly: System.Reflection.AssemblyFileVersion("1.1.0.0")]

namespace DellInputSwitcher
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            if (args.Length == 1 && args[0] == "--quit") return InstanceSignals.RequestExit();
            bool showSettings = args.Length == 1 && args[0] == "--settings";
            if (args.Length > 0 && !showSettings) return DiagnosticsCommand(args);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            bool isFirst;
            using (var instance = new Mutex(true, InstanceSignals.MutexName, out isFirst))
            {
                if (!isFirst) return InstanceSignals.ShowSettings() ? 0 : 1;
                try
                {
                    using (var context = new TrayContext(showSettings)) Application.Run(context);
                }
                catch (Exception ex)
                {
                    Settings.Log(ex.ToString());
                    MessageBox.Show(ex.Message, "Dell 输入切换", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return 1;
                }
                finally { instance.ReleaseMutex(); }
            }
            return 0;
        }

        private static int DiagnosticsCommand(string[] args)
        {
            int result = 0;
            string report, path;
            if (args.Length == 2 && args[0] == "--diagnose")
            {
                report = Switching.Diagnose(true);
                path = args[1];
            }
            else if (args.Length == 3 && args[0] == "--check")
            {
                path = args[2];
                try
                {
                    var input = DisplayInput.All.Single(x => string.Equals(x.Key, args[1], StringComparison.OrdinalIgnoreCase));
                    report = Switching.Switch(input, Settings.Load().Profiles[input.Key], true);
                }
                catch (Exception ex) { report = "预检未通过：" + ex.Message; result = 1; }
            }
            else return 2;
            try { File.WriteAllText(path, report + Environment.NewLine, new UTF8Encoding(false)); }
            catch { return 3; }
            return result;
        }
    }

    internal sealed class TrayContext : ApplicationContext
    {
        private const string Title = "Dell 输入切换";
        private readonly TrayMenu menu;
        private readonly NotifyIcon tray;
        private readonly Icon icon, trayIcon;
        private readonly GlobalHotkeys hotkeys;
        private readonly EasySwitchWatcher easySwitch;
        private readonly InstanceSignals signals;
        private readonly System.Windows.Forms.Timer exitTimer = new System.Windows.Forms.Timer { Interval = 200 };
        private ProfileDialog settingsDialog;
        private bool settingsRequested;
        private Settings settings;
        private string current;
        private bool busy, editing, invalidConfig, closed;
        private long lastReadTicks;
        private DateTime ignoreEasySwitchUntil;
        private Task refreshTask = Task.FromResult(0);

        internal TrayContext(bool showSettings)
        {
            try { settings = Settings.Load(); }
            catch (Exception ex)
            {
                settings = new Settings();
                invalidConfig = true;
                Settings.Log("配置读取失败：" + ex.Message);
            }
            icon = LoadIcon(new Size(64, 64));
            trayIcon = LoadIcon(SystemInformation.SmallIconSize);
            menu = new TrayMenu(icon);
            for (int i = 0; i < DisplayInput.All.Length; i++)
            {
                var input = DisplayInput.All[i];
                menu.Sources[i].Click += async delegate { await SwitchAsync(input, false); };
                menu.VideoSources[i].Click += async delegate { await SwitchAsync(input, true); };
            }
            menu.Edit.Click += delegate { OpenSettings(); };
            menu.Log.Click += delegate { OpenLog(); };
            menu.Exit.Click += delegate { ExitThread(); };
            menu.Opening += delegate
            {
                if (!busy && !editing && DateTime.UtcNow.Ticks - lastReadTicks > TimeSpan.FromSeconds(2).Ticks)
                    refreshTask = RefreshAsync();
            };
            tray = new NotifyIcon { Icon = trayIcon, Text = Title + " · U2720Q / U2720QM", ContextMenuStrip = menu, Visible = true };
            tray.MouseUp += delegate(object sender, MouseEventArgs e)
            {
                if (e.Button != MouseButtons.Left) return;
                menu.Show(Cursor.Position, ToolStripDropDownDirection.AboveLeft);
                SetForegroundWindow(menu.Handle);
            };
            hotkeys = new GlobalHotkeys(HotkeyPressed);
            var uiContext = SynchronizationContext.Current as WindowsFormsSynchronizationContext ?? new WindowsFormsSynchronizationContext();
            easySwitch = new EasySwitchWatcher(channel => uiContext.Post(value => EasySwitchPressed((int)value), channel));
            signals = new InstanceSignals(uiContext, OpenSettings, RequestExit);
            exitTimer.Tick += delegate { RequestExit(); };
            ApplyTriggers();
            SetActions();
            Settings.Log("托盘已启动。");
            if (showSettings) uiContext.Post(delegate { OpenSettings(); }, null);
        }

        private void RequestExit()
        {
            if (closed) return;
            if (busy)
            {
                exitTimer.Start();
                return;
            }
            exitTimer.Stop();
            if (settingsDialog != null) settingsDialog.Close();
            ExitThread();
        }

        private async void HotkeyPressed(int index)
        {
            await refreshTask;
            if (closed || busy || editing || invalidConfig || !hotkeys.IsRegistered(index)) return;
            var input = DisplayInput.All[index];
            menu.Close();
            Settings.Log("快捷键 " + GlobalHotkeys.Shortcut(index) + " → " + input.Label);
            await SwitchAsync(input, false);
        }

        private async void EasySwitchPressed(int channel)
        {
            await refreshTask;
            if (closed || busy || editing || invalidConfig || !settings.EasySwitchEnabled || DateTime.UtcNow < ignoreEasySwitchUntil) return;
            var input = settings.InputForKeyboardChannel(channel);
            if (input == null) return;
            Settings.Log("K390 Easy-Switch " + channel + " 档 → " + input.Label);
            menu.Close();
            await SwitchAsync(input, false, true);
        }

        private void ApplyTriggers()
        {
            hotkeys.SetEnabled(settings.HotkeysEnabled && !invalidConfig);
            int mask = 0;
            if (settings.EasySwitchEnabled && !invalidConfig)
            {
                for (int channel = 1; channel <= 3; channel++)
                    if (settings.InputForKeyboardChannel(channel) != null) mask |= 1 << channel;
            }
            easySwitch.SetDestinations(mask);
        }

        private async Task RefreshAsync()
        {
            busy = true;
            SetActions();
            try
            {
                current = await Task.Run(() => Switching.Current());
                menu.SetStatus(current.StartsWith("未知", StringComparison.Ordinal) ? "当前输入：" + current : "U2720Q / U2720QM");
            }
            catch (Exception ex)
            {
                current = null;
                menu.SetStatus("未能读取显示器输入", ex.Message);
            }
            finally
            {
                lastReadTicks = DateTime.UtcNow.Ticks;
                busy = false;
                SetActions();
                if (settingsRequested) OpenSettings();
            }
        }

        private void SetActions()
        {
            for (int i = 0; i < menu.Sources.Length; i++)
            {
                var input = DisplayInput.All[i];
                var profile = settings.Profiles[input.Key];
                var item = menu.Sources[i];
                item.Enabled = !busy && !editing && !invalidConfig;
                var description = !profile.IsLinked ? "仅画面" : string.Join("  ·  ", new[]
                {
                    profile.Mouse == 0 ? null : "鼠标 " + profile.Mouse + " 档",
                    profile.Keyboard == 0 ? null : "键盘 " + profile.Keyboard + " 档"
                }.Where(x => x != null));
                item.SetSource(description, input.Label == current, hotkeys.IsRegistered(i) ? GlobalHotkeys.Shortcut(i) : "");
            }
            menu.VideoOnly.Enabled = !busy && !editing;
            menu.Edit.Enabled = !busy && !editing;
            menu.Exit.Enabled = !busy && !editing;
            if (invalidConfig) menu.SetStatus("档位配置有误，请重新保存");
        }

        private async Task SwitchAsync(DisplayInput input, bool screenOnly, bool keyboardAlreadySwitching = false)
        {
            if (busy || editing || (!screenOnly && invalidConfig)) return;
            busy = true;
            menu.SetStatus("正在切换到 " + input.Label + "…");
            SetActions();
            try
            {
                var profile = screenOnly ? new Profile(0, 0) : settings.Profiles[input.Key];
                if (keyboardAlreadySwitching) profile = new Profile(profile.Mouse, 0);
                var result = await Task.Run(() => Switching.Switch(input, profile, false));
                Settings.Log(result);
                menu.SetStatus("已发送切换：" + input.Label);
            }
            catch (Exception ex)
            {
                Settings.Log("切换至 " + input.Label + "：" + ex.Message);
                menu.SetStatus("切换有误，详情见日志", ex.Message);
                tray.ShowBalloonTip(5000, "Dell 输入切换", ex.Message, ToolTipIcon.Warning);
            }
            finally
            {
                current = null; // Reread rather than claiming the target display is active.
                lastReadTicks = 0;
                if (!screenOnly && !keyboardAlreadySwitching) ignoreEasySwitchUntil = DateTime.UtcNow.AddSeconds(1);
                busy = false;
                SetActions();
                if (settingsRequested) OpenSettings();
            }
        }

        private void OpenSettings()
        {
            if (closed) return;
            if (settingsDialog != null)
            {
                if (settingsDialog.WindowState == FormWindowState.Minimized) settingsDialog.WindowState = FormWindowState.Normal;
                settingsDialog.Activate();
                return;
            }
            if (busy)
            {
                settingsRequested = true;
                return;
            }
            if (editing) return;
            settingsRequested = false;
            editing = true;
            SetActions();
            try
            {
                using (var form = new ProfileDialog(settings))
                {
                    settingsDialog = form;
                    form.Icon = icon;
                    if (form.ShowDialog() == DialogResult.OK)
                    {
                        settings = form.Result;
                        invalidConfig = false;
                        ApplyTriggers();
                    }
                }
            }
            finally
            {
                settingsDialog = null;
                editing = false;
                lastReadTicks = 0;
                if (!closed) SetActions();
            }
        }

        private void OpenLog()
        {
            try { Process.Start(new ProcessStartInfo(Settings.LogPath) { UseShellExecute = true }); }
            catch (Exception ex) { tray.ShowBalloonTip(5000, Title, ex.Message, ToolTipIcon.Warning); }
        }

        private static Icon LoadIcon(Size size)
        {
            using (var resource = typeof(TrayContext).Assembly.GetManifestResourceStream("DellInputSwitcher.Tray.ico"))
                return new Icon(resource, size);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !closed)
            {
                closed = true;
                signals.Dispose();
                exitTimer.Dispose();
                easySwitch.Dispose();
                hotkeys.Dispose();
                tray.Visible = false;
                tray.Dispose();
                menu.Dispose();
                trayIcon.Dispose();
                icon.Dispose();
            }
            base.Dispose(disposing);
        }

        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);
    }
}
