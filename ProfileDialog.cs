using System;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DellInputSwitcher
{
    internal sealed class ProfileDialog : Form
    {
        private readonly ComboBox[,] channels = new ComboBox[DisplayInput.All.Length, 2];
        private readonly TextBox report = new TextBox();
        private readonly Button refresh = new Button { Text = "重新检测", AutoSize = true };
        private readonly CheckBox hotkeys = new CheckBox { Text = "启用全局快捷键（Ctrl+Alt+1 / 2 / 3）", AutoSize = true };
        private readonly CheckBox easySwitch = new CheckBox { Text = "用 K390 的 Easy-Switch 键联动画面和鼠标", AutoSize = true };
        private readonly CheckBox startup = new CheckBox { Text = "登录 Windows 后自动启动", AutoSize = true };
        internal Settings Result { get; private set; }

        internal ProfileDialog(Settings settings)
        {
            Text = "Dell 输入切换 · 设置与设备检查";
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(620, 470);
            MinimumSize = new Size(540, 390);
            MaximizeBox = false;
            MinimizeBox = false;

            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(16), ColumnCount = 1, RowCount = 8 };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            for (int i = 0; i < 6; i++) layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Controls.Add(layout);
            layout.Controls.Add(LabelFor("选择每个画面源对应的鼠标与键盘档位。目标设备须已完成蓝牙配对。"), 0, 0);

            var grid = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 3, RowCount = 4, Margin = new Padding(0, 7, 0, 8) };
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 24));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 38));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 38));
            grid.Controls.Add(LabelFor("显示器输入"), 0, 0);
            grid.Controls.Add(LabelFor("鼠标 · MX Anywhere 2S"), 1, 0);
            grid.Controls.Add(LabelFor("键盘 · Pebble K390"), 2, 0);
            for (int i = 0; i < DisplayInput.All.Length; i++)
            {
                var input = DisplayInput.All[i];
                grid.Controls.Add(LabelFor(input.Label), 0, i + 1);
                var profile = settings.Profiles[input.Key];
                for (int j = 0; j < 2; j++)
                {
                    var select = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill, AccessibleName = input.Label + (j == 0 ? " 鼠标档位" : " 键盘档位") };
                    select.Items.AddRange(new object[] { "不联动", "1 档", "2 档", "3 档" });
                    select.SelectedIndex = j == 0 ? profile.Mouse : profile.Keyboard;
                    channels[i, j] = select;
                    grid.Controls.Add(select, j + 1, i + 1);
                }
            }
            layout.Controls.Add(grid, 0, 1);
            hotkeys.Checked = settings.HotkeysEnabled;
            hotkeys.Margin = new Padding(3, 4, 3, 0);
            layout.Controls.Add(hotkeys, 0, 2);
            easySwitch.Checked = settings.EasySwitchEnabled;
            easySwitch.Margin = new Padding(3, 0, 3, 0);
            layout.Controls.Add(easySwitch, 0, 3);
            startup.Checked = StartupRegistration.IsEnabled();
            startup.Margin = new Padding(3, 0, 3, 8);
            layout.Controls.Add(startup, 0, 4);
            layout.Controls.Add(LabelFor("设备检查 · 仅查询，不会切换"), 0, 5);
            report.ReadOnly = true;
            report.Multiline = true;
            report.Dock = DockStyle.Fill;
            report.ScrollBars = ScrollBars.Vertical;
            report.BackColor = SystemColors.Window;
            report.AccessibleName = "设备检查结果";
            layout.Controls.Add(report, 0, 6);

            var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, WrapContents = false, Margin = new Padding(0, 9, 0, 0) };
            var save = new Button { Text = "保存设置", AutoSize = true };
            var cancel = new Button { Text = "取消", AutoSize = true, DialogResult = DialogResult.Cancel };
            buttons.Controls.Add(save);
            buttons.Controls.Add(cancel);
            buttons.Controls.Add(refresh);
            layout.Controls.Add(buttons, 0, 7);
            AcceptButton = save;
            CancelButton = cancel;
            save.Click += delegate { SaveAndClose(); };
            refresh.Click += async delegate { await RefreshAsync(); };
            Shown += async delegate { await RefreshAsync(); };
        }

        private static Label LabelFor(string text)
        {
            return new Label { Text = text, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 4, 3, 4) };
        }

        private async Task RefreshAsync()
        {
            refresh.Enabled = false;
            report.Text = "正在读取显示器和鼠键状态…";
            var details = await Task.Run(() => Switching.Diagnose(false));
            if (IsDisposed) return;
            report.Text = details;
            refresh.Enabled = true;
        }

        private void SaveAndClose()
        {
            var result = new Settings { HotkeysEnabled = hotkeys.Checked, EasySwitchEnabled = easySwitch.Checked };
            for (int i = 0; i < DisplayInput.All.Length; i++)
                result.Profiles[DisplayInput.All[i].Key] = new Profile(channels[i, 0].SelectedIndex, channels[i, 1].SelectedIndex);
            try
            {
                result.Save();
                StartupRegistration.SetEnabled(startup.Checked);
                Result = result;
                DialogResult = DialogResult.OK;
                Close();
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "无法保存档位", MessageBoxButtons.OK, MessageBoxIcon.Error); }
        }
    }
}
