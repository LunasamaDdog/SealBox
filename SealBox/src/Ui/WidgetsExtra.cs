using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace SealBox.Ui
{
    /// <summary>下拉选择框（自绘 + 深色弹出菜单）。</summary>
    internal class Dropdown : Control
    {
        private readonly List<object> _values = new List<object>();
        private readonly List<string> _labels = new List<string>();
        private int _selected;
        private ContextMenuStrip _menu;
        private bool _hover;

        public Dropdown()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Font = Theme.Body;
            Cursor = Cursors.Hand;
            Height = 36;
            SurroundColor = Theme.Card;
            TabStop = false;
        }

        public Color SurroundColor = Theme.Card;

        public event EventHandler SelectionChanged;

        public object SelectedValue
        {
            get { return _selected >= 0 && _selected < _values.Count ? _values[_selected] : null; }
        }

        public string SelectedLabel
        {
            get { return _selected >= 0 && _selected < _labels.Count ? _labels[_selected] : string.Empty; }
        }

        public int SelectedIndex
        {
            get { return _selected; }
        }

        public void SetItems(IEnumerable<KeyValuePair<object, string>> items)
        {
            object previous = SelectedValue;
            _values.Clear();
            _labels.Clear();
            foreach (KeyValuePair<object, string> item in items)
            {
                _values.Add(item.Key);
                _labels.Add(item.Value);
            }
            _selected = 0;
            if (previous != null) SelectValueQuiet(previous);
            Invalidate();
        }

        public void SelectValue(object value)
        {
            SelectValueQuiet(value);
            Invalidate();
        }

        private void SelectValueQuiet(object value)
        {
            for (int i = 0; i < _values.Count; i++)
            {
                if (Equals(_values[i], value)) { _selected = i; return; }
            }
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left) ShowMenu();
            base.OnMouseUp(e);
        }

        private void ShowMenu()
        {
            if (_values.Count == 0) return;

            // 复用同一个菜单对象：绝不能在 Closed 里 Dispose 自己，
            // 否则 ToolStrip 自己的关闭流程继续访问它就会抛「无法访问已释放的对象」。
            if (_menu == null) _menu = new ContextMenuStrip();
            _menu.Renderer = new ToolStripProfessionalRenderer(new DarkColorTable());
            _menu.ShowImageMargin = false;
            _menu.Font = Theme.Body;
            _menu.BackColor = Theme.Card;
            _menu.Items.Clear();

            for (int i = 0; i < _labels.Count; i++)
            {
                int index = i;
                var item = new ToolStripMenuItem(_labels[i]);
                item.ForeColor = i == _selected ? Theme.Accent : Theme.Text;
                item.BackColor = Theme.Card;
                item.Font = Theme.Body;
                item.Padding = new Padding(UiScale.S(this, 6), UiScale.S(this, 4),
                                           UiScale.S(this, 6), UiScale.S(this, 4));
                item.Click += delegate
                {
                    _selected = index;
                    Invalidate();
                    EventHandler handler = SelectionChanged;
                    if (handler != null) handler(this, EventArgs.Empty);
                };
                _menu.Items.Add(item);
            }

            _menu.Show(this, new Point(0, Height + 4));
        }

        /// <summary>供界面自检使用：打开菜单。</summary>
        internal void ProbeShowMenu() { ShowMenu(); }

        /// <summary>供界面自检使用：关闭菜单。</summary>
        internal void ProbeCloseMenu() { CloseMenu(); }

        /// <summary>关闭弹出菜单（界面重建前会统一调用，避免菜单比宿主活得久）。</summary>
        internal void CloseMenu()
        {
            if (_menu == null) return;
            try { if (_menu.Visible) _menu.Close(); }
            catch { }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _menu != null)
            {
                // 先关再释放；即使此刻菜单正开着也不会影响 ToolStrip 的收尾流程
                try { _menu.Close(); } catch { }
                try { _menu.Dispose(); } catch { }
                _menu = null;
            }
            base.Dispose(disposing);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(SurroundColor);

            var rect = new RectangleF(0, 0, Width, Height);
            Color fill = _hover ? Theme.InputHover : Theme.Input;
            float radius = UiScale.F(this, 8f);
            Theme.FillRound(g, rect, radius, fill);
            Theme.StrokeRound(g, rect, radius, _hover ? Theme.Border : Theme.BorderSoft, 1f);

            int pad = UiScale.S(this, 12);
            int arrowZone = UiScale.S(this, 34);
            Theme.DrawText(g, SelectedLabel, Font, Theme.Text,
                           new Rectangle(pad, 0, Math.Max(10, Width - pad - arrowZone), Height), Theme.LeftMiddle);

            // 右侧箭头
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var pen = new Pen(Theme.Muted, UiScale.F(this, 1.6f)))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                float cx = Width - UiScale.F(this, 16f);
                float cy = Height / 2f - UiScale.F(this, 1f);
                float dx = UiScale.F(this, 4f);
                float dy = UiScale.F(this, 2f);
                g.DrawLine(pen, cx - dx, cy - dy, cx, cy + dy);
                g.DrawLine(pen, cx, cy + dy, cx + dx, cy - dy);
            }
        }
    }

    /// <summary>快捷键录制框。</summary>
    internal class HotkeyBox : Control
    {
        private bool _capturing;
        private bool _hover;

        public HotkeyBox()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, true);
            Font = Theme.Body;
            Cursor = Cursors.Hand;
            Height = 32;
            TabStop = false;
            Hotkey = Keys.None;
        }

        public Color SurroundColor = Theme.Card;
        public Keys Hotkey;

        public event EventHandler HotkeyChanged;

        public void BeginCapture()
        {
            _capturing = true;
            Focus();
            Invalidate();
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left) BeginCapture();
            base.OnMouseUp(e);
        }

        protected override void OnLostFocus(EventArgs e)
        {
            _capturing = false;
            Invalidate();
            base.OnLostFocus(e);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (!_capturing) return base.ProcessCmdKey(ref msg, keyData);

            Keys key = keyData & ~(Keys.Control | Keys.Alt | Keys.Shift);
            if (key == Keys.Escape)
            {
                _capturing = false;
                Invalidate();
                return true;
            }
            if (key == Keys.Control || key == Keys.Alt || key == Keys.Shift || key == Keys.None)
            {
                return true; // 只按了修饰键
            }

            Hotkey = keyData;
            _capturing = false;
            Invalidate();
            EventHandler handler = HotkeyChanged;
            if (handler != null) handler(this, EventArgs.Empty);
            return true;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(SurroundColor);

            var rect = new RectangleF(0, 0, Width, Height);
            Color fill = _capturing ? Theme.AccentSoft : (_hover ? Theme.InputHover : Theme.Input);
            float radius = UiScale.F(this, 7f);
            Theme.FillRound(g, rect, radius, fill);
            Theme.StrokeRound(g, rect, radius, _capturing ? Theme.Accent : Theme.BorderSoft, 1f);

            string text = _capturing
                ? L.T("set.hotkey.press")
                : (Hotkey == Keys.None ? "—" : AppSettings.FormatHotkey(Hotkey));
            Color fore = _capturing ? Theme.Accent : (Hotkey == Keys.None ? Theme.Faint : Theme.Text);
            int pad = UiScale.S(this, 10);
            Theme.DrawText(g, text, Theme.Small, fore,
                           new Rectangle(pad, 0, Math.Max(10, Width - pad * 2), Height), Theme.CenterMiddle);
        }
    }

    /// <summary>密码强度条。</summary>
    internal class StrengthBar : Control
    {
        private int _score;
        private string _caption = string.Empty;

        public StrengthBar()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Height = 10;
            BackColor = Theme.Card;
        }

        public void SetStrength(int score, string caption)
        {
            _score = Math.Max(0, Math.Min(100, score));
            _caption = caption ?? string.Empty;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(BackColor);

            const int segments = 4;
            int gap = Math.Max(2, UiScale.S(this, 4));
            float width = (Width - gap * (segments - 1)) / (float)segments;
            float height = Math.Min(Height, UiScale.F(this, 6f));
            float top = (Height - height) / 2f;

            int filled = _score <= 0 ? 0 : (_score < 35 ? 1 : _score < 55 ? 2 : _score < 75 ? 3 : 4);
            Color active = _score < 35 ? Theme.Danger : _score < 55 ? Theme.Warn : _score < 75 ? Theme.Accent : Theme.Success;

            for (int i = 0; i < segments; i++)
            {
                var rect = new RectangleF(i * (width + gap), top, width, height);
                Theme.FillRound(g, rect, height / 2f, i < filled ? active : Theme.Input);
            }
        }
    }

    /// <summary>密码强度评估。</summary>
    internal static class PasswordStrength
    {
        public static int Evaluate(string password, out string levelKey)
        {
            levelKey = "pwd.empty";
            if (string.IsNullOrEmpty(password)) return 0;

            int length = password.Length;
            int score = Math.Min(40, length * 4);

            bool lower = false, upper = false, digit = false, symbol = false;
            foreach (char c in password)
            {
                if (char.IsLower(c)) lower = true;
                else if (char.IsUpper(c)) upper = true;
                else if (char.IsDigit(c)) digit = true;
                else symbol = true;
            }

            int classes = (lower ? 1 : 0) + (upper ? 1 : 0) + (digit ? 1 : 0) + (symbol ? 1 : 0);
            score += classes * 11;

            if (length >= 16) score += 10;
            if (length >= 24) score += 8;

            string lowered = password.ToLowerInvariant();
            string[] common = { "password", "123456", "qwerty", "admin", "iloveyou", "abc123", "111111", "000000", "5201314", "woaini", "letmein", "dragon" };
            foreach (string word in common)
            {
                if (lowered.Contains(word)) { score -= 40; break; }
            }
            if (AllSame(password)) score -= 35;
            if (AllDigits(password) && length < 10) score -= 20;

            if (score < 0) score = 0;
            if (score > 100) score = 100;

            if (score < 35) levelKey = "pwd.weak";
            else if (score < 55) levelKey = "pwd.fair";
            else if (score < 75) levelKey = "pwd.good";
            else levelKey = "pwd.strong";
            return score;
        }

        private static bool AllSame(string value)
        {
            for (int i = 1; i < value.Length; i++) if (value[i] != value[0]) return false;
            return value.Length > 0;
        }

        private static bool AllDigits(string value)
        {
            foreach (char c in value) if (!char.IsDigit(c)) return false;
            return true;
        }
    }

    /// <summary>深色右键菜单配色。</summary>
    internal class DarkColorTable : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground { get { return Theme.Card; } }
        public override Color ImageMarginGradientBegin { get { return Theme.Card; } }
        public override Color ImageMarginGradientMiddle { get { return Theme.Card; } }
        public override Color ImageMarginGradientEnd { get { return Theme.Card; } }
        public override Color MenuBorder { get { return Theme.Border; } }
        public override Color MenuItemBorder { get { return Theme.Accent; } }
        public override Color MenuItemSelected { get { return Theme.AccentSoft; } }
        public override Color MenuItemSelectedGradientBegin { get { return Theme.AccentSoft; } }
        public override Color MenuItemSelectedGradientEnd { get { return Theme.AccentSoft; } }
        public override Color SeparatorDark { get { return Theme.BorderSoft; } }
        public override Color SeparatorLight { get { return Theme.Card; } }
    }

    /// <summary>处理结果详情窗口（可滚动、可复制）。</summary>
    internal sealed class ResultDialog : Form
    {
        public ResultDialog(string title, string summary, string detail)
        {
            Text = title;
            BackColor = Theme.Bg;
            ForeColor = Theme.Text;
            Font = Theme.Body;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(660, 420);
            MinimumSize = new Size(520, 320);
            MaximizeBox = false;
            MinimizeBox = false;
            ShowIcon = false;
            ShowInTaskbar = false;

            var header = new Label();
            header.Text = summary;
            header.Font = Theme.Heading;
            header.ForeColor = Theme.Text;
            header.AutoSize = false;
            header.BackColor = Theme.Bg;
            header.TextAlign = ContentAlignment.MiddleLeft;
            header.Dock = DockStyle.Top;
            header.Height = 44;
            header.Padding = new Padding(4, 0, 0, 0);

            var body = new TextBox();
            body.Multiline = true;
            body.ReadOnly = true;
            body.ScrollBars = ScrollBars.Both;
            body.WordWrap = false;
            body.BorderStyle = BorderStyle.None;
            body.BackColor = Theme.Card;
            body.ForeColor = Theme.Muted;
            body.Font = Theme.Mono;
            body.Dock = DockStyle.Fill;
            body.Text = string.IsNullOrEmpty(detail) ? L.T("result.empty") : detail;

            var card = new Panel();
            card.Dock = DockStyle.Fill;
            card.BackColor = Theme.Card;
            card.Padding = new Padding(12);
            card.Controls.Add(body);

            var footer = new Panel();
            footer.Dock = DockStyle.Bottom;
            footer.Height = 56;
            footer.BackColor = Theme.Bg;

            var copy = new FlatButton(L.T("common.copy"), BtnKind.Secondary);
            copy.Size = new Size(Math.Max(110, UiMetrics.ButtonWidth(this, copy.Text)), 34);
            copy.SurroundColor = Theme.Bg;
            copy.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            copy.Click += delegate
            {
                try { Clipboard.SetText(body.Text); } catch { }
                copy.Text = L.T("common.copied");
            };

            var close = new FlatButton(L.T("common.close"), BtnKind.Primary);
            close.Size = new Size(Math.Max(96, UiMetrics.ButtonWidth(this, close.Text)), 34);
            close.SurroundColor = Theme.Bg;
            close.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            close.Click += delegate { Close(); };

            footer.Controls.Add(copy);
            footer.Controls.Add(close);
            footer.Resize += delegate
            {
                close.SetBounds(footer.Width - close.Width - 6, 12, close.Width, close.Height);
                copy.SetBounds(footer.Width - close.Width - copy.Width - 14, 12, copy.Width, copy.Height);
            };

            var content = new Panel();
            content.Dock = DockStyle.Fill;
            content.Padding = new Padding(20, 8, 20, 0);
            content.BackColor = Theme.Bg;
            content.Controls.Add(card);

            var top = new Panel();
            top.Dock = DockStyle.Top;
            top.Height = 44;
            top.Padding = new Padding(20, 6, 20, 0);
            top.BackColor = Theme.Bg;
            top.Controls.Add(header);
            header.Dock = DockStyle.Fill;

            Controls.Add(content);
            Controls.Add(footer);
            Controls.Add(top);
        }
    }
}
