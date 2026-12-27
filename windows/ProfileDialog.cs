using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DellInputSwitcher
{
    internal sealed class ProfileDialog : Form
    {
        private readonly ComboBox[,] channels = new ComboBox[DisplayInput.All.Length, 2];
        private readonly ComboBox monitor = new ComboBox { Dock = DockStyle.Fill, MaxLength = 128, DropDownStyle = ComboBoxStyle.DropDown, AccessibleName = "目标显示器名称" };
        private readonly TextBox[] codes = new TextBox[DisplayInput.All.Length];
        private readonly bool invalid;
        private readonly TextBox report = new TextBox();
        private readonly Button refresh = new Button { Text = "重新检测", AutoSize = true };
        private readonly CheckBox hotkeys = new CheckBox { Text = "启用全局快捷键（Ctrl+Alt+1 / 2 / 3）", AutoSize = true };
        private readonly CheckBox easySwitch = new CheckBox { Text = "用 K390 的 Easy-Switch 键联动画面和鼠标", AutoSize = true };
        private readonly CheckBox startup = new CheckBox { Text = "登录 Windows 后自动启动", AutoSize = true };
        internal Settings Result { get; private set; }

        internal ProfileDialog(Settings settings, bool invalidConfig)
        {
            invalid = invalidConfig;
            Text = "Input Tandem · 屏幕联动 · 设置与设备检查";
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(685, 545);
            MinimumSize = new Size(620, 490);
            MaximizeBox = false;
            MinimizeBox = false;

            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(16), ColumnCount = 1, RowCount = 9 };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            for (int i = 0; i < 7; i++) layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Controls.Add(layout);
            layout.Controls.Add(LabelFor("选择或输入显示器精确名称，留空匹配 U2720Q / QM。请核对十进制 DDC 输入代码。"), 0, 0);
            monitor.Text = settings.Monitor;
            layout.Controls.Add(monitor, 0, 1);

            var grid = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 4, RowCount = 4, Margin = new Padding(0, 7, 0, 8) };
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 24));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 32));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 32));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 12));
            grid.Controls.Add(LabelFor("代码"), 3, 0);
            grid.Controls.Add(LabelFor("显示器输入"), 0, 0);
            grid.Controls.Add(LabelFor("鼠标 · MX Anywhere 2S"), 1, 0);
            grid.Controls.Add(LabelFor("键盘 · Pebble K390"), 2, 0);
            for (int i = 0; i < DisplayInput.All.Length; i++)
            {
                var input = settings.Inputs[i];
                codes[i] = new TextBox { Text = input.Code.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    MaxLength = 3, AccessibleName = input.Label + " 输入代码", Dock = DockStyle.Fill };
                grid.Controls.Add(codes[i], 3, i + 1);
                grid.Controls.Add(LabelFor(input.Label), 0, i + 1);
                var profile = settings.Profiles[input.Key];
                for (int j = 0; j < 2; j++)
                {
                    var select = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill, AccessibleName = input.Label + (j == 0 ? " 鼠标档位" : " 键盘档位") };
                    select.Items.AddRange(new object[] { "不联动", "1 档", "2 档", "3 档" });
                    select.SelectedIndex = j == 0 ? profile.Mouse : profile.Keyboard;
                    select.Enabled = input.Key != "HDMI";
                    channels[i, j] = select;
                    grid.Controls.Add(select, j + 1, i + 1);
                }
            }
            layout.Controls.Add(grid, 0, 2);
            hotkeys.Checked = settings.HotkeysEnabled;
            hotkeys.Margin = new Padding(3, 4, 3, 0);
            layout.Controls.Add(hotkeys, 0, 3);
            easySwitch.Checked = settings.EasySwitchEnabled;
            easySwitch.Margin = new Padding(3, 0, 3, 0);
            layout.Controls.Add(easySwitch, 0, 4);
            startup.Checked = StartupRegistration.IsEnabled();
            startup.Margin = new Padding(3, 0, 3, 8);
            layout.Controls.Add(startup, 0, 5);
            layout.Controls.Add(LabelFor("设备检查 · 仅查询，不会切换"), 0, 6);
            report.ReadOnly = true;
            report.Multiline = true;
            report.Dock = DockStyle.Fill;
            report.ScrollBars = ScrollBars.Vertical;
            report.BackColor = SystemColors.Window;
            report.AccessibleName = "设备检查结果";
            layout.Controls.Add(report, 0, 7);

            var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, WrapContents = false, Margin = new Padding(0, 9, 0, 0) };
            var save = new Button { Text = "保存设置", AutoSize = true };
            var cancel = new Button { Text = "取消", AutoSize = true, DialogResult = DialogResult.Cancel };
            buttons.Controls.Add(save);
            buttons.Controls.Add(cancel);
            buttons.Controls.Add(refresh);
            layout.Controls.Add(buttons, 0, 8);
            AcceptButton = save;
            CancelButton = cancel;
            save.Click += delegate { SaveAndClose(); };
            refresh.Click += async delegate { await RefreshAsync(); };
            if (invalid) report.Text = "配置无效，使用默认值预览。保存会先备份现有 profiles.xml。";
            else Shown += async delegate { await RefreshAsync(); };
        }

        private static Label LabelFor(string text)
        {
            return new Label { Text = text, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 4, 3, 4) };
        }

        private Settings Draft()
        {
            var result = new Settings { Monitor = monitor.Text.Trim(), HotkeysEnabled = hotkeys.Checked, EasySwitchEnabled = easySwitch.Checked };
            for (int i = 0; i < DisplayInput.All.Length; i++)
            {
                var input = DisplayInput.All[i];
                result.Inputs[i] = new DisplayInput(input.Key, input.Label, Settings.Number(codes[i].Text));
                result.Profiles[input.Key] = new Profile(channels[i, 0].SelectedIndex, channels[i, 1].SelectedIndex);
            }
            result.Validate();
            return result;
        }

        private async Task RefreshAsync()
        {
            refresh.Enabled = false;
            report.Text = "正在读取显示器和键鼠状态…";
            try
            {
                var draft = Draft();
                var available = new List<string>();
                var details = await Task.Run(() => Switching.Diagnose(draft, available));
                if (!IsDisposed)
                {
                    report.Text = details;
                    var selected = monitor.Text;
                    monitor.Items.Clear();
                    foreach (var name in available) monitor.Items.Add(name);
                    monitor.Text = selected;
                }
            }
            catch (Exception ex) { if (!IsDisposed) report.Text = ex.Message; }
            finally { if (!IsDisposed) refresh.Enabled = true; }
        }

        private void SaveAndClose()
        {
            try
            {
                var result = Draft();
                if (invalid && MessageBox.Show(this, "原配置读取失败。要将其备份并保存当前设置吗？", "确认保存",
                    MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK) return;
                result.Save();
                try
                {
                    if (StartupRegistration.IsEnabled() != startup.Checked)
                        StartupRegistration.SetEnabled(startup.Checked);
                }
                catch (Exception)
                {
                    MessageBox.Show(this, "档位设置已保存。无法更新当前用户的登录启动选项。", "登录启动", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                Result = result;
                DialogResult = DialogResult.OK;
                Close();
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "无法保存设置", MessageBoxButtons.OK, MessageBoxIcon.Error); }
        }
    }
}
