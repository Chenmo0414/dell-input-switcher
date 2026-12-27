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

[assembly: System.Reflection.AssemblyTitle("Input Tandem · 屏幕联动")]
[assembly: System.Reflection.AssemblyProduct("Input Tandem")]
[assembly: System.Reflection.AssemblyVersion("2.0.0.0")]
[assembly: System.Reflection.AssemblyFileVersion("2.0.0.13")]
[assembly: System.Reflection.AssemblyInformationalVersion("2.0.0-preview.13")]

namespace DellInputSwitcher
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            if (args.Length == 1 && args[0] == "--self-test")
            {
                try { OfflineTests.Run(); return 0; }
                catch (Exception) { return 1; }
            }
            if (args.Length == 2 && args[0] == "--validate-config")
            {
                try { Settings.ReadFile(args[1]); return 0; }
                catch (Exception) { return 1; }
            }
            if (args.Length == 1 && args[0] == "--quit") return InstanceSignals.RequestExit();
            bool showSettings = args.Length == 1 && args[0] == "--settings";
            bool startup = args.Length == 1 && args[0] == "--startup";
            if (args.Length > 0 && !showSettings && !startup) return DiagnosticsCommand(args);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            bool isFirst;
            using (var instance = new Mutex(true, InstanceSignals.MutexName, out isFirst))
            {
                if (!isFirst) return startup ? 0 : (InstanceSignals.ShowSettings() ? 0 : 1);
                try
                {
                    using (var context = new TrayContext(showSettings)) Application.Run(context);
                }
                catch (Exception ex)
                {
                    Settings.Log("startup.failed");
                    if (!startup) MessageBox.Show(ex.Message, "Input Tandem · 屏幕联动", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return 1;
                }
                finally { instance.ReleaseMutex(); }
            }
            return 0;
        }

        private static int DiagnosticsCommand(string[] args)
        {
            bool diagnose = args.Length == 2 && args[0] == "--diagnose";
            bool check = args.Length == 3 && args[0] == "--check";
            if (!diagnose && !check) return 2;
            int result = 0;
            string report, path = args[args.Length - 1];
            try
            {
                var settings = Settings.Load();
                if (diagnose) report = Switching.Diagnose(settings);
                else
                {
                    var input = settings.Inputs.Single(x => string.Equals(x.Key, args[1], StringComparison.OrdinalIgnoreCase));
                    report = Switching.Switch(settings, input, Trigger.Preflight);
                }
            }
            catch (Exception)
            {
                report = "检查未通过。请核对 profiles.xml、DDC/CI、设备连接与目标档位。";
                result = 1;
            }
            try { File.WriteAllText(path, report + Environment.NewLine, new UTF8Encoding(false)); }
            catch { return 3; }
            return result;
        }
    }

    internal sealed class TrayContext : ApplicationContext
    {
        private const string Title = "Input Tandem · 屏幕联动";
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
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private EchoGuard echo = new EchoGuard();
        private Task refreshTask = Task.FromResult(0);

        internal TrayContext(bool showSettings)
        {
            try { settings = Settings.Load(); }
            catch (Exception)
            {
                settings = new Settings();
                invalidConfig = true;
                Settings.Log("config.invalid");
            }
            icon = LoadIcon("Tray", new Size(64, 64));
            trayIcon = LoadIcon("Status", SystemInformation.SmallIconSize);
            menu = new TrayMenu(icon);
            for (int i = 0; i < DisplayInput.All.Length; i++)
            {
                int index = i;
                menu.Sources[i].Click += async delegate { await SwitchAsync(settings.Inputs[index], Trigger.Manual); };
                menu.VideoSources[i].Click += async delegate { await SwitchAsync(settings.Inputs[index], Trigger.VideoOnly); };
            }
            menu.Edit.Click += delegate { OpenSettings(); };
            menu.Log.Click += delegate { OpenLog(); };
            menu.Exit.Click += delegate { ExitThread(); };
            menu.Opening += delegate
            {
                if (!invalidConfig && !busy && !editing && DateTime.UtcNow.Ticks - lastReadTicks > TimeSpan.FromSeconds(2).Ticks)
                    refreshTask = RefreshAsync();
            };
            tray = new NotifyIcon { Icon = trayIcon, Text = Title, ContextMenuStrip = menu, Visible = true };
            tray.MouseUp += delegate(object sender, MouseEventArgs e)
            {
                if (e.Button != MouseButtons.Left) return;
                menu.Show(Cursor.Position, ToolStripDropDownDirection.AboveLeft);
                SetForegroundWindow(menu.Handle);
            };
            hotkeys = new GlobalHotkeys(HotkeyPressed);
            var uiContext = SynchronizationContext.Current as WindowsFormsSynchronizationContext ?? new WindowsFormsSynchronizationContext();
            easySwitch = new EasySwitchWatcher((channel, returning) => uiContext.Post(value => EasySwitchPressed(channel, returning), null));
            signals = new InstanceSignals(uiContext, OpenSettings, RequestExit);
            Microsoft.Win32.SystemEvents.PowerModeChanged += PowerModeChanged;
            exitTimer.Tick += delegate { RequestExit(); };
            ApplyTriggers();
            SetActions();
            Settings.Log("托盘已启动。");
            if (showSettings) uiContext.Post(delegate { OpenSettings(); }, null);
        }

        // Don't treat post-suspend enumeration as an intentional return.
        private void PowerModeChanged(object sender, Microsoft.Win32.PowerModeChangedEventArgs args)
        {
            if (args.Mode == Microsoft.Win32.PowerModes.Suspend || args.Mode == Microsoft.Win32.PowerModes.Resume)
                Interlocked.Exchange(ref echo, new EchoGuard());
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
            var input = settings.Inputs[index];
            menu.Close();
            Settings.Log("快捷键 " + GlobalHotkeys.Shortcut(index) + " → " + input.Label);
            await SwitchAsync(input, Trigger.Manual);
        }

        private async void EasySwitchPressed(int channel, bool returning)
        {
            await refreshTask;
            if (closed || busy || editing || invalidConfig || !settings.EasySwitchEnabled ||
                !echo.Allow(returning, clock.ElapsedMilliseconds)) return;
            var input = settings.InputForKeyboardChannel(channel);
            if (input == null || input.Key != (returning ? "DP" : "USB-C")) return;
            menu.Close();
            await SwitchAsync(input, returning ? Trigger.Return : Trigger.Physical);
        }

        private void ApplyTriggers()
        {
            hotkeys.SetEnabled(settings.HotkeysEnabled && !invalidConfig);
            echo = new EchoGuard();
            bool enabled = settings.EasySwitchEnabled && !invalidConfig;
            easySwitch.SetDestinations(enabled ? settings.Profiles["DP"].Keyboard : 0,
                                       enabled ? settings.Profiles["USB-C"].Keyboard : 0);
        }

        private async Task RefreshAsync()
        {
            busy = true;
            SetActions();
            try
            {
                current = await Task.Run(() => Switching.Current(settings));
                menu.SetStatus("当前输入：" + current);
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
                var input = settings.Inputs[i];
                var profile = settings.Profiles[input.Key];
                var item = menu.Sources[i];
                item.Enabled = !busy && !editing && !invalidConfig;
                var description = input.Key == "DP" ? "Windows 本机 · 仅画面" : !profile.IsLinked ? "仅画面" : string.Join("  ·  ", new[]
                {
                    profile.Mouse == 0 ? null : "鼠标 " + profile.Mouse + " 档",
                    profile.Keyboard == 0 ? null : "键盘 " + profile.Keyboard + " 档"
                }.Where(x => x != null));
                item.SetSource(description, input.Label == current, hotkeys.IsRegistered(i) ? GlobalHotkeys.Shortcut(i) : "");
            }
            menu.VideoOnly.Enabled = !busy && !editing && !invalidConfig;
            menu.Edit.Enabled = !busy && !editing;
            menu.Exit.Enabled = !busy && !editing;
            if (invalidConfig) menu.SetStatus("配置无效，切换已暂停，请检查设置");
        }

        private async Task SwitchAsync(DisplayInput input, Trigger trigger)
        {
            if (busy || editing || invalidConfig || closed) return;
            busy = true;
            var activeGuard = echo;
            menu.SetStatus("正在切换到 " + input.Label + "…");
            SetActions();
            try
            {
                var result = await Task.Run(() => Switching.Switch(settings, input, trigger));
                bool keyboardSent = trigger == Trigger.Physical ||
                    (trigger == Trigger.Manual && settings.Profiles[input.Key].Keyboard != 0);
                activeGuard.Complete(input.Key, keyboardSent, clock.ElapsedMilliseconds);
                Settings.Log(trigger + " processed " + input.Key);
                menu.SetStatus(result);
            }
            catch (PartialHandoff ex)
            {
                activeGuard.Complete(input.Key, ex.KeyboardSent, clock.ElapsedMilliseconds);
                Settings.Log(trigger + " partial " + input.Key + " " + ex.Message);
                menu.SetStatus("联动未完成，请手动补切键鼠", ex.Message);
                tray.ShowBalloonTip(5000, Title, ex.Message, ToolTipIcon.Warning);
            }
            catch (Exception ex)
            {
                Settings.Log(trigger + " failed " + input.Key);
                menu.SetStatus("未完成，请检查设备或使用显示器按键", ex.Message);
                tray.ShowBalloonTip(5000, Title, ex.Message, ToolTipIcon.Warning);
            }
            finally
            {
                current = null;
                lastReadTicks = 0;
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
                using (var form = new ProfileDialog(settings, invalidConfig))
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

        internal static Icon LoadIcon(string name, Size size)
        {
            using (var resource = typeof(TrayContext).Assembly.GetManifestResourceStream("DellInputSwitcher." + name + ".ico"))
                return new Icon(resource, size);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !closed)
            {
                closed = true;
                Microsoft.Win32.SystemEvents.PowerModeChanged -= PowerModeChanged;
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
