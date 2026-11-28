using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using SealBox.Core;

namespace SealBox.Ui
{
    /// <summary>密钥文件页。</summary>
    internal sealed class PageKeys : UserControl
    {
        private readonly UiText _label;
        private readonly UiText _keyPath;
        private readonly Label _result;

        public PageKeys()
        {
            BackColor = Theme.Bg;
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96f, 96f);

            var root = new TableLayoutPanel();
            root.Dock = DockStyle.Fill;
            root.ColumnCount = 1;
            root.RowCount = 4;
            root.BackColor = Theme.Bg;
            root.Margin = new Padding(0);
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, TaskPage.HeaderHeight));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 292f));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 208f));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            var header = new Panel();
            header.Dock = DockStyle.Fill;
            header.BackColor = Theme.Bg;
            header.Margin = new Padding(0);

            UiHeader.Build(header, L.T("keys.title"), L.T("keys.subtitle"));


            // 生成
            var generateCard = new Card(L.T("keys.gen.title"));
            generateCard.Dock = DockStyle.Fill;
            generateCard.Margin = new Padding(0, 4, 0, 10);
            generateCard.SurroundColor = Theme.Bg;

            var note = new Label();
            note.Text = L.T("keys.gen.note");
            note.Font = Theme.Body;
            note.ForeColor = Theme.Muted;
            note.AutoSize = false;
            note.BackColor = Theme.Card;
            note.SetBounds(20, 54, 640, Theme.Body.Height * 2 + 8);

            var labelCaption = new Label();
            labelCaption.Text = L.T("keys.gen.label");
            labelCaption.Font = Theme.Small;
            labelCaption.ForeColor = Theme.Muted;
            labelCaption.BackColor = Theme.Card;
            labelCaption.AutoSize = false;
            labelCaption.TextAlign = ContentAlignment.MiddleLeft;
            labelCaption.SetBounds(20, 54 + Theme.Body.Height * 2 + 16, 420, Theme.Small.Height + 2);

            _label = new UiText();
            _label.SurroundColor = Theme.Card;
            _label.SetBounds(20, 54 + Theme.Body.Height * 2 + 16 + Theme.Small.Height + 6, 420, 36);

            var generate = new FlatButton(L.T("keys.gen.button"), BtnKind.Primary);
            generate.SurroundColor = Theme.Card;
            int generateWidth = Math.Max(UiScale.S(this, 160), UiMetrics.ButtonWidth(this, generate.Text));
            generate.SetBounds(20, 54 + Theme.Body.Height * 2 + 16 + Theme.Small.Height + 6 + 52,
                               generateWidth, UiScale.S(this, 40));
            generate.Click += delegate { CreateKey(); };

            generateCard.Controls.Add(note);
            generateCard.Controls.Add(labelCaption);
            generateCard.Controls.Add(_label);
            generateCard.Controls.Add(generate);

            // 查看
            var inspectCard = new Card(L.T("keys.inspect.title"));
            inspectCard.Dock = DockStyle.Fill;
            inspectCard.Margin = new Padding(0, 0, 0, 10);
            inspectCard.SurroundColor = Theme.Bg;

            var inspectNote = new Label();
            inspectNote.Text = L.T("keys.inspect.note");
            inspectNote.Font = Theme.Small;
            inspectNote.ForeColor = Theme.Muted;
            inspectNote.BackColor = Theme.Card;
            inspectNote.AutoSize = false;
            inspectNote.TextAlign = ContentAlignment.MiddleLeft;
            int inspectNoteY = 52;
            int inspectNoteH = Theme.Small.Height + 4;
            int inspectFieldY = inspectNoteY + inspectNoteH + 4;
            inspectNote.SetBounds(20, inspectNoteY, 700, inspectNoteH);

            _keyPath = new UiText();
            _keyPath.IsReadOnly = true;
            _keyPath.SurroundColor = Theme.Card;
            _keyPath.SetBounds(20, inspectFieldY, 470 - (Math.Max(UiScale.S(this, 140), UiMetrics.ButtonWidth(this, L.T("keys.inspect.pick"))) - UiScale.S(this, 140)), 36);

            var browse = new FlatButton(L.T("keys.inspect.pick"), BtnKind.Secondary);
            browse.SurroundColor = Theme.Card;
            int browseWidth = Math.Max(UiScale.S(this, 140), UiMetrics.ButtonWidth(this, browse.Text));
            browse.SetBounds(502 - (browseWidth - UiScale.S(this, 140)), inspectFieldY, browseWidth, 36);
            browse.Click += delegate { Inspect(); };

            _result = new Label();
            _result.Text = string.Empty;
            _result.Font = Theme.Small;
            _result.ForeColor = Theme.Muted;
            _result.AutoSize = false;
            _result.BackColor = Theme.Card;
            _result.TextAlign = ContentAlignment.MiddleLeft;
            _result.SetBounds(20, inspectFieldY + 36 + 8, 660, Theme.Small.Height + 4);

            inspectCard.Controls.Add(inspectNote);
            inspectCard.Controls.Add(_keyPath);
            inspectCard.Controls.Add(browse);
            inspectCard.Controls.Add(_result);

            // 提醒
            var tips = new Card(L.T("keys.tips.title"));
            tips.Dock = DockStyle.Fill;
            tips.Margin = new Padding(0);
            tips.SurroundColor = Theme.Bg;

            var tipsText = new Label();
            tipsText.Text = L.T("keys.tips.body");
            tipsText.Font = Theme.Body;
            tipsText.ForeColor = Theme.Muted;
            tipsText.AutoSize = false;
            tipsText.BackColor = Theme.Card;
            tips.Controls.Add(tipsText);
            tipsText.SetBounds(20, 52, 800, Theme.Body.Height * 3 + 10);
            tips.Resize += delegate
            {
                tipsText.SetBounds(20, 52, Math.Max(120, tips.Width - 40), Math.Max(60, tips.Height - 70));
            };

            root.Controls.Add(header, 0, 0);
            root.Controls.Add(generateCard, 0, 1);
            root.Controls.Add(inspectCard, 0, 2);
            root.Controls.Add(tips, 0, 3);

            Controls.Add(root);
        }

        private void CreateKey()
        {
            byte[] master = KeyFile.NewMaster();
            using (var dialog = new SaveFileDialog())
            {
                dialog.Title = L.T("keys.dlg.save");
                dialog.Filter = L.T("dlg.filterSealKey");
                dialog.FileName = KeyFile.DefaultFileName(master);
                if (dialog.ShowDialog(FindForm()) != DialogResult.OK)
                {
                    Crypto.Wipe(master);
                    return;
                }

                try
                {
                    KeyFile.Save(dialog.FileName, master, string.IsNullOrEmpty(_label.Value) ? "SealBox Key" : _label.Value);
                    _keyPath.Value = dialog.FileName;
                    _result.ForeColor = Theme.Success;
                    _result.Text = L.F("keys.inspect.ok", KeyFile.Fingerprint(master),
                                       NameUtil.FormatSize(new FileInfo(dialog.FileName).Length));
                    MessageBox.Show(L.F("keys.gen.dialog", dialog.FileName, KeyFile.Fingerprint(master)),
                                    L.T("keys.gen.done"), MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (Exception ex)
                {
                    _result.ForeColor = Theme.Danger;
                    _result.Text = L.F("keys.inspect.fail", ex.Message);
                }
                finally
                {
                    Crypto.Wipe(master);
                }
            }
        }

        private void Inspect()
        {
            using (var dialog = new OpenFileDialog())
            {
                dialog.Title = L.T("keys.dlg.pick");
                dialog.Filter = L.T("dlg.filterKey");
                if (dialog.ShowDialog(FindForm()) != DialogResult.OK) return;

                byte[] master;
                string error;
                if (!KeyFile.TryLoad(dialog.FileName, out master, out error))
                {
                    _keyPath.Value = dialog.FileName;
                    _result.ForeColor = Theme.Danger;
                    _result.Text = error;
                    return;
                }

                _keyPath.Value = dialog.FileName;
                _result.ForeColor = Theme.Success;
                _result.Text = L.F("keys.inspect.ok", KeyFile.Fingerprint(master),
                                   NameUtil.FormatSize(new FileInfo(dialog.FileName).Length));
                Crypto.Wipe(master);
            }
        }
    }

    /// <summary>安全说明页。</summary>
    internal sealed class PageAbout : UserControl
    {
        public PageAbout()
        {
            BackColor = Theme.Bg;
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96f, 96f);

            var root = new TableLayoutPanel();
            root.Dock = DockStyle.Fill;
            root.ColumnCount = 1;
            root.RowCount = 2;
            root.BackColor = Theme.Bg;
            root.Margin = new Padding(0);
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, TaskPage.HeaderHeight));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            var header = new Panel();
            header.Dock = DockStyle.Fill;
            header.BackColor = Theme.Bg;
            header.Margin = new Padding(0);

            UiHeader.Build(header, L.T("about.title"), L.T("about.subtitle"));


            var card = new Card(string.Empty);
            card.Dock = DockStyle.Fill;
            card.Margin = new Padding(0, 4, 0, 0);
            card.SurroundColor = Theme.Bg;

            var text = new TextBox();
            text.Multiline = true;
            text.ReadOnly = true;
            text.ScrollBars = ScrollBars.Vertical;
            text.BorderStyle = BorderStyle.None;
            text.BackColor = Theme.Card;
            text.ForeColor = Theme.Muted;
            text.Font = Theme.Body;
            text.Dock = DockStyle.Fill;
            text.WordWrap = true;
            text.Text = L.T("about.body") + L.F("about.machine",
                Environment.Version.Major + "." + Environment.Version.Minor,
                PageSettings.AppVersion(), SealBox.Core.Container.FormatVersion,
                AppDomain.CurrentDomain.BaseDirectory);

            card.Controls.Add(text);

            root.Controls.Add(header, 0, 0);
            root.Controls.Add(card, 0, 1);

            Controls.Add(root);
        }
    }
}
