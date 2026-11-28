using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using SealBox.Core;

namespace SealBox.Ui
{
    /// <summary>
    /// 设置页：语言、性能与安全、行为、快捷键。
    /// 全部用 TableLayoutPanel 行布局，避免绝对定位在高 DPI 下错位。
    /// </summary>
    internal sealed class PageSettings : UserControl
    {
        private readonly AppSettings _settings;
        private readonly Action<Lang> _changeLanguage;
        private readonly Action _settingsChanged;

        private readonly Dropdown _language;
        private readonly Dropdown _iterations;
        private readonly Dropdown _masking;
        private readonly Dropdown _chunk;
        private readonly Dropdown _disguise;
        private readonly CheckDark _restoreTime;
        private readonly CheckDark _remember;
        private readonly CheckDark _warnClose;
        private readonly CheckDark _weakWarn;
        private readonly CheckDark _partial;
        private readonly Dictionary<string, HotkeyBox> _hotkeys = new Dictionary<string, HotkeyBox>();
        private readonly Label _status;

        private Control[] _cards;
        private TableLayoutPanel[] _grids;

        private const int RowHeight = 46;
        private const int CheckHeight = 32;

        public PageSettings(AppSettings settings, Action<Lang> changeLanguage, Action settingsChanged)
        {
            _settings = settings;
            _changeLanguage = changeLanguage;
            _settingsChanged = settingsChanged;

            BackColor = Theme.Bg;
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96f, 96f);

            var root = new TableLayoutPanel();
            root.Dock = DockStyle.Fill;
            root.ColumnCount = 1;
            root.RowCount = 3;
            root.BackColor = Theme.Bg;
            root.Margin = new Padding(0);
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, TaskPage.HeaderHeight));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, Theme.Small.Height + 10));

            // ---- 标题
            var header = new Panel();
            header.Dock = DockStyle.Fill;
            header.BackColor = Theme.Bg;
            header.Margin = new Padding(0);

            UiHeader.Build(header, L.T("set.title"), L.T("set.subtitle"));


            // ---- 滚动容器
            var scroll = new Panel();
            scroll.Dock = DockStyle.Fill;
            scroll.AutoScroll = true;
            scroll.BackColor = Theme.Bg;
            scroll.Margin = new Padding(0);

            var stack = new TableLayoutPanel();
            stack.Dock = DockStyle.Top;
            stack.ColumnCount = 1;
            stack.AutoSize = false;
            stack.BackColor = Theme.Bg;
            stack.Margin = new Padding(0);
            stack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            scroll.Controls.Add(stack);

            // ================================================= 语言
            var langGrid = NewGrid(RowHeight, 40);
            var langCard = NewCard("set.lang.section", langGrid);

            _language = new Dropdown();
            _language.SurroundColor = Theme.Card;
            var langItems = new List<KeyValuePair<object, string>>();
            for (int i = 0; i < L.All.Length; i++)
            {
                langItems.Add(new KeyValuePair<object, string>(L.All[i], L.Display(L.All[i])));
            }
            _language.SetItems(langItems);
            _language.SelectValue(L.Current);
            _language.SelectionChanged += delegate
            {
                var lang = (Lang)_language.SelectedValue;
                if (lang == L.Current) return;
                _settings.Language = lang;
                _settings.Save();
                // 延迟到本轮消息处理完（下拉菜单关闭）之后再重建界面
                Form owner = FindForm();
                if (_changeLanguage == null) return;
                if (owner != null && owner.IsHandleCreated)
                {
                    owner.BeginInvoke((Action)delegate { _changeLanguage(lang); });
                }
                else
                {
                    _changeLanguage(lang);
                }
            };

            langGrid.Controls.Add(NewRow(L.T("set.lang.label"), _language), 0, 0);
            langGrid.Controls.Add(NewNote(L.T("set.lang.note")), 0, 1);

            // ================================================= 性能与安全
            var perfGrid = NewGrid(RowHeight, RowHeight, RowHeight, RowHeight, CheckHeight, 46);
            var perfCard = NewCard("set.perf.section", perfGrid);

            _iterations = AddDropdown(perfGrid, 0, L.T("set.iter.label"),
                new object[] { 600000, 1200000, 2400000 },
                new string[] { L.T("set.iter.normal"), L.T("set.iter.high"), L.T("set.iter.max") },
                ClampIterations(_settings.Iterations),
                delegate (object value) { _settings.Iterations = (int)value; Save(); });

            _masking = AddDropdown(perfGrid, 1, L.T("set.mask.label"),
                new object[] { SizeMasking.MiB1, SizeMasking.MiB4, SizeMasking.MiB16, SizeMasking.Pow2, SizeMasking.None },
                new string[]
                {
                    L.T("set.mask.1m"), L.T("set.mask.4m"), L.T("set.mask.16m"),
                    L.T("set.mask.pow2"), L.T("set.mask.none")
                },
                _settings.Masking,
                delegate (object value) { _settings.Masking = (SizeMasking)value; Save(); });

            _chunk = AddDropdown(perfGrid, 2, L.T("set.chunk.label"),
                new object[] { 65536, 131072, 262144, 524288, 1048576, 2097152 },
                new string[] { "64 KB", "128 KB", "256 KB", "512 KB", "1 MB", "2 MB" },
                ClampChunk(_settings.ChunkSize),
                delegate (object value) { _settings.ChunkSize = (int)value; Save(); });

            _disguise = AddDropdown(perfGrid, 3, L.T("set.disguise.label"),
                new object[] { TimestampDisguise.Now, TimestampDisguise.Fixed, TimestampDisguise.Random },
                new string[] { L.T("set.disguise.now"), L.T("set.disguise.fixed"), L.T("set.disguise.random") },
                _settings.Disguise,
                delegate (object value) { _settings.Disguise = (TimestampDisguise)value; Save(); });

            _restoreTime = new CheckDark(L.T("set.restore.label"), _settings.RestoreTimestamp);
            _restoreTime.SurroundColor = Theme.Card;
            _restoreTime.Dock = DockStyle.Fill;
            _restoreTime.CheckedChanged += delegate
            {
                _settings.RestoreTimestamp = _restoreTime.Checked;
                Save();
            };
            perfGrid.Controls.Add(_restoreTime, 0, 4);
            perfGrid.Controls.Add(NewNote(L.T("set.iter.note") + "  " + L.T("set.mask.note") + "  " + L.T("set.chunk.note")), 0, 5);

            // ================================================= 行为
            var behaviorGrid = NewGrid(CheckHeight, CheckHeight, CheckHeight, CheckHeight);
            var behaviorCard = NewCard("set.behavior.section", behaviorGrid);

            _remember = NewCheck(L.T("set.remember.label"), _settings.RememberLast,
                delegate (bool value) { _settings.RememberLast = value; Save(); });
            _warnClose = NewCheck(L.T("set.warnClose.label"), _settings.WarnOnClose,
                delegate (bool value) { _settings.WarnOnClose = value; Save(); });
            _weakWarn = NewCheck(L.T("set.weakWarn.label"), _settings.WeakPasswordWarn,
                delegate (bool value) { _settings.WeakPasswordWarn = value; Save(); });

            _partial = NewCheck(L.T("set.partial.label"), _settings.AllowPartialRecovery,
                delegate (bool value) { _settings.AllowPartialRecovery = value; Save(); });

            behaviorGrid.Controls.Add(_remember, 0, 0);
            behaviorGrid.Controls.Add(_warnClose, 0, 1);
            behaviorGrid.Controls.Add(_weakWarn, 0, 2);
            behaviorGrid.Controls.Add(_partial, 0, 3);

            // ================================================= 快捷键
            int hotkeyRows = AppSettings.HotkeyActions.Length;
            var rowHeights = new int[hotkeyRows + 2];
            for (int i = 0; i < hotkeyRows; i++) rowHeights[i] = 40;
            rowHeights[hotkeyRows] = 30;
            rowHeights[hotkeyRows + 1] = 44;

            var hotkeyGrid = NewGrid(rowHeights);
            var hotkeyCard = NewCard("set.hotkey.section", hotkeyGrid);

            for (int i = 0; i < hotkeyRows; i++)
            {
                string action = AppSettings.HotkeyActions[i];
                var box = new HotkeyBox();
                box.SurroundColor = Theme.Card;

                Keys parsed;
                box.Hotkey = AppSettings.TryParseHotkey(_settings.GetHotkey(action), out parsed) ? parsed : Keys.None;
                box.HotkeyChanged += delegate { ApplyHotkey(action, box); };

                hotkeyGrid.Controls.Add(NewRow(L.T("set.hotkey." + action), box), 0, i);
                _hotkeys[action] = box;
            }

            hotkeyGrid.Controls.Add(NewNote(L.T("set.hotkey.note")), 0, hotkeyRows);

            var resetHotkeys = new FlatButton(L.T("common.reset"), BtnKind.Secondary);
            resetHotkeys.SurroundColor = Theme.Card;
            resetHotkeys.Dock = DockStyle.Fill;
            resetHotkeys.Margin = new Padding(0, 6, 8, 6);
            resetHotkeys.Click += delegate
            {
                _settings.ResetHotkeys();
                foreach (KeyValuePair<string, HotkeyBox> pair in _hotkeys)
                {
                    Keys old;
                    pair.Value.Hotkey = AppSettings.TryParseHotkey(_settings.GetHotkey(pair.Key), out old) ? old : Keys.None;
                    pair.Value.Invalidate();
                }
                Save();
            };
            hotkeyGrid.Controls.Add(ButtonHost(resetHotkeys, Math.Max(UiScale.S(this, 130), UiMetrics.ButtonWidth(this, resetHotkeys.Text))), 0, hotkeyRows + 1);

            // ================================================= 关于
            var aboutGrid = NewGrid(RowHeight, 48);
            var aboutCard = NewCard("set.about.section", aboutGrid);

            var version = new Label();
            version.Text = L.F("app.version", AppVersion(), SealBox.Core.Container.FormatVersion);
            version.Font = Theme.Body;
            version.ForeColor = Theme.Muted;
            version.AutoSize = false;
            version.BackColor = Theme.Card;
            version.Dock = DockStyle.Fill;
            version.TextAlign = ContentAlignment.MiddleLeft;
            aboutGrid.Controls.Add(version, 0, 0);

            var resetAll = new FlatButton(L.T("set.reset"), BtnKind.Secondary);
            resetAll.SurroundColor = Theme.Card;
            resetAll.Dock = DockStyle.Fill;
            resetAll.Margin = new Padding(0, 6, 8, 6);
            resetAll.Click += delegate { ResetAll(); };
            aboutGrid.Controls.Add(ButtonHost(resetAll, Math.Max(UiScale.S(this, 170), UiMetrics.ButtonWidth(this, resetAll.Text))), 0, 1);

            // ---- 装配
            _cards = new Control[] { langCard, perfCard, behaviorCard, hotkeyCard, aboutCard };
            _grids = new TableLayoutPanel[] { langGrid, perfGrid, behaviorGrid, hotkeyGrid, aboutGrid };
            var cards = _cards;
            stack.RowCount = cards.Length;
            int totalHeight = 0;
            for (int i = 0; i < cards.Length; i++)
            {
                int rowHeight = cards[i].Height + 12;
                stack.RowStyles.Add(new RowStyle(SizeType.Absolute, rowHeight));
                stack.Controls.Add(cards[i], 0, i);
                totalHeight += rowHeight;
            }
            stack.Height = totalHeight;


            _status = new Label();
            _status.Font = Theme.Small;
            _status.ForeColor = Theme.Success;
            _status.AutoSize = false;
            _status.BackColor = Theme.Bg;
            _status.TextAlign = ContentAlignment.MiddleLeft;
            _status.Dock = DockStyle.Fill;
            _status.Margin = new Padding(2, 0, 0, 0);

            root.Controls.Add(header, 0, 0);
            root.Controls.Add(scroll, 0, 1);
            root.Controls.Add(_status, 0, 2);

            Controls.Add(root);
        }

        /// <summary>供界面自检使用。</summary>
        internal Dropdown ProbeLanguageDropdown { get { return _language; } }

        internal static string AppVersion()
        {
            try
            {
                Version v = typeof(PageSettings).Assembly.GetName().Version;
                return v.Major + "." + v.Minor + "." + v.Build;
            }
            catch { return "1.1.0"; }
        }

        // ---------------------------------------------------------------- 布局辅助


        private static TableLayoutPanel NewGrid(params int[] rowHeights)
        {
            var grid = new TableLayoutPanel();
            grid.Dock = DockStyle.Fill;
            grid.ColumnCount = 1;
            grid.RowCount = rowHeights.Length;
            grid.BackColor = Theme.Card;
            grid.Margin = new Padding(0);
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            for (int i = 0; i < rowHeights.Length; i++)
            {
                grid.RowStyles.Add(new RowStyle(SizeType.Absolute, rowHeights[i]));
            }
            return grid;
        }

        private static Card NewCard(string titleKey, TableLayoutPanel grid)
        {
            var card = new Card(L.T(titleKey));
            card.Dock = DockStyle.Top;
            card.SurroundColor = Theme.Bg;
            card.Margin = new Padding(0);
            card.Height = CardHeight(card, grid);
            card.Controls.Add(grid);
            return card;
        }

        private static int CardHeight(Card card, TableLayoutPanel grid)
        {
            int total = 0;
            foreach (RowStyle style in grid.RowStyles) total += (int)style.Height;
            return card.Padding.Top + card.Padding.Bottom + total + 2;
        }

        private static Control NewRow(string label, Control control)
        {
            var row = new TableLayoutPanel();
            row.Dock = DockStyle.Fill;
            row.ColumnCount = 2;
            row.RowCount = 1;
            row.BackColor = Theme.Card;
            row.Margin = new Padding(0);
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 420f));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            row.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            var caption = new Label();
            caption.Text = label;
            caption.Font = Theme.Body;
            caption.ForeColor = Theme.Text;
            caption.AutoSize = false;
            caption.BackColor = Theme.Card;
            caption.TextAlign = ContentAlignment.MiddleLeft;
            caption.Dock = DockStyle.Fill;
            caption.Margin = new Padding(0, 0, 8, 0);

            control.Dock = DockStyle.Fill;
            control.Margin = new Padding(0, 4, 0, 4);

            row.Controls.Add(caption, 0, 0);
            row.Controls.Add(control, 1, 0);
            return row;
        }

        /// <summary>把按钮放在左侧固定宽度的一列里，其余留白。</summary>
        private static Control ButtonHost(Control button, int width)
        {
            var host = new TableLayoutPanel();
            host.Dock = DockStyle.Fill;
            host.ColumnCount = 2;
            host.RowCount = 1;
            host.BackColor = Theme.Card;
            host.Margin = new Padding(0);
            host.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, width));
            host.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            host.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            host.Controls.Add(button, 0, 0);
            return host;
        }

        private static Label NewNote(string text)
        {
            var note = new Label();
            note.Text = text;
            note.Font = Theme.Small;
            note.ForeColor = Theme.Faint;
            note.AutoSize = false;
            note.BackColor = Theme.Card;
            note.TextAlign = ContentAlignment.TopLeft;
            note.Dock = DockStyle.Fill;
            note.Margin = new Padding(0, 2, 0, 2);
            return note;
        }

        private static CheckDark NewCheck(string caption, bool initial, Action<bool> onChanged)
        {
            var check = new CheckDark(caption, initial);
            check.SurroundColor = Theme.Card;
            check.Dock = DockStyle.Fill;
            check.CheckedChanged += delegate { if (onChanged != null) onChanged(check.Checked); };
            return check;
        }

        private Dropdown AddDropdown(TableLayoutPanel grid, int row, string label,
                                     object[] values, string[] labels, object selected, Action<object> onChanged)
        {
            var dropdown = new Dropdown();
            dropdown.SurroundColor = Theme.Card;
            var items = new List<KeyValuePair<object, string>>();
            for (int i = 0; i < values.Length; i++) items.Add(new KeyValuePair<object, string>(values[i], labels[i]));
            dropdown.SetItems(items);
            dropdown.SelectValue(selected);
            dropdown.SelectionChanged += delegate
            {
                if (onChanged != null) onChanged(dropdown.SelectedValue);
            };

            // 下拉框不需要占满整行宽度
            var host = new TableLayoutPanel();
            host.Dock = DockStyle.Fill;
            host.ColumnCount = 2;
            host.RowCount = 1;
            host.BackColor = Theme.Card;
            host.Margin = new Padding(0);
            host.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 240f));
            host.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            host.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            dropdown.Dock = DockStyle.Fill;
            dropdown.Margin = new Padding(0);
            host.Controls.Add(dropdown, 0, 0);

            grid.Controls.Add(NewRow(label, host), 0, row);
            return dropdown;
        }

        // ---------------------------------------------------------------- 逻辑

        private static int ClampIterations(int value)
        {
            if (value >= 2400000) return 2400000;
            if (value >= 1200000) return 1200000;
            return 600000;
        }

        private static int ClampChunk(int value)
        {
            int[] allowed = { 65536, 131072, 262144, 524288, 1048576, 2097152 };
            int best = allowed[0];
            foreach (int candidate in allowed)
            {
                if (Math.Abs(candidate - value) < Math.Abs(best - value)) best = candidate;
            }
            return best;
        }

        private void ApplyHotkey(string action, HotkeyBox box)
        {
            foreach (KeyValuePair<string, HotkeyBox> pair in _hotkeys)
            {
                if (pair.Key == action) continue;
                if (pair.Value.Hotkey == box.Hotkey && box.Hotkey != Keys.None)
                {
                    MessageBox.Show(L.F("set.hotkey.conflict", L.T("set.hotkey." + pair.Key)), L.T("set.title"),
                                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    Keys old;
                    box.Hotkey = AppSettings.TryParseHotkey(_settings.GetHotkey(action), out old) ? old : Keys.None;
                    box.Invalidate();
                    return;
                }
            }

            _settings.Hotkeys[action] = box.Hotkey == Keys.None ? string.Empty : AppSettings.FormatHotkey(box.Hotkey);
            Save();
        }

        private void ResetAll()
        {
            if (MessageBox.Show(L.T("set.reset") + "?", L.T("set.title"),
                                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;

            _settings.Iterations = Crypto.DefaultIterations;
            _settings.Masking = SizeMasking.MiB1;
            _settings.ChunkSize = SealBox.Core.Container.DefaultChunkSize;
            _settings.Disguise = TimestampDisguise.Now;
            _settings.RestoreTimestamp = true;
            _settings.RememberLast = true;
            _settings.WarnOnClose = true;
            _settings.WeakPasswordWarn = true;
            _settings.ResetHotkeys();
            _settings.Save();

            RefreshValues();
            SetStatus(L.T("set.reset.done"));
            if (_settingsChanged != null) _settingsChanged();
        }

        private void RefreshValues()
        {
            _iterations.SelectValue(ClampIterations(_settings.Iterations));
            _masking.SelectValue(_settings.Masking);
            _chunk.SelectValue(ClampChunk(_settings.ChunkSize));
            _disguise.SelectValue(_settings.Disguise);
            _restoreTime.Checked = _settings.RestoreTimestamp;
            _remember.Checked = _settings.RememberLast;
            _warnClose.Checked = _settings.WarnOnClose;
            _weakWarn.Checked = _settings.WeakPasswordWarn;
            _partial.Checked = _settings.AllowPartialRecovery;
            foreach (KeyValuePair<string, HotkeyBox> pair in _hotkeys)
            {
                Keys parsed;
                pair.Value.Hotkey = AppSettings.TryParseHotkey(_settings.GetHotkey(pair.Key), out parsed) ? parsed : Keys.None;
                pair.Value.Invalidate();
            }
        }

        private void Save()
        {
            _settings.Save();
            SetStatus(L.T("set.saved"));
            if (_settingsChanged != null) _settingsChanged();
        }

        private void SetStatus(string text)
        {
            _status.Text = text ?? string.Empty;
        }
    }
}
