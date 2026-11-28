using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;
using SealBox.Core;

namespace SealBox.Ui
{
    internal enum BtnKind
    {
        Primary,
        Secondary,
        Ghost,
        Danger
    }

    /// <summary>圆角面板基类。</summary>
    internal class RoundedPanel : Panel
    {
        public float Radius = 12f;
        public Color FillColor = Theme.Card;
        public Color BorderColor = Theme.BorderSoft;
        public Color SurroundColor = Theme.Bg;
        public bool ShowBorder = true;

        public RoundedPanel()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Bg;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(SurroundColor);
            var rect = new RectangleF(0, 0, Width, Height);
            float radius = UiScale.F(this, Radius);
            if (Radius < 0.5f)
            {
                using (var brush = new SolidBrush(FillColor)) g.FillRectangle(brush, rect);
                if (ShowBorder)
                {
                    using (var pen = new Pen(BorderColor)) g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
                }
            }
            else
            {
                Theme.FillRound(g, rect, radius, FillColor);
                if (ShowBorder) Theme.StrokeRound(g, rect, radius, BorderColor, 1f);
            }
            base.OnPaint(e);
        }
    }

    /// <summary>圆角卡片（可带标题）。</summary>
    internal class Card : RoundedPanel
    {
        private string _title = string.Empty;

        public Card(string title)
        {
            _title = title ?? string.Empty;
            UpdateMetrics();
        }

        public string Title
        {
            get { return _title; }
            set { _title = value ?? string.Empty; UpdateMetrics(); Invalidate(); }
        }

        /// <summary>内边距按 DPI 重算（绝对重算，不会因为反复调用而累加）。</summary>
        private void UpdateMetrics()
        {
            int horizontal = UiScale.S(this, 20);
            int top = string.IsNullOrEmpty(_title)
                ? UiScale.S(this, 18)
                : UiScale.S(this, 12) + Theme.Heading.Height + UiScale.S(this, 10);
            var wanted = new Padding(horizontal, top, horizontal, UiScale.S(this, 18));
            if (Padding != wanted) Padding = wanted;
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            UpdateMetrics();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (!string.IsNullOrEmpty(_title))
            {
                int pad = UiScale.S(this, 20);
                int top = UiScale.S(this, 12);
                int height = Theme.Heading.Height;
                Theme.DrawText(e.Graphics, _title, Theme.Heading, Theme.Text,
                               new Rectangle(pad, top, Math.Max(10, Width - pad * 2), height), Theme.LeftMiddle);
            }
        }
    }

    /// <summary>自绘按钮。</summary>
    internal class FlatButton : Control
    {
        private bool _hover;
        private bool _down;
        private BtnKind _kind = BtnKind.Secondary;

        public FlatButton(string text, BtnKind kind = BtnKind.Secondary)
        {
            Text = text;
            _kind = kind;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Font = Theme.Button;
            Cursor = Cursors.Hand;
            Height = 34;
            Width = 96;
            TabStop = false;
        }

        public Color SurroundColor = Theme.Card;
        public float Radius = 8f;
        public ContentAlignment TextAlign = ContentAlignment.MiddleCenter;

        public BtnKind Kind
        {
            get { return _kind; }
            set { _kind = value; Invalidate(); }
        }

        public override string Text
        {
            get { return base.Text; }
            set { base.Text = value; Invalidate(); }
        }

        private int _preferredWidth = -1;
        private string _preferredText;

        /// <summary>按文字实测宽度汇报首选尺寸，供 TableLayoutPanel 的 AutoSize 列使用。</summary>
        public override Size GetPreferredSize(Size proposedSize)
        {
            if (_preferredText != Text)
            {
                _preferredWidth = UiMetrics.ButtonWidth(this, Text, Font);
                _preferredText = Text;
            }
            return new Size(_preferredWidth, Height > 0 ? Height : UiScale.S(this, 34));
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; _down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { _down = true; Invalidate(); } base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { _down = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(SurroundColor);
            var rect = new RectangleF(0, 0, Width, Height);

            Color fill;
            Color border = Color.Empty;
            Color fore;

            switch (_kind)
            {
                case BtnKind.Primary:
                    fill = _down ? Theme.Blend(Theme.Accent, Color.Black, 0.18)
                                : _hover ? Theme.AccentHover : Theme.Accent;
                    fore = Color.White;
                    break;

                case BtnKind.Danger:
                    fill = _down ? Theme.Blend(Theme.Danger, Color.Black, 0.18)
                                : _hover ? Theme.Blend(Theme.Danger, Color.White, 0.12) : Theme.Danger;
                    fore = Color.White;
                    break;

                case BtnKind.Ghost:
                    fill = _hover ? Theme.Input : SurroundColor;
                    fore = _hover ? Theme.Text : Theme.Muted;
                    break;

                default:
                    fill = _down ? Theme.Blend(Theme.Input, Color.Black, 0.20)
                                : _hover ? Theme.InputHover : Theme.Input;
                    border = _hover ? Theme.Border : Theme.BorderSoft;
                    fore = Theme.Text;
                    break;
            }

            if (!Enabled)
            {
                fill = Theme.Blend(SurroundColor, fill, 0.35);
                fore = Theme.Blend(SurroundColor, fore, 0.35);
                border = Theme.Blend(SurroundColor, Theme.BorderSoft, 0.30);
            }

            float buttonRadius = UiScale.F(this, Radius);
            Theme.FillRound(g, rect, buttonRadius, fill);
            if (border != Color.Empty)
            {
                Theme.StrokeRound(g, rect, buttonRadius, border, 1f);
            }

            TextFormatFlags flags;
            int pad = UiScale.S(this, 12);
            switch (TextAlign)
            {
                case ContentAlignment.MiddleLeft:
                    flags = Theme.LeftMiddle;
                    break;
                case ContentAlignment.MiddleRight:
                    flags = Theme.RightMiddle;
                    break;
                default:
                    flags = Theme.CenterMiddle;
                    break;
            }
            Theme.DrawText(g, Text, Font, fore, new Rectangle(pad, 0, Math.Max(4, Width - pad * 2), Height), flags);
        }
    }

    /// <summary>圆角输入框。</summary>
    internal class UiText : Panel
    {
        private readonly TextBox _box;
        private bool _readOnly;
        private bool _password;

        public UiText(string text = "")
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Card;
            Height = 36;

            _box = new TextBox();
            _box.BorderStyle = BorderStyle.None;
            _box.BackColor = Theme.Input;
            _box.ForeColor = Theme.Text;
            _box.Font = Theme.Body;
            _box.Text = text ?? string.Empty;
            _box.TextChanged += delegate { OnValueChanged(); };
            _box.GotFocus += delegate { Invalidate(); };
            _box.LostFocus += delegate { Invalidate(); };
            Controls.Add(_box);
        }

        public Color SurroundColor
        {
            get { return BackColor; }
            set { BackColor = value; _box.BackColor = Theme.Input; Invalidate(); }
        }

        public string Value
        {
            get { return _box.Text; }
            set { _box.Text = value ?? string.Empty; }
        }

        public bool IsPassword
        {
            get { return _password; }
            set { _password = value; _box.UseSystemPasswordChar = value; Invalidate(); }
        }

        public bool IsReadOnly
        {
            get { return _readOnly; }
            set
            {
                _readOnly = value;
                _box.ReadOnly = value;
                _box.ForeColor = value ? Theme.Muted : Theme.Text;
                Invalidate();
            }
        }

        public bool RevealPassword
        {
            set { _box.UseSystemPasswordChar = _password && !value; }
        }

        public event EventHandler ValueChanged;

        private void OnValueChanged()
        {
            EventHandler handler = ValueChanged;
            if (handler != null) handler(this, EventArgs.Empty);
        }

        public void FocusInput()
        {
            _box.Focus();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            LayoutBox();
        }

        protected override void OnLayout(LayoutEventArgs levent)
        {
            base.OnLayout(levent);
            LayoutBox();
        }

        private void LayoutBox()
        {
            if (_box == null) return;
            int height = _box.PreferredHeight;
            _box.SetBounds(UiScale.S(this, 12), Math.Max(0, (Height - height) / 2),
                           Math.Max(10, Width - UiScale.S(this, 24)), height);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(BackColor);
            var rect = new RectangleF(0, 0, Width, Height);
            Color fill = _readOnly ? Theme.Blend(Theme.Input, Theme.Card, 0.35) : Theme.Input;
            Color border = _box.Focused ? Theme.Accent : Theme.BorderSoft;
            float textRadius = UiScale.F(this, 8f);
            Theme.FillRound(g, rect, textRadius, fill);
            Theme.StrokeRound(g, rect, textRadius, border, 1f);
        }
    }

    /// <summary>进度条。</summary>
    internal class ProgressDark : Control
    {
        private double _value;

        public ProgressDark()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Card;
            Height = 8;
        }

        public double Value
        {
            get { return _value; }
            set
            {
                double v = value;
                if (v < 0) v = 0;
                if (v > 1) v = 1;
                if (Math.Abs(v - _value) < 0.0005) return;
                _value = v;
                Invalidate();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(BackColor);
            float h = Math.Min(Height, UiScale.F(this, 8f));
            float y = (Height - h) / 2f;
            var track = new RectangleF(0, y, Width, h);
            Theme.FillRound(g, track, h / 2f, Theme.Input);
            if (_value > 0.001)
            {
                float w = (float)(Width * _value);
                if (w < h) w = h;
                if (w > Width) w = Width;
                var fill = new RectangleF(0, y, w, h);
                Theme.FillRound(g, fill, h / 2f, _value >= 0.999 ? Theme.Success : Theme.Accent);
            }
        }
    }

    /// <summary>自绘复选框。</summary>
    internal class CheckDark : Control
    {
        private bool _checked;
        private bool _hover;
        private string _caption = string.Empty;

        public CheckDark(string caption, bool initial)
        {
            _caption = caption ?? string.Empty;
            _checked = initial;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Font = Theme.Body;
            Cursor = Cursors.Hand;
            Height = 24;
            UpdateWidth();
        }

        public string Caption { get { return _caption; } set { _caption = value ?? string.Empty; UpdateWidth(); Invalidate(); } }

        public bool Checked
        {
            get { return _checked; }
            set { if (_checked != value) { _checked = value; Invalidate(); OnCheckedChanged(); } }
        }

        public Color SurroundColor = Theme.Card;

        public event EventHandler CheckedChanged;

        private void OnCheckedChanged()
        {
            EventHandler handler = CheckedChanged;
            if (handler != null) handler(this, EventArgs.Empty);
        }

        private void UpdateWidth()
        {
            int textWidth = TextRenderer.MeasureText(_caption, Font).Width;
            Width = 18 + 8 + textWidth + 6;
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && Enabled)
            {
                Checked = !Checked;
            }
            base.OnMouseUp(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(SurroundColor);

            float side = UiScale.F(this, 16f);
            var box = new RectangleF(0.5f, (Height - side) / 2f, side, side);
            Color fill = _checked ? Theme.Accent : (_hover ? Theme.InputHover : Theme.Input);
            float boxRadius = UiScale.F(this, 4.5f);
            Theme.FillRound(g, box, boxRadius, fill);
            Theme.StrokeRound(g, box, boxRadius, _checked ? Theme.Accent : Theme.Border, 1f);

            if (_checked)
            {
                using (var pen = new Pen(Color.White, UiScale.F(this, 1.8f)))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.DrawLines(pen, new[]
                    {
                        new PointF(box.X + side * 0.24f, box.Y + side * 0.53f),
                        new PointF(box.X + side * 0.43f, box.Y + side * 0.71f),
                        new PointF(box.X + side * 0.76f, box.Y + side * 0.30f)
                    });
                }
            }

            Color fore = Enabled ? Theme.Text : Theme.Faint;
            int textLeft = UiScale.S(this, 26);
            Theme.DrawText(g, _caption, Font, fore,
                           new Rectangle(textLeft, 0, Math.Max(10, Width - textLeft), Height), Theme.LeftMiddle);
        }
    }

    /// <summary>左侧导航项。</summary>
    internal class NavItem : Control
    {
        private bool _selected;
        private bool _hover;
        private int _icon;

        public NavItem(string text, int icon)
        {
            Text = text;
            _icon = icon;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Font = Theme.Body;
            Cursor = Cursors.Hand;
            Height = 42;
            BackColor = Theme.Sidebar;
        }

        public bool Selected
        {
            get { return _selected; }
            set { if (_selected != value) { _selected = value; Invalidate(); } }
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Theme.Sidebar);

            int inset = UiScale.S(this, 10);
            var rect = new RectangleF(inset, 1, Math.Max(10, Width - inset * 2), Height - 2);
            float navRadius = UiScale.F(this, 9f);
            if (_selected)
            {
                Theme.FillRound(g, rect, navRadius, Theme.AccentSoft);
            }
            else if (_hover)
            {
                Theme.FillRound(g, rect, navRadius, Theme.Input);
            }

            Color fore = _selected ? Theme.Text : (_hover ? Theme.Text : Theme.Muted);
            IconPainter.Draw(g, _icon, UiScale.S(this, 24), Height / 2,
                             _selected ? Theme.Accent : (fore == Theme.Text ? Theme.Muted : Theme.Faint),
                             UiScale.For(this));

            int textLeft = UiScale.S(this, 46);
            Theme.DrawText(g, Text, Font, fore,
                           new Rectangle(textLeft, 0, Math.Max(10, Width - textLeft - inset), Height), Theme.LeftMiddle);
        }
    }

    /// <summary>简洁线性图标。</summary>
    internal static class IconPainter
    {
        public static void Draw(Graphics g, int icon, int x, int y, Color color)
        {
            Draw(g, icon, x, y, color, 1f);
        }

        /// <summary>scale 让图标随 DPI 放大（24px 的设计尺寸在高分屏上不能还是 24px）。</summary>
        public static void Draw(Graphics g, int icon, int x, int y, Color color, float scale)
        {
            if (scale <= 0f) scale = 1f;

            SmoothingMode old = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            GraphicsState state = g.Save();
            g.TranslateTransform(x, y);
            g.ScaleTransform(scale, scale);

            using (var pen = new Pen(color, 1.6f))
            {
                switch (icon)
                {
                    case 0: // 锁
                        g.DrawRectangle(pen, -7, -1, 14, 10);
                        g.DrawArc(pen, -5, -9, 10, 12, 180, 180);
                        break;
                    case 1: // 开锁（钥匙孔）
                        g.DrawRectangle(pen, -7, -1, 14, 10);
                        g.DrawArc(pen, -2, -10, 10, 13, 150, 200);
                        g.DrawLine(pen, 0, 1, 0, 5);
                        break;
                    case 2: // 钥匙
                        g.DrawEllipse(pen, -8, -5, 7, 7);
                        g.DrawLine(pen, -1, -1, 8, 8);
                        g.DrawLine(pen, 4, 4, 7, 1);
                        g.DrawLine(pen, 6, 6, 9, 3);
                        break;
                    case 3: // 信息
                        g.DrawEllipse(pen, -8, -8, 16, 16);
                        g.DrawLine(pen, 0, -3, 0, 5);
                        g.FillEllipse(new SolidBrush(color), -1, -6.5f, 2.2f, 2.2f);
                        break;
                    case 4: // 设置（滑杆）
                        g.DrawLine(pen, -8, -4, 8, -4);
                        g.DrawLine(pen, -8, 4, 8, 4);
                        g.FillEllipse(new SolidBrush(color), -4, -6.5f, 5f, 5f);
                        g.FillEllipse(new SolidBrush(color), 2, 1.5f, 5f, 5f);
                        break;
                    case 9: // 文件
                        g.DrawRectangle(pen, -6, -8, 12, 16);
                        g.DrawLine(pen, -3, -3, 3, -3);
                        g.DrawLine(pen, -3, 1, 3, 1);
                        break;
                }
            }

            g.Restore(state);
            g.SmoothingMode = old;
        }
    }

    /// <summary>文件列表中的一行。</summary>
    internal class FileRow : Panel
    {
        private readonly Label _name;
        private readonly Label _size;
        private readonly FlatButton _remove;
        private bool _hover;

        public FileRow(string path)
        {
            FilePath = path;
            BackColor = Theme.Card;
            Height = 44;

            _name = new Label();
            _name.AutoEllipsis = true;
            _name.TextAlign = ContentAlignment.MiddleLeft;
            _name.ForeColor = Theme.Text;
            _name.Font = Theme.Body;
            _name.Text = Path.GetFileName(path);
            _name.BackColor = Color.Transparent;

            _size = new Label();
            _size.TextAlign = ContentAlignment.MiddleRight;
            _size.ForeColor = Theme.Muted;
            _size.Font = Theme.Small;
            try { _size.Text = NameUtil.FormatSize(new FileInfo(path).Length); }
            catch { _size.Text = "-"; }
            _size.BackColor = Color.Transparent;

            _remove = new FlatButton("✕", BtnKind.Ghost);
            _remove.Font = Theme.Body;
            _remove.Cursor = Cursors.Hand;
            _remove.Click += delegate { OnRemoveRequested(); };

            Controls.Add(_name);
            Controls.Add(_size);
            Controls.Add(_remove);
            LayoutChildren();
        }

        public string FilePath { get; private set; }

        public event EventHandler RemoveRequested;

        private void OnRemoveRequested()
        {
            EventHandler handler = RemoveRequested;
            if (handler != null) handler(this, EventArgs.Empty);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            LayoutChildren();
        }

        private void LayoutChildren()
        {
            if (_name == null) return;
            int removeSize = UiScale.S(this, 26);
            if (removeSize > Height - 4) removeSize = Math.Max(12, Height - 4);
            int sizeColumn = UiScale.S(this, 150);
            int nameLeft = UiScale.S(this, 46);
            int gap = UiScale.S(this, 10);

            _remove.SetBounds(Width - removeSize - gap, (Height - removeSize) / 2, removeSize, removeSize);
            _size.SetBounds(Width - sizeColumn - UiScale.S(this, 50), 0, sizeColumn, Height);
            _name.SetBounds(nameLeft, 0, Math.Max(UiScale.S(this, 20), Width - nameLeft - sizeColumn - UiScale.S(this, 60)), Height);
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(_hover ? Theme.Input : Theme.Card);
            IconPainter.Draw(g, 9, UiScale.S(this, 24), Height / 2, Theme.Muted, UiScale.For(this));
            using (var pen = new Pen(Theme.BorderSoft))
            {
                g.DrawLine(pen, UiScale.S(this, 46), Height - 1, Width - UiScale.S(this, 20), Height - 1);
            }
        }
    }

    /// <summary>可选文件列表卡片（支持拖放）。</summary>
    internal class FileListCard : RoundedPanel
    {
        private readonly List<string> _files = new List<string>();
        private readonly TableLayoutPanel _rows;
        private readonly Panel _scroll;
        private readonly Label _empty;
        private readonly Label _counter;
        private readonly FlatButton _add;
        private readonly FlatButton _clear;

        public FileListCard()
        {
            Padding = new Padding(0);
            Radius = 0f;
            ShowBorder = true;
            BorderColor = Theme.BorderSoft;
            AllowDrop = true;

            var toolbar = new TableLayoutPanel();
            toolbar.Dock = DockStyle.Top;
            toolbar.Height = 48;
            toolbar.BackColor = Theme.Card;
            toolbar.ColumnCount = 4;
            toolbar.RowCount = 1;
            toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Math.Max(UiScale.S(this, 66), UiMetrics.ButtonWidth(this, L.T("common.clear")) + UiScale.S(this, 10))));
            toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Math.Max(UiScale.S(this, 96), UiMetrics.ButtonWidth(this, L.T("common.addFiles")) + UiScale.S(this, 16))));
            toolbar.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            var title = new Label();
            title.Text = L.T("common.file");
            title.Font = Theme.Heading;
            title.ForeColor = Theme.Text;
            title.AutoSize = false;
            title.TextAlign = ContentAlignment.MiddleLeft;
            title.BackColor = Color.Transparent;

            _counter = new Label();
            _counter.Font = Theme.Small;
            _counter.ForeColor = Theme.Muted;
            _counter.AutoSize = false;
            _counter.TextAlign = ContentAlignment.MiddleLeft;
            _counter.BackColor = Color.Transparent;

            _clear = new FlatButton(L.T("common.clear"), BtnKind.Ghost);
            _clear.Width = 62;
            _clear.Height = 30;
            _clear.Click += delegate { Clear(); };

            _add = new FlatButton(L.T("common.addFiles"), BtnKind.Secondary);
            _add.Width = 92;
            _add.Height = 30;
            _add.Click += delegate { Browse(); };

            // 标题列用 AutoSize：中英文标题宽度不同，写死列宽会把「文件」裁掉
            title.AutoSize = true;
            title.Dock = DockStyle.None;
            title.Margin = new Padding(20, 0, 12, 0);
            title.TextAlign = ContentAlignment.MiddleLeft;
            _counter.Dock = DockStyle.Fill;
            _counter.Margin = new Padding(0);
            _clear.Dock = DockStyle.Fill;
            _clear.Margin = new Padding(0, 8, 8, 8);
            _add.Dock = DockStyle.Fill;
            _add.Margin = new Padding(0, 8, 12, 8);

            toolbar.Controls.Add(title, 0, 0);
            toolbar.Controls.Add(_counter, 1, 0);
            toolbar.Controls.Add(_clear, 2, 0);
            toolbar.Controls.Add(_add, 3, 0);

            var divider = new Panel();
            divider.Dock = DockStyle.Top;
            divider.Height = 1;
            divider.BackColor = Theme.BorderSoft;

            _scroll = new Panel();
            _scroll.Dock = DockStyle.Fill;
            _scroll.AutoScroll = true;
            _scroll.BackColor = Theme.Card;

            _empty = new Label();
            _empty.Dock = DockStyle.Fill;
            _empty.Text = L.T("common.noFiles");
            _empty.TextAlign = ContentAlignment.MiddleCenter;
            _empty.ForeColor = Theme.Faint;
            _empty.Font = Theme.Body;
            _empty.BackColor = Theme.Card;

            _rows = new TableLayoutPanel();
            _rows.Dock = DockStyle.Top;
            _rows.ColumnCount = 1;
            _rows.RowCount = 0;
            _rows.AutoSize = true;
            _rows.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            _rows.BackColor = Theme.Card;
            _rows.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));

            _scroll.Controls.Add(_empty);
            _scroll.Controls.Add(_rows);

            Controls.Add(_scroll);
            Controls.Add(divider);
            Controls.Add(toolbar);

            DragEnter += OnDragEnterHandler;
            DragDrop += OnDragDropHandler;
            _scroll.AllowDrop = true;
            _scroll.DragEnter += OnDragEnterHandler;
            _scroll.DragDrop += OnDragDropHandler;
            _empty.AllowDrop = true;
            _empty.DragEnter += OnDragEnterHandler;
            _empty.DragDrop += OnDragDropHandler;

            UpdateState();
        }

        public string AddButtonText
        {
            get { return _add.Text; }
            set { _add.Text = value; }
        }

        public string EmptyText
        {
            get { return _empty.Text; }
            set { _empty.Text = value; }
        }

        public IList<string> Files { get { return _files.AsReadOnly(); } }

        public event EventHandler FilesChanged;

        private void OnFilesChanged()
        {
            EventHandler handler = FilesChanged;
            if (handler != null) handler(this, EventArgs.Empty);
        }

        private void OnDragEnterHandler(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop) && Enabled)
            {
                e.Effect = DragDropEffects.Copy;
            }
        }

        private void OnDragDropHandler(object sender, DragEventArgs e)
        {
            string[] paths = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (paths != null) AddPaths(paths);
        }

        internal void BrowseForFiles()
        {
            Browse();
        }

        private void Browse()
        {
            using (var dialog = new OpenFileDialog())
            {
                dialog.Title = L.T("dlg.openFiles");
                dialog.Filter = L.T("dlg.filterAll");
                dialog.Multiselect = true;
                if (dialog.ShowDialog(FindForm()) == DialogResult.OK)
                {
                    AddPaths(dialog.FileNames);
                }
            }
        }

        /// <summary>加入文件；文件夹会被展开为其内部所有文件。</summary>
        public void AddPaths(IEnumerable<string> paths)
        {
            var seen = new HashSet<string>(_files, StringComparer.OrdinalIgnoreCase);
            int added = 0;
            foreach (string path in paths)
            {
                if (string.IsNullOrEmpty(path)) continue;
                try
                {
                    if (Directory.Exists(path))
                    {
                        foreach (string file in Directory.GetFiles(path, "*", SearchOption.AllDirectories))
                        {
                            if (file.EndsWith(".part-", StringComparison.OrdinalIgnoreCase)) continue;
                            if (_files.Count >= 2000) break;
                            if (seen.Add(file)) { _files.Add(file); added++; }
                        }
                    }
                    else if (File.Exists(path))
                    {
                        if (_files.Count >= 2000) break;
                        if (seen.Add(path)) { _files.Add(path); added++; }
                    }
                }
                catch (Exception)
                {
                    // 单个文件读不到就跳过
                }
            }

            if (added > 0)
            {
                Rebuild();
                OnFilesChanged();
            }
        }

        public void Clear()
        {
            if (_files.Count == 0) return;
            _files.Clear();
            Rebuild();
            OnFilesChanged();
        }

        public void Remove(string path)
        {
            if (_files.Remove(path))
            {
                Rebuild();
                OnFilesChanged();
            }
        }

        private void Rebuild()
        {
            _rows.SuspendLayout();
            _rows.Controls.Clear();
            _rows.RowStyles.Clear();
            _rows.RowCount = 0;

            for (int i = 0; i < _files.Count; i++)
            {
                var row = new FileRow(_files[i]);
                row.Dock = DockStyle.Fill;
                row.Margin = new Padding(0);
                row.RemoveRequested += delegate(object sender, EventArgs args)
                {
                    Remove(((FileRow)sender).FilePath);
                };
                _rows.RowCount++;
                _rows.RowStyles.Add(new RowStyle(SizeType.Absolute, 44f));
                _rows.Controls.Add(row, 0, i);
            }

            _rows.ResumeLayout();
            UpdateState();
        }

        private void UpdateState()
        {
            _empty.Visible = _files.Count == 0;
            _counter.Text = _files.Count == 0 ? L.T("common.noFiles") : L.F("common.fileCount", _files.Count);
        }
    }
}
