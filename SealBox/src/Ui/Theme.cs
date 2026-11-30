using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace SealBox.Ui
{
    /// <summary>统一配色与绘制工具。</summary>
    internal static class Theme
    {
        public static readonly Color Bg = Color.FromArgb(0x0E, 0x11, 0x16);
        public static readonly Color Sidebar = Color.FromArgb(0x12, 0x16, 0x1C);
        public static readonly Color Card = Color.FromArgb(0x19, 0x1E, 0x26);
        public static readonly Color Input = Color.FromArgb(0x21, 0x27, 0x31);
        public static readonly Color InputHover = Color.FromArgb(0x26, 0x2D, 0x38);
        public static readonly Color Border = Color.FromArgb(0x2C, 0x33, 0x3F);
        public static readonly Color BorderSoft = Color.FromArgb(0x23, 0x2A, 0x34);
        public static readonly Color Text = Color.FromArgb(0xE9, 0xED, 0xF4);
        public static readonly Color Muted = Color.FromArgb(0x8C, 0x96, 0xA6);
        public static readonly Color Faint = Color.FromArgb(0x60, 0x69, 0x77);
        public static readonly Color Accent = Color.FromArgb(0x5B, 0x8C, 0xFF);
        public static readonly Color AccentHover = Color.FromArgb(0x74, 0x9D, 0xFF);
        public static readonly Color AccentSoft = Color.FromArgb(0x2A, 0x37, 0x55);
        public static readonly Color Success = Color.FromArgb(0x3D, 0xD6, 0x90);
        public static readonly Color Danger = Color.FromArgb(0xE8, 0x5D, 0x62);
        public static readonly Color Warn = Color.FromArgb(0xF5, 0xB4, 0x42);

        public static readonly Font Title;
        public static readonly Font Heading;
        public static readonly Font Body;
        public static readonly Font Small;
        public static readonly Font Mono;
        public static readonly Font Button;

        static Theme()
        {
            string family = PickFamily(new[] { "Microsoft YaHei UI", "Microsoft YaHei", "Segoe UI", "Tahoma" });
            string monoFamily = PickFamily(new[] { "Consolas", "Cascadia Mono", "Courier New" });

            Title = new Font(family, 16f, FontStyle.Bold, GraphicsUnit.Point);
            Heading = new Font(family, 11f, FontStyle.Bold, GraphicsUnit.Point);
            Body = new Font(family, 9.75f, FontStyle.Regular, GraphicsUnit.Point);
            Small = new Font(family, 8.5f, FontStyle.Regular, GraphicsUnit.Point);
            Mono = new Font(monoFamily, 9f, FontStyle.Regular, GraphicsUnit.Point);
            Button = new Font(family, 9.75f, FontStyle.Regular, GraphicsUnit.Point);
        }

        private static string PickFamily(string[] candidates)
        {
            foreach (string name in candidates)
            {
                try
                {
                    var font = new FontFamily(name);
                    string result = font.Name;
                    font.Dispose();
                    if (!string.IsNullOrEmpty(result)) return name;
                }
                catch { }
            }
            return FontFamily.GenericSansSerif.Name;
        }

        public static GraphicsPath Round(RectangleF rect, float radius)
        {
            var path = new GraphicsPath();
            float d = Math.Max(1f, radius * 2f);
            if (radius <= 0.5f)
            {
                path.AddRectangle(rect);
                return path;
            }
            path.AddArc(rect.X, rect.Y, d, d, 180, 90);
            path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
            path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
            path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        public static void FillRound(Graphics g, RectangleF rect, float radius, Color color)
        {
            if (rect.Width <= 0 || rect.Height <= 0) return;
            SmoothingMode old = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (GraphicsPath path = Round(rect, radius))
            using (var brush = new SolidBrush(color))
            {
                g.FillPath(brush, path);
            }
            g.SmoothingMode = old;
        }

        public static void StrokeRound(Graphics g, RectangleF rect, float radius, Color color, float width)
        {
            if (rect.Width <= 1 || rect.Height <= 1) return;
            SmoothingMode old = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            RectangleF r = new RectangleF(rect.X + width / 2f, rect.Y + width / 2f,
                                          rect.Width - width, rect.Height - width);
            using (GraphicsPath path = Round(r, Math.Max(0f, radius - width / 2f)))
            using (var pen = new Pen(color, width))
            {
                g.DrawPath(pen, path);
            }
            g.SmoothingMode = old;
        }

        public static Color Blend(Color from, Color to, double amount)
        {
            if (amount < 0) amount = 0;
            if (amount > 1) amount = 1;
            return Color.FromArgb(
                (int)(from.R + (to.R - from.R) * amount),
                (int)(from.G + (to.G - from.G) * amount),
                (int)(from.B + (to.B - from.B) * amount));
        }

        public static Color Alpha(Color color, int alpha)
        {
            return Color.FromArgb(Math.Max(0, Math.Min(255, alpha)), color.R, color.G, color.B);
        }

        public static void DrawText(Graphics g, string text, Font font, Color color, Rectangle bounds,
                                    TextFormatFlags flags)
        {
            if (string.IsNullOrEmpty(text)) return;
            TextRenderer.DrawText(g, text, font, bounds, color, flags | TextFormatFlags.NoPadding);
        }

        public const TextFormatFlags LeftMiddle =
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine;

        public const TextFormatFlags RightMiddle =
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine;

        public const TextFormatFlags CenterMiddle =
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine;
    }
}
