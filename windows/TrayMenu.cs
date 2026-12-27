using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace DellInputSwitcher
{
    internal sealed class TrayMenu : ContextMenuStrip
    {
        private readonly CardStyle style = new CardStyle();
        private readonly ToolStripDropDownMenu videoMenu = new ToolStripDropDownMenu();
        private readonly CardHeader header;
        internal readonly CardMenuItem[] Sources = new CardMenuItem[DisplayInput.All.Length];
        internal readonly ToolStripMenuItem[] VideoSources = new ToolStripMenuItem[DisplayInput.All.Length];
        internal readonly ToolStripMenuItem VideoOnly, Edit, Log, Exit;

        internal TrayMenu(Icon icon)
        {
            style.Apply(this);
            AccessibleName = "Input Tandem · 屏幕联动";
            header = new CardHeader(style, icon);
            Items.Add(header);
            for (int i = 0; i < DisplayInput.All.Length; i++)
            {
                var input = DisplayInput.All[i];
                Sources[i] = new CardMenuItem(style, input.Label, 384, input.Key);
                Items.Add(Sources[i]);
            }

            Items.Add(new ToolStripSeparator { Margin = new Padding(0, style.Px(6), 0, style.Px(3)) });
            VideoOnly = new CardMenuItem(style, "仅切换屏幕", 384, null);
            style.Apply(videoMenu);
            VideoOnly.DropDown = videoMenu;
            for (int i = 0; i < DisplayInput.All.Length; i++)
            {
                VideoSources[i] = new CardMenuItem(style, DisplayInput.All[i].Label, 190, null);
                videoMenu.Items.Add(VideoSources[i]);
            }
            videoMenu.AutoSize = false;
            videoMenu.Size = new Size(style.Px(210), videoMenu.GetPreferredSize(Size.Empty).Height);
            Edit = new CardMenuItem(style, "设置与设备检查…", 384, null);
            Log = new CardMenuItem(style, "打开切换日志", 384, null);
            Exit = new CardMenuItem(style, "退出", 384, null);
            Items.AddRange(new ToolStripItem[] { VideoOnly, Edit, Log, Exit });
        }

        internal void SetStatus(string value, string detail = "")
        {
            header.SetStatus(value, detail);
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing)
            {
                videoMenu.Dispose();
                style.Dispose();
            }
        }
    }

    internal sealed class CardStyle : ToolStripRenderer, IDisposable
    {
        internal readonly Color Surface, Card, Ink, Muted, Line, Hover, Active, ActiveLine, Accent, Port;
        internal readonly Font Title, Primary, Secondary;
        private readonly float scale;

        internal CardStyle()
        {
            using (var g = Graphics.FromHwnd(IntPtr.Zero)) scale = g.DpiX / 96f;
            var family = SystemFonts.MessageBoxFont.FontFamily;
            Title = new Font(family, 13, FontStyle.Bold);
            Primary = new Font(family, 10, FontStyle.Regular);
            Secondary = new Font(family, 9, FontStyle.Regular);

            if (SystemInformation.HighContrast)
            {
                Surface = Card = Port = SystemColors.Menu;
                Ink = Muted = Accent = SystemColors.MenuText;
                Line = ActiveLine = SystemColors.WindowText;
                Hover = Active = SystemColors.Menu;
                return;
            }
            Surface = Color.FromArgb(249, 250, 253);
            Card = Color.White;
            Ink = Color.FromArgb(25, 33, 55);
            Muted = Color.FromArgb(79, 91, 116);
            Line = Color.FromArgb(221, 226, 237);
            Hover = Color.FromArgb(239, 242, 250);
            Active = Color.FromArgb(235, 240, 255);
            ActiveLine = Color.FromArgb(193, 205, 249);
            Accent = Color.FromArgb(54, 73, 178);
            Port = Color.FromArgb(237, 241, 249);
        }

        internal int Px(int value) { return (int)Math.Round(value * scale); }

        internal void Apply(ToolStripDropDownMenu menu)
        {
            menu.Renderer = this;
            menu.ShowImageMargin = false;
            menu.ShowCheckMargin = false;
            menu.Padding = new Padding(Px(8), Px(6), Px(8), Px(7));
            menu.BackColor = Surface;
            menu.DropShadowEnabled = true;
            menu.SizeChanged += delegate
            {
                if (menu.Width <= Px(18) || menu.Height <= Px(18)) return;
                using (var path = Rounded(new RectangleF(0, 0, menu.Width, menu.Height), Px(12)))
                    menu.Region = new Region(path);
            };
        }

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            e.Graphics.Clear(Surface);
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            var area = new RectangleF(0.5f, 0.5f, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
            if (area.Width <= Px(18) || area.Height <= Px(18)) return;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = Rounded(area, Px(12)))
            using (var border = new Pen(Line))
                e.Graphics.DrawPath(border, path);
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            using (var pen = new Pen(Line))
                e.Graphics.DrawLine(pen, Px(7), e.Item.Height / 2, e.Item.Width - Px(7), e.Item.Height / 2);
        }

        internal static GraphicsPath Rounded(RectangleF area, float radius)
        {
            var path = new GraphicsPath();
            float diameter = Math.Min(radius * 2, Math.Min(area.Width, area.Height));
            path.AddArc(area.X, area.Y, diameter, diameter, 180, 90);
            path.AddArc(area.Right - diameter, area.Y, diameter, diameter, 270, 90);
            path.AddArc(area.Right - diameter, area.Bottom - diameter, diameter, diameter, 0, 90);
            path.AddArc(area.X, area.Bottom - diameter, diameter, diameter, 90, 90);
            path.CloseFigure();
            return path;
        }

        internal static void Fill(Graphics graphics, RectangleF area, float radius, Color fill, Color border)
        {
            using (var path = Rounded(area, radius))
            using (var brush = new SolidBrush(fill))
            {
                graphics.FillPath(brush, path);
                if (border.IsEmpty) return;
                using (var pen = new Pen(border)) graphics.DrawPath(pen, path);
            }
        }

        internal static void Write(Graphics g, string text, Font font, Color color, Rectangle area, bool center = false)
        {
            const TextFormatFlags flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix |
                TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter;
            TextRenderer.DrawText(g, text, font, area, color, flags | (center ? TextFormatFlags.HorizontalCenter : TextFormatFlags.Left));
        }

        public void Dispose()
        {
            Title.Dispose();
            Primary.Dispose();
            Secondary.Dispose();
        }
    }

    internal sealed class CardHeader : ToolStripLabel
    {
        private readonly CardStyle style;
        private readonly Icon icon;
        private string subtitle;

        internal CardHeader(CardStyle style, Icon icon)
        {
            this.style = style;
            this.icon = icon;
            Margin = Padding.Empty;
            Text = "Input Tandem · 屏幕联动";
            SetStatus("正在读取输入源…", "");
        }

        internal void SetStatus(string value, string detail)
        {
            subtitle = value;
            AccessibleName = Text + "，" + value;
            ToolTipText = detail;
            Invalidate();
        }

        public override Size GetPreferredSize(Size constrainingSize)
        {
            return new Size(style.Px(384), style.Px(59));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.DrawIcon(icon, new Rectangle(style.Px(8), style.Px(9), style.Px(38), style.Px(38)));
            int width = Width - style.Px(68);
            CardStyle.Write(e.Graphics, Text, style.Title, style.Ink,
                new Rectangle(style.Px(55), style.Px(5), width, style.Px(28)));
            CardStyle.Write(e.Graphics, subtitle, style.Secondary, style.Muted,
                new Rectangle(style.Px(56), style.Px(33), width, style.Px(18)));
        }
    }

    internal sealed class CardMenuItem : ToolStripMenuItem
    {
        private readonly CardStyle style;
        private readonly int width;
        private readonly string port;
        private string subtitle = "";
        private string shortcut = "";

        internal CardMenuItem(CardStyle style, string text, int width, string port)
        {
            this.style = style;
            this.width = width;
            this.port = port;
            Text = text;
            Margin = new Padding(style.Px(10), 0, 0, port == null ? 0 : style.Px(4));
        }

        internal void SetSource(string description, bool current, string key = "")
        {
            subtitle = description;
            shortcut = key;
            Checked = current;
            AccessibleDescription = (current ? "当前输入，" : "") + description + (key.Length == 0 ? "" : "，快捷键 " + key);
            Invalidate();
        }

        public override Size GetPreferredSize(Size constrainingSize)
        {
            return new Size(style.Px(width), style.Px(port == null ? 30 : 54));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var bounds = new RectangleF(1, 1, Width - 2, Height - 2);
            if (bounds.Width < 10 || bounds.Height < 10) return;
            Color ink = Enabled ? style.Ink : SystemColors.GrayText;
            bool hovering = Enabled && (Selected || Pressed);
            if (port == null)
            {
                if (hovering) CardStyle.Fill(e.Graphics, bounds, style.Px(7), style.Hover, style.ActiveLine);
                var label = new Rectangle(style.Px(10), 0, Width - style.Px(35), Height);
                CardStyle.Write(e.Graphics, Text, style.Primary, ink, label);
                if (HasDropDownItems) DrawChevron(e.Graphics, ink);
                return;
            }

            var fill = hovering ? style.Hover : Checked ? style.Active : style.Card;
            var border = hovering ? style.Accent : Checked ? style.ActiveLine : style.Line;
            CardStyle.Fill(e.Graphics, bounds, style.Px(9), fill, border);
            DrawPort(e.Graphics, Enabled ? style.Accent : SystemColors.GrayText);
            int right = Width - style.Px(12);
            if (shortcut.Length > 0)
            {
                int keyWidth = TextRenderer.MeasureText(e.Graphics, shortcut, style.Secondary, Size.Empty, TextFormatFlags.NoPadding).Width + style.Px(12);
                var key = new Rectangle(right - keyWidth, (Height - style.Px(23)) / 2, keyWidth, style.Px(23));
                CardStyle.Fill(e.Graphics, key, style.Px(5), style.Card, style.Line);
                CardStyle.Write(e.Graphics, shortcut, style.Secondary, ink, key, true);
                right = key.Left - style.Px(6);
            }
            int titleRight = right;
            if (Checked)
            {
                var pill = new Rectangle(right - style.Px(43), style.Px(5), style.Px(43), style.Px(22));
                CardStyle.Fill(e.Graphics, pill, style.Px(11), style.Card, style.ActiveLine);
                CardStyle.Write(e.Graphics, "当前", style.Secondary, style.Accent, pill, true);
                titleRight = pill.Left - style.Px(5);
            }
            int x = style.Px(54);
            CardStyle.Write(e.Graphics, Text, style.Primary, ink, new Rectangle(x, style.Px(5), titleRight - x, style.Px(23)));
            CardStyle.Write(e.Graphics, subtitle, style.Secondary, style.Muted, new Rectangle(x, style.Px(28), right - x, style.Px(18)));
        }

        private void DrawChevron(Graphics graphics, Color color)
        {
            int x = Width - style.Px(16), y = Height / 2;
            using (var pen = new Pen(color, style.Px(1)))
                graphics.DrawLines(pen, new[] { new Point(x - style.Px(2), y - style.Px(4)), new Point(x + style.Px(2), y), new Point(x - style.Px(2), y + style.Px(4)) });
        }

        private void DrawPort(Graphics graphics, Color color)
        {
            int side = style.Px(34);
            int top = (Height - side) / 2;
            CardStyle.Fill(graphics, new RectangleF(style.Px(10), top, side, side), style.Px(8), style.Port, Color.Empty);
            float x = style.Px(18), y = top + style.Px(12), w = style.Px(18), h = style.Px(10);
            using (var pen = new Pen(color, style.Px(2)) { LineJoin = LineJoin.Round })
            {
                if (port == "USB-C")
                {
                    using (var shape = CardStyle.Rounded(new RectangleF(x, y, w, h), h / 2))
                        graphics.DrawPath(pen, shape);
                }
                else if (port == "HDMI")
                {
                    float inset = style.Px(3);
                    graphics.DrawPolygon(pen, new[] { new PointF(x, y), new PointF(x + w, y), new PointF(x + w - inset, y + h), new PointF(x + inset, y + h) });
                }
                else
                {
                    float notch = style.Px(4);
                    graphics.DrawPolygon(pen, new[] { new PointF(x, y), new PointF(x + w - notch, y), new PointF(x + w, y + notch), new PointF(x + w, y + h), new PointF(x, y + h) });
                }
                graphics.DrawLine(pen, x + style.Px(5), y + h / 2, x + w - style.Px(5), y + h / 2);
            }
        }
    }
}
