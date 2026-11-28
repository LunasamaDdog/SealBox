using System;
using System.Drawing;
using System.Windows.Forms;

namespace SealBox.Ui
{
    /// <summary>
    /// 自绘控件里的像素常量（内边距、图标尺寸、标题区高度…）必须跟随 DPI 一起放大，
    /// 否则在高分屏上会出现“字变大了但框没变大”的挤压/遮挡。
    ///
    /// 生产环境用 DeviceDpi / 96 计算；界面自检可以设置 Override 强制同一个比例，
    /// 从而在没有高分屏的机器上复现同样的问题。
    /// </summary>
    internal static class UiScale
    {
        /// <summary>0 表示按真实 DPI 计算；由界面自检工具临时设置。</summary>
        public static float Override;

        public static float For(Control control)
        {
            if (Override > 0f) return Override;

            int dpi = 96;
            try
            {
                if (control != null) dpi = control.DeviceDpi;
            }
            catch { }
            if (dpi <= 0) dpi = 96;

            float factor = dpi / 96f;
            if (factor < 0.75f) factor = 0.75f;
            if (factor > 4f) factor = 4f;
            return factor;
        }

        public static int S(Control control, int design)
        {
            return (int)Math.Round(design * For(control));
        }

        public static float F(Control control, float design)
        {
            return (float)(design * For(control));
        }
    }

    /// <summary>
    /// 控件尺寸度量：按钮/标签的列宽必须按当前语言的实际文字宽度算，
    /// 否则中英文切换时（英文更长）就会被裁掉。
    /// </summary>
    internal static class UiMetrics
    {
        private const TextFormatFlags MeasureFlags = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine
                                                     | TextFormatFlags.NoPrefix;

        public static int TextWidth(Control owner, string text, Font font)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            try
            {
                return TextRenderer.MeasureText(text, font ?? SystemFonts.DefaultFont,
                                                new Size(int.MaxValue, int.MaxValue), MeasureFlags).Width;
            }
            catch
            {
                return text.Length * 8;
            }
        }

        /// <summary>按文字宽度推算按钮需要的宽度：左右各留 padding。</summary>
        public static int ButtonWidth(Control owner, string text, Font font)
        {
            int padding = UiScale.S(owner, 14) * 2;
            int textWidth = TextWidth(owner, text, font ?? Theme.Button);
            return Math.Max(UiScale.S(owner, 56), textWidth + padding);
        }

        public static int ButtonWidth(Control owner, string text)
        {
            return ButtonWidth(owner, text, Theme.Button);
        }
    }
}
