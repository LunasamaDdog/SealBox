using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using SealBox.Core;

namespace SealBox.Ui
{
    internal sealed class MainForm : Form
    {
        private readonly AppSettings _settings;
        private Panel _content;
        private Panel _sidebar;
        private NavItem[] _navItems;
        private UserControl[] _pages;
        private int _current;

        public MainForm()
        {
            _settings = AppSettings.Load();
            L.Set(_settings.Language);

            BackColor = Theme.Bg;
            ForeColor = Theme.Text;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(1180, 820);
            MinimumSize = new Size(1020, 740);
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96f, 96f);
            Font = Theme.Body;
            DoubleBuffered = true;
            KeyPreview = true;

            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
            catch { }

            BuildUi(0);

            try { TempCleaner.CleanStale(AppDomain.CurrentDomain.BaseDirectory, TimeSpan.FromHours(1)); }
            catch { }
        }

        internal AppSettings Settings { get { return _settings; } }

        private void BuildUi(int selectIndex)
        {
            SuspendLayout();
            try
            {
                if (_content != null)
                {
                    CloseMenus(_content);
                    Controls.Remove(_content);
                    _content.Dispose();
                    _content = null;
                }
                if (_sidebar != null) { Controls.Remove(_sidebar); _sidebar.Dispose(); _sidebar = null; }

                Text = string.IsNullOrEmpty(_settings.WindowTitle) ? L.T("app.title") : _settings.WindowTitle;

                _sidebar = new Panel();
                _sidebar.Dock = DockStyle.Left;
                _sidebar.Width = 228;
                _sidebar.BackColor = Theme.Sidebar;

                var brand = new Panel();
                brand.Dock = DockStyle.Top;
                brand.Height = 104;
                brand.BackColor = Theme.Sidebar;
                brand.Paint += BrandPaint;

                var navHost = new Panel();
                navHost.Dock = DockStyle.Top;
                navHost.Height = 5 * 46 + 10;
                navHost.BackColor = Theme.Sidebar;
                navHost.Padding = new Padding(0, 4, 0, 0);

                var footer = new Label();
                footer.Dock = DockStyle.Bottom;
                footer.Height = 62;
                footer.Text = L.F("app.footer", PageSettings.AppVersion());
                footer.Font = Theme.Small;
                footer.ForeColor = Theme.Faint;
                footer.TextAlign = ContentAlignment.MiddleCenter;
                footer.BackColor = Theme.Sidebar;

                _navItems = new NavItem[]
                {
                    new NavItem(L.T("nav.encrypt"), 0),
                    new NavItem(L.T("nav.decrypt"), 1),
                    new NavItem(L.T("nav.keys"), 2),
                    new NavItem(L.T("nav.settings"), 4),
                    new NavItem(L.T("nav.about"), 3)
                };

                for (int i = _navItems.Length - 1; i >= 0; i--)
                {
                    NavItem item = _navItems[i];
                    int index = i;
                    item.Dock = DockStyle.Top;
                    item.Margin = new Padding(0);
                    item.Click += delegate { SelectPage(index); };
                    navHost.Controls.Add(item);
                }

                _sidebar.Controls.Add(footer);
                _sidebar.Controls.Add(navHost);
                _sidebar.Controls.Add(brand);

                _content = new Panel();
                _content.Dock = DockStyle.Fill;
                _content.BackColor = Theme.Bg;
                _content.Padding = new Padding(24, 14, 24, 16);

                _pages = new UserControl[]
                {
                    new PageEncrypt(_settings),
                    new PageDecrypt(_settings),
                    new PageKeys(),
                    new PageSettings(_settings, ChangeLanguage, NotifySettingsChanged),
                    new PageAbout()
                };

                for (int i = 0; i < _pages.Length; i++)
                {
                    _pages[i].Dock = DockStyle.Fill;
                    _pages[i].Visible = false;
                    _content.Controls.Add(_pages[i]);
                }

                Controls.Add(_content);

                var divider = new Panel();
                divider.Dock = DockStyle.Left;
                divider.Width = 1;
                divider.BackColor = Theme.BorderSoft;
                Controls.Add(divider);

                Controls.Add(_sidebar);

                SelectPage(selectIndex);
            }
            finally
            {
                ResumeLayout(true);
            }
        }

        /// <summary>重建界面之前先把打开着的弹出菜单关掉，避免 ToolStrip 比宿主活得久导致「已释放对象」。</summary>
        private static void CloseMenus(Control root)
        {
            if (root == null) return;
            var dropdown = root as Dropdown;
            if (dropdown != null) dropdown.CloseMenu();
            foreach (Control child in root.Controls) CloseMenus(child);
        }

        private void BrandPaint(object sender, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Theme.Sidebar);
            g.SmoothingMode = SmoothingMode.AntiAlias;

            float scale = UiScale.For(this);
            int boxLeft = UiScale.S(this, 22);
            int boxTop = UiScale.S(this, 30);
            float boxSide = UiScale.F(this, 36f);

            var box = new RectangleF(boxLeft, boxTop, boxSide, boxSide);
            Theme.FillRound(g, box, UiScale.F(this, 11f), Theme.AccentSoft);
            IconPainter.Draw(g, 0, boxLeft + (int)(boxSide / 2f), boxTop + (int)(boxSide / 2f), Theme.Accent, scale);

            int textLeft = UiScale.S(this, 70);
            Theme.DrawText(g, L.T("app.brand"), Theme.Title, Theme.Text,
                           new Rectangle(textLeft, UiScale.S(this, 26), Math.Max(40, Width - textLeft - UiScale.S(this, 10)),
                                         Theme.Title.Height), Theme.LeftMiddle);
            Theme.DrawText(g, L.T("app.brandSub"), Theme.Small, Theme.Faint,
                           new Rectangle(textLeft, UiScale.S(this, 26) + Theme.Title.Height,
                                         Math.Max(40, Width - textLeft - UiScale.S(this, 10)), Theme.Small.Height),
                           Theme.LeftMiddle);
        }

        private void SelectPage(int index)
        {
            if (_pages == null || index < 0 || index >= _pages.Length) return;
            _current = index;

            for (int i = 0; i < _pages.Length; i++)
            {
                _pages[i].Visible = i == index;
                _navItems[i].Selected = i == index;
            }
            if (_pages[index].Visible) _pages[index].BringToFront();

            var container = _pages[index] as ContainerControl;
            if (container != null)
            {
                try { container.ActiveControl = null; } catch { }
            }
            _pages[index].Focus();
        }

        private void ChangeLanguage(Lang lang)
        {
            if (AnyTaskRunning())
            {
                MessageBox.Show(L.T("set.lang.busy"), L.T("set.title"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            _settings.Language = lang;
            _settings.Save();
            L.Set(lang);
            try
            {
                BuildUi(_current);
            }
            catch (Exception ex)
            {
                MessageBox.Show(L.T("err.generic").Replace("{0}", ex.Message), L.T("set.title"),
                                MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void NotifySettingsChanged()
        {
            if (_pages == null || _pages.Length == 0) return;
            var encrypt = _pages[0] as PageEncrypt;
            if (encrypt != null) encrypt.UpdateSummary();
        }

        private bool AnyTaskRunning()
        {
            if (_pages == null) return false;
            for (int i = 0; i < _pages.Length; i++)
            {
                var taskPage = _pages[i] as TaskPage;
                if (taskPage != null && taskPage.IsRunning) return true;
            }
            return false;
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (DispatchHotkey(keyData)) return true;
            return base.ProcessCmdKey(ref msg, keyData);
        }

        private bool DispatchHotkey(Keys keyData)
        {
            if (_pages == null || AnyTaskRunning()) return false;

            if (Matches("page1", keyData)) { SelectPage(0); return true; }
            if (Matches("page2", keyData)) { SelectPage(1); return true; }
            if (Matches("page3", keyData)) { SelectPage(2); return true; }
            if (Matches("page4", keyData)) { SelectPage(3); return true; }

            var active = _pages[_current] as TaskPage;
            if (active == null) return false;

            if (Matches("addFiles", keyData)) { active.TriggerAddFiles(); return true; }
            if (Matches("start", keyData)) { active.TriggerStart(); return true; }
            if (Matches("openFolder", keyData)) { active.TriggerOpenFolder(); return true; }
            return false;
        }

        private bool Matches(string action, Keys keyData)
        {
            if (keyData == Keys.None) return false;
            string text = _settings.GetHotkey(action);
            if (string.IsNullOrEmpty(text)) return false;
            Keys configured;
            if (!AppSettings.TryParseHotkey(text, out configured)) return false;
            return configured == keyData;
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (_settings.WarnOnClose && AnyTaskRunning())
            {
                DialogResult answer = MessageBox.Show(
                    L.T("set.warnClose.label"), L.T("set.title"),
                    MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                if (answer != DialogResult.Yes) { e.Cancel = true; return; }
            }

            try { _settings.Save(); } catch { }

            base.OnFormClosing(e);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            TryEnableDarkTitleBar();
        }

        private void TryEnableDarkTitleBar()
        {
            try
            {
                int value = 1;
                if (DwmSetWindowAttribute(Handle, 20, ref value, sizeof(int)) != 0)
                {
                    DwmSetWindowAttribute(Handle, 19, ref value, sizeof(int));
                }
            }
            catch { }
        }

        // ---------------------------------------------------------------- 自检钩子

        internal void ProbeShowPage(int index) { SelectPage(index); }

        internal Control ProbePage(int index) { return _pages[index]; }

        internal int ProbePageCount { get { return _pages == null ? 0 : _pages.Length; } }

        internal void ProbeChangeLanguage(Lang lang) { ChangeLanguage(lang); }

        [DllImport("dwmapi.dll", PreserveSig = true)]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
    }
}
