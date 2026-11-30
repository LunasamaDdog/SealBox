using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace SealBox.Ui
{
    /// <summary>
    /// 界面自检（开发用）：导出每个页面的控件树、位置、重叠情况与渲染统计，
    /// 并可用 --scale 模拟高 DPI（例如 1.5）。
    /// 用法：SealBox.exe probe --out report.txt [--png 目录] [--scale 1.5] [--lang zh-CN]
    /// </summary>
    internal static class UiProbe
    {
        public static int Run(string[] args)
        {
            string reportPath = Path.Combine(Path.GetTempPath(), "sealbox-ui-probe.txt");
            string pngDir = null;
            int width = 1180;
            int height = 820;
            float scale = 1f;
            string langCode = null;

            for (int i = 1; i < args.Length; i++)
            {
                string token = args[i];
                if (token == "--out" && i + 1 < args.Length) reportPath = args[++i];
                else if (token == "--png" && i + 1 < args.Length) pngDir = args[++i];
                else if (token == "--lang" && i + 1 < args.Length) langCode = args[++i];
                else if (token == "--scale" && i + 1 < args.Length)
                {
                    float parsed;
                    if (float.TryParse(args[++i], System.Globalization.NumberStyles.Float,
                                       System.Globalization.CultureInfo.InvariantCulture, out parsed) && parsed > 0.2f)
                        scale = parsed;
                }
                else if (token == "--size" && i + 1 < args.Length)
                {
                    string[] parts = args[++i].Split('x');
                    if (parts.Length == 2)
                    {
                        int.TryParse(parts[0], out width);
                        int.TryParse(parts[1], out height);
                    }
                }
            }

            if (!string.IsNullOrEmpty(pngDir)) Directory.CreateDirectory(pngDir);

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            var sb = new StringBuilder();
            int problems = 0;

            if (langCode != null)
            {
                AppSettings.LanguageOverride = L.Parse(langCode);
                L.Set(L.Parse(langCode));
            }

            // 语言与缩放必须在构造界面之前生效，否则页面仍按默认值构建
            if (langCode != null)
            {
                AppSettings.LanguageOverride = L.Parse(langCode);
                L.Set(L.Parse(langCode));
            }
            if (scale > 1.001f || scale < 0.999f) UiScale.Override = scale;

            Log("before MainForm");
            var form = new MainForm();
            Log("after MainForm");

            form.StartPosition = FormStartPosition.Manual;
            form.ShowInTaskbar = false;
            form.Bounds = new Rectangle(-4000, -4000, width, height);

            // 先缩放再显示：更接近真实高 DPI 启动路径（一次自动缩放）
            if (scale > 1.001f || scale < 0.999f)
            {
                UiScale.Override = scale;
                form.Scale(new SizeF(scale, scale));
                // 说明见 README：bounds 与字体按同一比例放大，因此 100% 下严格检查即可
            }

            Log("before Show");
            form.Show();
            Log("after Show");
            Application.DoEvents();
            Log("after DoEvents");
            form.PerformLayout();
            Application.DoEvents();

            string tempDir = Path.Combine(Path.GetTempPath(), "sealbox-probe-" + Guid.NewGuid().ToString("N").Substring(0, 6));
            string[] samples = new string[0];
            try
            {
                Directory.CreateDirectory(tempDir);
                samples = new string[]
                {
                    Path.Combine(tempDir, "2024 财务报表 备份.zip"),
                    Path.Combine(tempDir, "家庭录像 001.mkv"),
                    Path.Combine(tempDir, "passwords.txt")
                };
                File.WriteAllBytes(samples[0], new byte[4096]);
                File.WriteAllBytes(samples[1], new byte[73400320]);
                File.WriteAllBytes(samples[2], new byte[512]);
            }
            catch { }

            try
            {
                string keyProblems = L.CheckConsistency();

                sb.AppendLine("SealBox UI probe");
                sb.AppendLine("language          : " + L.Code(L.Current) + "  (keys=" + L.KeyCount + ")");
                sb.AppendLine("language keys     : " + (keyProblems == null ? "OK 四套文案键一致" : "MISMATCH: " + keyProblems));
                sb.AppendLine("window client     : " + form.ClientSize.Width + "x" + form.ClientSize.Height);
                sb.AppendLine("forced scale      : " + scale.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture));
                sb.AppendLine("device dpi        : " + form.DeviceDpi);
                sb.AppendLine("title font        : " + (form.ProbePage(0) as TaskPage).ListCard.Font.Size.ToString("0.0") + " pt");
                sb.AppendLine();

                if (keyProblems != null) problems++;

                int pages = form.ProbePageCount;
                string[] names =
                {
                    L.T("nav.encrypt"), L.T("nav.decrypt"), L.T("nav.keys"),
                    L.T("nav.settings"), L.T("nav.about")
                };

                for (int page = 0; page < pages; page++)
                {
                    form.ProbeShowPage(page);
                    Application.DoEvents();
                    form.PerformLayout();
                    Application.DoEvents();

                    Control host = form.ProbePage(page);
                    var taskPage = host as TaskPage;
                    if (taskPage != null && samples.Length > 0)
                    {
                        taskPage.ListCard.AddPaths(samples);
                        Application.DoEvents();
                        form.PerformLayout();
                        Application.DoEvents();
                    }

                    sb.AppendLine("=== PAGE " + page + " : " + names[page]
                                  + "  (" + host.Width + "x" + host.Height + ") ===");
                    Walk(host, host, 0, sb, ref problems);
                    sb.AppendLine();

                    if (!string.IsNullOrEmpty(pngDir))
                    {
                        try
                        {
                            using (var bmp = new Bitmap(Math.Max(1, host.Width), Math.Max(1, host.Height)))
                            {
                                host.DrawToBitmap(bmp, new Rectangle(0, 0, bmp.Width, bmp.Height));
                                string file = Path.Combine(pngDir, "page" + page + ".png");
                                bmp.Save(file, ImageFormat.Png);
                                sb.AppendLine("png: " + file + "  " + Describe(bmp));
                            }

                            if (page == 0)
                            {
                                Application.DoEvents();
                                using (var whole = new Bitmap(Math.Max(1, form.Width), Math.Max(1, form.Height)))
                                {
                                    form.DrawToBitmap(whole, new Rectangle(0, 0, whole.Width, whole.Height));
                                    string file = Path.Combine(pngDir, "window.png");
                                    whole.Save(file, ImageFormat.Png);
                                    sb.AppendLine("png: " + file + "  " + Describe(whole));
                                }
                            }
                        }
                        catch (Exception ex)
                        {
                            sb.AppendLine("png render failed: " + ex.Message);
                        }
                    }
                    sb.AppendLine();
                }
            }
            finally
            {
                form.Close();
                form.Dispose();
                try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true); } catch { }
            }

            sb.AppendLine("problems: " + problems);
            string text = sb.ToString();
            File.WriteAllText(reportPath, text, new UTF8Encoding(false));
            Console.WriteLine(text);
            Console.WriteLine("report: " + reportPath);
            if (problems == 0) DropLog();   // 一切正常时才清掉临时诊断日志
            return problems == 0 ? 0 : 2;
        }

        /// <summary>
        /// 模拟真实高 DPI：字号以磅为单位，DPI 提高时像素高度会一起变大。
        /// 只缩放“自己设置了字体”的控件，继承来的字体跟随父控件，避免层层叠加放大。
        /// </summary>
        private static void ScaleFonts(Control root, float factor)
        {
            ScaleFonts(root, factor, null);
        }

        private static void ScaleFonts(Control root, float factor, Font inherited)
        {
            if (root == null) return;

            Font own = root.Font;
            bool hasOwnFont = own != null && own.Size > 0f && (inherited == null || !ReferenceEquals(own, inherited));

            if (hasOwnFont)
            {
                try
                {
                    root.Font = new Font(own.FontFamily, own.Size * factor, own.Style, own.Unit);
                }
                catch { }
            }

            Font childInherited = root.Font;
            foreach (Control child in root.Controls) ScaleFonts(child, factor, childInherited);
        }

        private static void CheckTextFits(Control child, string text, int depth, StringBuilder sb, ref int problems)
        {
            if (string.IsNullOrEmpty(text)) return;
            if (child.Width <= 0 || child.Height <= 0) return;

            bool own = child is Label || child is CheckDark || child is FlatButton || child is NavItem
                       || child is Dropdown || child is HotkeyBox;
            if (!own) return;

            const TextFormatFlags basic = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;

            var label = child as Label;
            if (label != null && !label.AutoSize)
            {
                // 自动换行的标签：按实际宽度折行后再比高度
                Size wrapped;
                try
                {
                    wrapped = TextRenderer.MeasureText(text, child.Font,
                        new Size(Math.Max(1, child.Width), int.MaxValue),
                        basic | TextFormatFlags.WordBreak);
                }
                catch { return; }

                if (wrapped.Height > child.Height + 4)
                {
                    sb.AppendLine(Pad(depth) + "  ! 文字超出高度 (测量=" + wrapped.Height + " 控件=" + child.Height + " 字体高=" + child.Font.Height + ")");
                    problems++;
                }
                return;
            }

            Size measured;
            try
            {
                measured = TextRenderer.MeasureText(text, child.Font,
                    new Size(int.MaxValue, int.MaxValue), basic | TextFormatFlags.SingleLine);
            }
            catch { return; }

            bool ellipsis = child is NavItem || child is Dropdown
                            || (label != null && label.AutoEllipsis);

            // 单个符号（如删除用的 ✕）本身就是居中绘制的图标，按宽度判断没有意义
            bool symbolOnly = text.Length == 1 && !char.IsLetterOrDigit(text[0]);

            // 按钮类控件内部有自己的左右内边距，可用文字宽度要扣掉它们
            int usableWidth = child.Width;
            if (child is FlatButton) usableWidth -= 2 * UiScale.S(child, 12);
            else if (child is Dropdown) usableWidth -= UiScale.S(child, 12) + UiScale.S(child, 34);
            else if (child is HotkeyBox) usableWidth -= 2 * UiScale.S(child, 10);
            else if (child is NavItem) usableWidth -= UiScale.S(child, 46) + UiScale.S(child, 10);

            if (!ellipsis && !symbolOnly && measured.Width > usableWidth + 4)
            {
                sb.AppendLine(Pad(depth) + "  ! 文字超出可用宽度 (文字=" + measured.Width + " 可用=" + usableWidth + " 控件=" + child.Width + ")");
                problems++;
            }
            if (measured.Height > child.Height + 4)
            {
                sb.AppendLine(Pad(depth) + "  ! 文字超出高度 (测量=" + measured.Height + " 控件=" + child.Height + " 字体高=" + child.Font.Height + ")");
                problems++;
            }
        }

        private static readonly string LogPath = Path.Combine(Path.GetTempPath(), "sealbox-probe-log.txt");
        private static void Log(string message)
        {
            try { File.AppendAllText(LogPath, DateTime.Now.ToString("HH:mm:ss.fff") + "  " + message + Environment.NewLine); }
            catch { }
        }

        /// <summary>自检顺利结束时删掉临时日志，不给系统留任何本程序产生的痕迹文件。</summary>
        private static void DropLog()
        {
            try { if (File.Exists(LogPath)) File.Delete(LogPath); }
            catch { }
        }

        private static void Walk(Control parent, Control host, int depth, StringBuilder sb, ref int problems)
        {
            var children = new List<Control>();
            foreach (Control child in parent.Controls) children.Add(child);
            children.Reverse();

            var visible = new List<Control>();

            foreach (Control child in children)
            {
                if (!child.Visible) continue;

                Rectangle bounds = ToHost(child, host);
                string text = child.Text ?? string.Empty;
                if (text.Length > 46) text = text.Substring(0, 46) + "…";
                text = text.Replace("\r", " ").Replace("\n", " ");

                sb.AppendLine(Pad(depth) + child.GetType().Name
                              + "  @" + bounds.X + "," + bounds.Y + " " + bounds.Width + "x" + bounds.Height
                              + (text.Length > 0 ? "  \"" + text + "\"" : string.Empty));

                CheckTextFits(child, child.Text, depth, sb, ref problems);

                if (bounds.Width <= 0 || bounds.Height <= 0)
                {
                    sb.AppendLine(Pad(depth) + "  ! 尺寸异常");
                    problems++;
                }

                var scrollParent = child.Parent as ScrollableControl;
                bool scrolls = scrollParent != null && scrollParent.AutoScroll;
                Rectangle inParent = new Rectangle(child.Left, child.Top, child.Width, child.Height);
                Rectangle parentClient = new Rectangle(0, 0, child.Parent.ClientSize.Width, child.Parent.ClientSize.Height);
                if (!scrolls && !parentClient.Contains(inParent))
                {
                    sb.AppendLine(Pad(depth) + "  ! 超出父容器范围 (parent client " + parentClient.Width + "x" + parentClient.Height
                                  + ", child " + inParent.X + "," + inParent.Y + " " + inParent.Width + "x" + inParent.Height + ")");
                    problems++;
                }

                visible.Add(child);
                Walk(child, host, depth + 1, sb, ref problems);
            }

            for (int i = 0; i < visible.Count; i++)
            {
                for (int j = i + 1; j < visible.Count; j++)
                {
                    Rectangle a = ToHost(visible[i], host);
                    Rectangle b = ToHost(visible[j], host);
                    Rectangle hit = Rectangle.Intersect(a, b);
                    if (hit.Width > 4 && hit.Height > 4)
                    {
                        sb.AppendLine(Pad(depth) + "  ! 重叠: " + visible[i].GetType().Name + " vs "
                                      + visible[j].GetType().Name + " (" + hit.Width + "x" + hit.Height + ")");
                        problems++;
                    }
                }
            }
        }

        private static Rectangle ToHost(Control control, Control host)
        {
            Point point = control.PointToScreen(Point.Empty);
            Point origin = host.PointToScreen(Point.Empty);
            return new Rectangle(point.X - origin.X, point.Y - origin.Y, control.Width, control.Height);
        }

        private static string Pad(int depth) { return new string(' ', depth * 2); }

        private static string Describe(Bitmap bmp)
        {
            var colors = new HashSet<int>();
            int nonDominant = 0;
            int dominant = bmp.GetPixel(bmp.Width / 2, Math.Max(0, bmp.Height - 4)).ToArgb();
            int step = Math.Max(1, bmp.Width / 120);
            int sampled = 0;
            for (int y = 0; y < bmp.Height; y += step)
            {
                for (int x = 0; x < bmp.Width; x += step)
                {
                    int c = bmp.GetPixel(x, y).ToArgb();
                    colors.Add(c);
                    if (c != dominant) nonDominant++;
                    sampled++;
                }
            }
            double ratio = sampled == 0 ? 0 : (double)nonDominant / sampled;
            return "colors=" + colors.Count + " content=" + ratio.ToString("P1");
        }
    }
}
