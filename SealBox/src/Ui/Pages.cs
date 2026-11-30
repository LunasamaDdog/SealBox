using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using SealBox.Core;

namespace SealBox.Ui
{
    /// <summary>页面标题区：高度按字体实际高度计算，避免大字号被垂直裁切（高 DPI 下尤其明显）。</summary>
    internal static class UiHeader
    {
        public static void Build(Panel header, string titleText, string subtitleText)
        {
            var title = new Label();
            title.Text = titleText;
            title.Font = Theme.Title;
            title.ForeColor = Theme.Text;
            title.AutoSize = false;
            title.BackColor = Theme.Bg;
            title.TextAlign = ContentAlignment.MiddleLeft;

            var subtitle = new Label();
            subtitle.Text = subtitleText;
            subtitle.Font = Theme.Small;
            subtitle.ForeColor = Theme.Muted;
            subtitle.AutoSize = false;
            subtitle.BackColor = Theme.Bg;
            subtitle.TextAlign = ContentAlignment.MiddleLeft;
            subtitle.AutoEllipsis = true;

            header.Controls.Add(title);
            header.Controls.Add(subtitle);

            EventHandler layout = delegate
            {
                int pad = UiScale.S(header, 2);
                int titleHeight = Theme.Title.Height + UiScale.S(header, 4);
                int subtitleHeight = Theme.Small.Height + UiScale.S(header, 2);
                int width = Math.Max(UiScale.S(header, 100), header.Width - pad * 2);
                title.SetBounds(pad, pad, width, titleHeight);
                subtitle.SetBounds(pad, pad + titleHeight, width, subtitleHeight);
            };

            header.Resize += layout;
            layout(null, EventArgs.Empty);
        }
    }

    /// <summary>加密 / 解密页共用骨架：标题、文件列表、选项卡片、底部进度。</summary>
    internal abstract class TaskPage : UserControl
    {
        protected readonly FileListCard List;
        protected readonly ProgressDark Progress;
        protected readonly Label Status;
        protected readonly Label Detail;
        protected readonly FlatButton Primary;
        protected readonly FlatButton OpenFolder;
        protected readonly Card OptionsCard;
        protected readonly AppSettings Settings;

        private readonly string _primaryText;
        private DateTime _lastTick = DateTime.UtcNow;
        private long _lastBytes;
        private double _speed;

        protected TaskPage(AppSettings settings, string titleKey, string subtitleKey, string primaryKey,
                           int optionsHeight, string optionsTitleKey)
        {
            Settings = settings;
            _primaryText = L.T(primaryKey);

            BackColor = Theme.Bg;
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96f, 96f);

            var root = new TableLayoutPanel();
            root.Dock = DockStyle.Fill;
            root.ColumnCount = 1;
            root.RowCount = 4;
            root.BackColor = Theme.Bg;
            root.Margin = new Padding(0);
            root.Padding = new Padding(0);
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, HeaderHeight));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, optionsHeight));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, FooterHeight));

            var header = new Panel();
            header.Dock = DockStyle.Fill;
            header.BackColor = Theme.Bg;
            header.Margin = new Padding(0);

            UiHeader.Build(header, L.T(titleKey), L.T(subtitleKey));


            List = new FileListCard();
            List.Dock = DockStyle.Fill;
            List.Margin = new Padding(0, 4, 0, 10);

            OptionsCard = new Card(L.T(optionsTitleKey));
            OptionsCard.Dock = DockStyle.Fill;
            OptionsCard.Margin = new Padding(0, 0, 0, 10);
            OptionsCard.SurroundColor = Theme.Bg;


            Progress = new ProgressDark();
            Progress.BackColor = Theme.Bg;

            Status = new Label();
            Status.Font = Theme.Small;
            Status.ForeColor = Theme.Muted;
            Status.AutoSize = false;
            Status.BackColor = Theme.Bg;
            Status.TextAlign = ContentAlignment.MiddleLeft;
            Status.AutoEllipsis = true;

            Detail = new Label();
            Detail.Font = Theme.Small;
            Detail.ForeColor = Theme.Faint;
            Detail.AutoSize = false;
            Detail.BackColor = Theme.Bg;
            Detail.TextAlign = ContentAlignment.MiddleLeft;
            Detail.AutoEllipsis = true;

            OpenFolder = new FlatButton(L.T("common.openFolder"), BtnKind.Ghost);
            OpenFolder.SurroundColor = Theme.Bg;
            OpenFolder.Visible = false;
            OpenFolder.Click += delegate { OpenOutputFolder(); };

            Primary = new FlatButton(_primaryText, BtnKind.Primary);
            Primary.Font = new Font(Theme.Button.FontFamily, 10.5f, FontStyle.Bold);
            Primary.SurroundColor = Theme.Bg;

            // 右侧按钮区宽度：按当前语言文字实测（英文比中文长，不能写死）
            int openButtonWidth = Math.Max(UiScale.S(this, 126), UiMetrics.ButtonWidth(this, OpenFolder.Text));
            int primaryButtonWidth = Math.Max(UiScale.S(this, 156), UiMetrics.ButtonWidth(this, _primaryText, Primary.Font));
            int buttonRowWidth = Math.Max(UiScale.S(this, 302),
                openButtonWidth + UiScale.S(this, 14) + primaryButtonWidth);

            OpenFolder.Size = new Size(openButtonWidth, UiScale.S(this, 32));
            Primary.Size = new Size(primaryButtonWidth, UiScale.S(this, 44));

            var footer = new TableLayoutPanel();
            footer.Dock = DockStyle.Fill;
            footer.BackColor = Theme.Bg;
            footer.Margin = new Padding(0);
            footer.ColumnCount = 2;
            footer.RowCount = 1;
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, buttonRowWidth));
            footer.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            // 左侧：进度条 + 状态 + 详情（行布局，天然适配任何缩放）
            var leftColumn = new TableLayoutPanel();
            leftColumn.Dock = DockStyle.Fill;
            leftColumn.ColumnCount = 1;
            leftColumn.RowCount = 4;
            leftColumn.BackColor = Theme.Bg;
            leftColumn.Margin = new Padding(0, 0, 10, 0);
            leftColumn.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            leftColumn.RowStyles.Add(new RowStyle(SizeType.Absolute, 16f));
            leftColumn.RowStyles.Add(new RowStyle(SizeType.Absolute, Theme.Small.Height + 4));
            leftColumn.RowStyles.Add(new RowStyle(SizeType.Absolute, Theme.Small.Height + 4));
            leftColumn.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            Progress.Dock = DockStyle.Fill;
            Progress.Margin = new Padding(0, 4, 0, 4);
            Status.Dock = DockStyle.Fill;
            Status.Margin = new Padding(2, 0, 0, 0);
            Detail.Dock = DockStyle.Fill;
            Detail.Margin = new Padding(2, 0, 0, 0);

            leftColumn.Controls.Add(Progress, 0, 0);
            leftColumn.Controls.Add(Status, 0, 1);
            leftColumn.Controls.Add(Detail, 0, 2);

            // 右侧：按钮行（垂直居中）
            var rightColumn = new TableLayoutPanel();
            rightColumn.Dock = DockStyle.Fill;
            rightColumn.ColumnCount = 1;
            rightColumn.RowCount = 3;
            rightColumn.BackColor = Theme.Bg;
            rightColumn.Margin = new Padding(0);
            rightColumn.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            rightColumn.RowStyles.Add(new RowStyle(SizeType.Percent, 50f));
            rightColumn.RowStyles.Add(new RowStyle(SizeType.Absolute, 46f));
            rightColumn.RowStyles.Add(new RowStyle(SizeType.Percent, 50f));

            var buttonRow = new TableLayoutPanel();
            buttonRow.Dock = DockStyle.Fill;
            buttonRow.ColumnCount = 2;
            buttonRow.RowCount = 1;
            buttonRow.BackColor = Theme.Bg;
            buttonRow.Margin = new Padding(0);
            buttonRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, openButtonWidth));
            buttonRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, primaryButtonWidth));
            buttonRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            OpenFolder.Dock = DockStyle.Fill;
            OpenFolder.Margin = new Padding(0, 0, 10, 0);
            Primary.Dock = DockStyle.Fill;
            Primary.Margin = new Padding(0);

            buttonRow.Controls.Add(OpenFolder, 0, 0);
            buttonRow.Controls.Add(Primary, 1, 0);
            rightColumn.Controls.Add(buttonRow, 0, 1);

            footer.Controls.Add(leftColumn, 0, 0);
            footer.Controls.Add(rightColumn, 1, 0);

            root.Controls.Add(header, 0, 0);
            root.Controls.Add(List, 0, 1);
            root.Controls.Add(OptionsCard, 0, 2);
            root.Controls.Add(footer, 0, 3);

            Controls.Add(root);
            Primary.Click += OnPrimaryClick;
        }

        /// <summary>标题区高度：由字体实际行高推导，避免大字号被裁切。</summary>
        internal static int HeaderHeight { get { return Theme.Title.Height + Theme.Small.Height + 20; } }

        /// <summary>一行"标题 + 输入框"的固定高度。</summary>
        internal static int FieldRowHeight { get { return Theme.Small.Height + 6 + 36 + 10; } }

        /// <summary>卡片自身的标题区与内边距开销（与 Card.UpdateMetrics 保持一致）。</summary>
        internal static int CardChrome { get { return 12 + Theme.Heading.Height + 10 + 18; } }

        /// <summary>选项卡片总高度（fieldRows 行输入 + 可选的开关行）。</summary>
        internal static int OptionsHeight(int fieldRows, bool hasSwitches)
        {
            return CardChrome + fieldRows * FieldRowHeight + (hasSwitches ? 40 : 0) + 14;
        }

        /// <summary>底部区高度：进度条 + 状态 + 详情，均按字体高度推导。</summary>
        internal static int FooterHeight { get { return 16 + 2 * (Theme.Small.Height + 4) + 24; } }

        protected CancellationTokenSource Cancellation;
        protected bool Running;
        protected string LastOutputFolder;

        internal FileListCard ListCard { get { return List; } }
        internal bool IsRunning { get { return Running; } }

        protected abstract void Execute();
        protected abstract string WorkingDetailKey { get; }

        internal void TriggerStart() { Execute(); }
        internal void TriggerAddFiles() { List.BrowseForFiles(); }
        internal void TriggerOpenFolder() { OpenOutputFolder(); }

        internal void TriggerCancel()
        {
            if (!Running) return;
            if (Cancellation != null) Cancellation.Cancel();
            Primary.Text = L.T("enc.cancelling");
            Primary.Enabled = false;
        }

        private void OnPrimaryClick(object sender, EventArgs e)
        {
            if (Running) { TriggerCancel(); return; }
            Execute();
        }

        protected void SetRunning(bool running)
        {
            Running = running;
            List.Enabled = !running;
            Primary.Kind = running ? BtnKind.Danger : BtnKind.Primary;
            Primary.Text = running ? L.T("common.cancel") : _primaryText;
            Primary.Enabled = true;
            if (!running) Detail.Text = string.Empty;
        }

        protected void PostToUi(Action action)
        {
            if (action == null) return;
            try
            {
                if (IsDisposed || !IsHandleCreated) return;
                BeginInvoke(action);
            }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        protected void SetStatus(string text, Color color)
        {
            if (InvokeRequired) { PostToUi(delegate { SetStatus(text, color); }); return; }
            Status.Text = text ?? string.Empty;
            Status.ForeColor = color;
        }

        protected void SetDetail(string text)
        {
            if (InvokeRequired) { PostToUi(delegate { SetDetail(text); }); return; }
            Detail.Text = text ?? string.Empty;
        }

        protected void SetProgress(double value)
        {
            if (InvokeRequired) { PostToUi(delegate { SetProgress(value); }); return; }
            Progress.Value = value;
        }

        protected void ResetProgressTracking()
        {
            _lastTick = DateTime.UtcNow;
            _lastBytes = 0;
            _speed = 0;
        }

        /// <summary>上报单个文件进度：换算总体进度、速度与剩余时间（B6）。</summary>
        protected void ReportProgress(string file, long done, long total, int fileIndex, int fileCount)
        {
            DateTime now = DateTime.UtcNow;
            double elapsed = (now - _lastTick).TotalSeconds;
            if (elapsed >= 0.25)
            {
                double delta = done - _lastBytes;
                if (delta >= 0) _speed = delta / elapsed;
                _lastBytes = done;
                _lastTick = now;
            }

            double overall = ((double)fileIndex + (total > 0 ? (double)done / total : 0)) / Math.Max(1, fileCount);
            SetProgress(overall);

            string etaText = _speed > 4096 ? UiFormat.Duration(Math.Max(0, total - done) / _speed) : "…";
            string name;
            try { name = Path.GetFileName(file); }
            catch { name = file; }
            SetDetail(L.F(WorkingDetailKey, name, UiFormat.Speed(_speed), etaText));
        }

        protected void OpenOutputFolder()
        {
            try
            {
                if (!string.IsNullOrEmpty(LastOutputFolder) && Directory.Exists(LastOutputFolder))
                {
                    System.Diagnostics.Process.Start("explorer.exe", "\"" + LastOutputFolder + "\"");
                }
            }
            catch { }
        }

        protected static string Describe(Exception ex)
        {
            return ex.Message;
        }

        protected EncryptOptions BuildEncryptOptions(string password, byte[] master)
        {
            return new EncryptOptions
            {
                Password = string.IsNullOrEmpty(password) ? null : password,
                KeyFileMaster = master,
                Iterations = Settings.Iterations,
                ChunkSize = Settings.ChunkSize,
                Masking = Settings.Masking,
                Disguise = Settings.Disguise,
                Suite = Settings.Suite,
                StoreTimestamp = true
            };
        }

        protected void ShowResults(string summaryKey, int ok, int failed, List<string> errors)
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine(L.F(summaryKey, ok, failed));
            sb.AppendLine();
            foreach (string error in errors) sb.AppendLine("· " + error);
            using (var dialog = new ResultDialog(L.T("result.title"), L.F("result.summary", ok, failed), sb.ToString()))
            {
                dialog.ShowDialog(FindForm());
            }
        }

        protected static Control Field(string label, Control input)
        {
            var field = new TableLayoutPanel();
            field.Dock = DockStyle.Fill;
            field.ColumnCount = 1;
            field.RowCount = string.IsNullOrEmpty(label) ? 1 : 2;
            field.BackColor = Theme.Card;
            field.Margin = new Padding(0, 0, 10, 0);
            field.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));

            if (string.IsNullOrEmpty(label))
            {
                field.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
                input.Dock = DockStyle.Fill;
                input.Margin = new Padding(0, Theme.Small.Height + 6, 0, 4);
                field.Controls.Add(input, 0, 0);
                return field;
            }

            field.RowStyles.Add(new RowStyle(SizeType.Absolute, Theme.Small.Height + 6));
            field.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            var caption = new Label();
            caption.Text = label;
            caption.Font = Theme.Small;
            caption.ForeColor = Theme.Muted;
            caption.BackColor = Theme.Card;
            caption.AutoSize = false;
            caption.Dock = DockStyle.Fill;
            caption.TextAlign = ContentAlignment.MiddleLeft;
            caption.Margin = new Padding(0);

            input.Dock = DockStyle.Fill;
            input.Margin = new Padding(0, 0, 0, 4);

            field.Controls.Add(caption, 0, 0);
            field.Controls.Add(input, 0, 1);
            return field;
        }

        protected static byte[] LoadKeyFile(string path)
        {
            byte[] master;
            string error;
            if (!KeyFile.TryLoad(path, out master, out error))
            {
                MessageBox.Show(error, L.T("err.badKey"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return null;
            }
            return master;
        }
    }

    internal static class UiFormat
    {
        public static string Speed(double bytesPerSecond)
        {
            if (bytesPerSecond < 1) return "0 B/s";
            return NameUtil.FormatSize((long)bytesPerSecond) + "/s";
        }

        public static string Duration(double seconds)
        {
            if (double.IsNaN(seconds) || double.IsInfinity(seconds) || seconds < 0) return "—";
            if (seconds < 1) return "0s";
            if (seconds < 60) return ((int)Math.Ceiling(seconds)).ToString() + "s";
            if (seconds < 3600) return ((int)(seconds / 60)).ToString() + "m " + ((int)(seconds % 60)).ToString() + "s";
            return ((int)(seconds / 3600)).ToString() + "h " + ((int)((seconds % 3600) / 60)).ToString() + "m";
        }
    }

    // ================================================================== 加密页

    internal sealed class PageEncrypt : TaskPage
    {
        private readonly UiText _extension;
        private readonly UiText _password;
        private readonly UiText _keyPath;
        private readonly UiText _outputDir;
        private readonly CheckDark _shred;
        private readonly FlatButton _reveal;
        private readonly FlatButton _pickKey;
        private readonly FlatButton _createKey;
        private readonly FlatButton _clearKey;
        private readonly FlatButton _browseOut;
        private readonly StrengthBar _strength;
        private readonly Label _summary;
        private readonly Dropdown _suite;
        private byte[] _keyMaster;

        public PageEncrypt(AppSettings settings)
            : base(settings, "enc.title", "enc.subtitle", "enc.button", OptionsHeight(4, true), "enc.options")
        {
            List.EmptyText = L.T("enc.empty");

            var body = new TableLayoutPanel();
            body.Dock = DockStyle.Fill;
            body.ColumnCount = 1;
            body.RowCount = 5;
            body.BackColor = Theme.Card;
            body.Margin = new Padding(0);
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            body.RowStyles.Add(new RowStyle(SizeType.Absolute, FieldRowHeight));
            body.RowStyles.Add(new RowStyle(SizeType.Absolute, FieldRowHeight));
            body.RowStyles.Add(new RowStyle(SizeType.Absolute, FieldRowHeight));
            body.RowStyles.Add(new RowStyle(SizeType.Absolute, FieldRowHeight));
            body.RowStyles.Add(new RowStyle(SizeType.Absolute, 40f));
            OptionsCard.Controls.Add(body);

            _extension = new UiText(string.IsNullOrEmpty(Settings.LastExtension) ? ".dat" : Settings.LastExtension);
            _extension.SurroundColor = Theme.Card;

            _password = new UiText();
            _password.IsPassword = true;
            _password.SurroundColor = Theme.Card;
            _password.ValueChanged += delegate { UpdateStrength(); };

            _reveal = new FlatButton("◉", BtnKind.Ghost);
            _reveal.SurroundColor = Theme.Card;
            bool revealed = false;
            _reveal.Click += delegate
            {
                revealed = !revealed;
                _password.RevealPassword = revealed;
                _reveal.Kind = revealed ? BtnKind.Secondary : BtnKind.Ghost;
            };

            var passwordStack = new TableLayoutPanel();
            passwordStack.Dock = DockStyle.Fill;
            passwordStack.ColumnCount = 1;
            passwordStack.RowCount = 2;
            passwordStack.BackColor = Theme.Card;
            passwordStack.Margin = new Padding(0);
            passwordStack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            passwordStack.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            passwordStack.RowStyles.Add(new RowStyle(SizeType.Absolute, 10f));
            _password.Dock = DockStyle.Fill;
            _password.Margin = new Padding(0);
            passwordStack.Controls.Add(_password, 0, 0);

            _strength = new StrengthBar();
            _strength.BackColor = Theme.Card;
            _strength.Dock = DockStyle.Fill;
            _strength.Margin = new Padding(0, 3, 0, 0);
            passwordStack.Controls.Add(_strength, 0, 1);

            var row1 = new TableLayoutPanel();
            row1.Dock = DockStyle.Fill;
            row1.ColumnCount = 3;
            row1.RowCount = 1;
            row1.BackColor = Theme.Card;
            row1.Margin = new Padding(0);
            row1.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 184f));
            row1.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            row1.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 64f));
            row1.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            row1.Controls.Add(Field(L.T("enc.ext.label"), _extension), 0, 0);
            row1.Controls.Add(Field(L.T("enc.password.label"), passwordStack), 1, 0);
            row1.Controls.Add(Field(string.Empty, _reveal), 2, 0);

            _keyPath = new UiText();
            _keyPath.IsReadOnly = true;
            _keyPath.SurroundColor = Theme.Card;

            _pickKey = new FlatButton(L.T("common.choose"), BtnKind.Secondary);
            _pickKey.SurroundColor = Theme.Card;
            _pickKey.Click += delegate { PickKeyFile(); };

            _createKey = new FlatButton(L.T("common.generate"), BtnKind.Secondary);
            _createKey.SurroundColor = Theme.Card;
            _createKey.Click += delegate { CreateKeyFile(); };

            _clearKey = new FlatButton(L.T("common.remove"), BtnKind.Ghost);
            _clearKey.SurroundColor = Theme.Card;
            _clearKey.Click += delegate { ClearKeyFile(); };

            var keyInner = new TableLayoutPanel();
            keyInner.Dock = DockStyle.Fill;
            keyInner.ColumnCount = 4;
            keyInner.RowCount = 1;
            keyInner.BackColor = Theme.Card;
            keyInner.Margin = new Padding(0);
            keyInner.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            keyInner.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Math.Max(UiScale.S(this, 72), UiMetrics.ButtonWidth(this, L.T("common.choose")) + UiScale.S(this, 6))));
            keyInner.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Math.Max(UiScale.S(this, 72), UiMetrics.ButtonWidth(this, L.T("common.generate")) + UiScale.S(this, 6))));
            keyInner.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Math.Max(UiScale.S(this, 66), UiMetrics.ButtonWidth(this, L.T("common.remove")) + UiScale.S(this, 6))));
            keyInner.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            _keyPath.Dock = DockStyle.Fill;
            _keyPath.Margin = new Padding(0, 0, 4, 0);
            keyInner.Controls.Add(_keyPath, 0, 0);
            _pickKey.Dock = DockStyle.Fill;
            _pickKey.Margin = new Padding(0);
            keyInner.Controls.Add(_pickKey, 1, 0);
            _createKey.Dock = DockStyle.Fill;
            _createKey.Margin = new Padding(0);
            keyInner.Controls.Add(_createKey, 2, 0);
            _clearKey.Dock = DockStyle.Fill;
            _clearKey.Margin = new Padding(0);
            keyInner.Controls.Add(_clearKey, 3, 0);

            var row2 = Field(L.T("enc.keyfile.label"), keyInner);

            _outputDir = new UiText(Settings.RememberLast ? Settings.LastOutputDir : string.Empty);
            _outputDir.SurroundColor = Theme.Card;

            _browseOut = new FlatButton(L.T("common.browse"), BtnKind.Secondary);
            _browseOut.SurroundColor = Theme.Card;
            _browseOut.Click += delegate { BrowseOutputDir(); };

            var outInner = new TableLayoutPanel();
            outInner.Dock = DockStyle.Fill;
            outInner.ColumnCount = 2;
            outInner.RowCount = 1;
            outInner.BackColor = Theme.Card;
            outInner.Margin = new Padding(0);
            outInner.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            outInner.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Math.Max(UiScale.S(this, 72), UiMetrics.ButtonWidth(this, L.T("common.browse")) + UiScale.S(this, 6))));
            outInner.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            _outputDir.Dock = DockStyle.Fill;
            _outputDir.Margin = new Padding(0, 0, 4, 0);
            outInner.Controls.Add(_outputDir, 0, 0);
            _browseOut.Dock = DockStyle.Fill;
            _browseOut.Margin = new Padding(0);
            outInner.Controls.Add(_browseOut, 1, 0);

            var row3 = Field(L.T("enc.outdir.label"), outInner);

            // 加密方案：下拉框 + 一行说明（切换后立刻更新摘要与提示）
            _suite = new Dropdown();
            _suite.SurroundColor = Theme.Card;
            CipherSuite[] suites = AppSettings.AvailableSuites();
            var suiteItems = new List<KeyValuePair<object, string>>();
            for (int i = 0; i < suites.Length; i++)
            {
                suiteItems.Add(new KeyValuePair<object, string>(suites[i], AppSettings.SuiteLabel(suites[i])));
            }
            _suite.SetItems(suiteItems);
            _suite.SelectValue(Settings.Suite);
            _suite.SelectionChanged += delegate
            {
                var picked = (CipherSuite)_suite.SelectedValue;
                if (picked == Settings.Suite) return;
                Settings.Suite = picked;
                Settings.Save();
                UpdateSummary();
                SetStatus(AppSettings.SuiteNote(picked), picked == CipherSuite.AesCbcHmac ? Theme.Muted : Theme.Success);
            };

            var suiteInner = new TableLayoutPanel();
            suiteInner.Dock = DockStyle.Fill;
            suiteInner.ColumnCount = 1;
            suiteInner.RowCount = 1;
            suiteInner.BackColor = Theme.Card;
            suiteInner.Margin = new Padding(0);
            suiteInner.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            suiteInner.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            _suite.Dock = DockStyle.Fill;
            _suite.Margin = new Padding(0);
            suiteInner.Controls.Add(_suite, 0, 0);

            var row4 = Field(L.T("enc.suite.label"), suiteInner);

            var switches = new TableLayoutPanel();
            switches.Dock = DockStyle.Fill;
            switches.BackColor = Theme.Card;
            switches.Margin = new Padding(0);
            switches.ColumnCount = 2;
            switches.RowCount = 1;
            switches.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 262f));
            switches.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            switches.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            _shred = new CheckDark(L.T("enc.shred"), false);
            _shred.SurroundColor = Theme.Card;
            _shred.Dock = DockStyle.Fill;
            _shred.Margin = new Padding(0);
            _shred.CheckedChanged += delegate
            {
                if (_shred.Checked) SetStatus(L.T("enc.shred.tip"), Theme.Warn);
            };

            _summary = new Label();
            _summary.Font = Theme.Small;
            _summary.ForeColor = Theme.Faint;
            _summary.AutoSize = false;
            _summary.BackColor = Theme.Card;
            _summary.TextAlign = ContentAlignment.MiddleLeft;
            _summary.AutoEllipsis = true;
            switches.Controls.Add(_shred);
            switches.Controls.Add(_summary);
            _summary.SetBounds(250, 6, 560, 24);
            switches.Resize += delegate
            {
                int left = _shred.Right + 12;
                int top = _shred.Top + Math.Max(0, (_shred.Height - 24) / 2);
                _summary.SetBounds(left, top, Math.Max(80, switches.Width - left - 12), 24);
            };

            body.Controls.Add(row1, 0, 0);
            body.Controls.Add(row2, 0, 1);
            body.Controls.Add(row3, 0, 2);
            body.Controls.Add(row4, 0, 3);
            body.Controls.Add(switches, 0, 4);

            UpdateStrength();
            UpdateSummary();

            List.FilesChanged += delegate { WarnIfAlreadyEncrypted(); };
        }

        protected override string WorkingDetailKey { get { return "enc.workingDetail"; } }

        /// <summary>
        /// 页面被销毁（关闭窗口、切换语言重建界面）时清掉内存里的密钥材料与密码框内容，
        /// 尽量缩短口令与密钥在进程内存中的存活时间。
        /// </summary>
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                Crypto.Wipe(_keyMaster);
                _keyMaster = null;
                try
                {
                    if (_password != null) _password.Value = string.Empty;
                    if (_keyPath != null) _keyPath.Value = string.Empty;
                }
                catch { }
            }
            base.Dispose(disposing);
        }

        /// <summary>供界面自检工具使用。</summary>
        internal void ProbeSetup(string password, string extension)
        {
            _password.Value = password;
            _extension.Value = extension;
        }

        internal void ProbeSelectSuite(CipherSuite suite)
        {
            _suite.SelectValue(suite);
            if (Settings.Suite != suite)
            {
                Settings.Suite = suite;
                UpdateSummary();
            }
        }

        internal CipherSuite ProbeSelectedSuite { get { return Settings.Suite; } }

        internal void UpdateSummary()
        {
            _summary.Text = L.F("enc.summary", Settings.SuiteShortName(), Settings.MaskingShortName(),
                                Settings.IterationsShortName());
        }

        private void UpdateStrength()
        {
            string levelKey;
            int score = PasswordStrength.Evaluate(_password.Value, out levelKey);
            _strength.SetStrength(score, levelKey);
            _strength.Invalidate();
        }

        private void WarnIfAlreadyEncrypted()
        {
            int count = 0;
            IList<string> files = List.Files;
            for (int i = 0; i < files.Count; i++)
            {
                ContainerInfo info;
                if (SealBox.Core.Container.TryProbe(files[i], out info)) count++;
            }
            if (count > 0) SetStatus(L.F("enc.warn.encrypted", count), Theme.Warn);
        }

        private void PickKeyFile()
        {
            using (var dialog = new OpenFileDialog())
            {
                dialog.Title = L.T("keys.dlg.pick");
                dialog.Filter = L.T("dlg.filterKey");
                if (dialog.ShowDialog(FindForm()) != DialogResult.OK) return;

                byte[] master = LoadKeyFile(dialog.FileName);
                if (master == null) return;
                Crypto.Wipe(_keyMaster);
                _keyMaster = master;
                _keyPath.Value = dialog.FileName;
                SetStatus(L.F("enc.key.loaded", KeyFile.Fingerprint(master)), Theme.Success);
            }
        }

        private void CreateKeyFile()
        {
            byte[] master = KeyFile.NewMaster();
            using (var dialog = new SaveFileDialog())
            {
                dialog.Title = L.T("enc.dlg.keygen");
                dialog.Filter = L.T("dlg.filterSealKey");
                dialog.FileName = KeyFile.DefaultFileName(master);
                if (dialog.ShowDialog(FindForm()) != DialogResult.OK)
                {
                    Crypto.Wipe(master);
                    return;
                }

                try
                {
                    KeyFile.Save(dialog.FileName, master, "SealBox Key");
                    Crypto.Wipe(_keyMaster);
                    _keyMaster = master;
                    _keyPath.Value = dialog.FileName;
                    SetStatus(L.F("enc.key.generated", KeyFile.Fingerprint(master)), Theme.Success);
                }
                catch (Exception ex)
                {
                    Crypto.Wipe(master);
                    SetStatus(Describe(ex), Theme.Danger);
                }
            }
        }

        private void ClearKeyFile()
        {
            Crypto.Wipe(_keyMaster);
            _keyMaster = null;
            _keyPath.Value = string.Empty;
            SetStatus(L.T("enc.key.cleared"), Theme.Muted);
        }

        private void BrowseOutputDir()
        {
            using (var dialog = new FolderBrowserDialog())
            {
                dialog.Description = L.T("enc.dlg.outdir");
                if (dialog.ShowDialog(FindForm()) == DialogResult.OK) _outputDir.Value = dialog.SelectedPath;
            }
        }

        protected override void Execute()
        {
            var files = List.Files.ToList();
            if (files.Count == 0)
            {
                SetStatus(L.T("enc.warn.noFiles"), Theme.Warn);
                return;
            }

            string extension;
            string error;
            if (!NameUtil.TryNormalizeExtension(_extension.Value, out extension, out error))
            {
                SetStatus(error, Theme.Danger);
                return;
            }

            string password = _password.Value;
            byte[] master = _keyMaster;
            if (string.IsNullOrEmpty(password) && master == null)
            {
                SetStatus(L.T("enc.warn.noKey"), Theme.Warn);
                return;
            }

            if (Settings.WeakPasswordWarn && !string.IsNullOrEmpty(password))
            {
                string levelKey;
                int score = PasswordStrength.Evaluate(password, out levelKey);
                if (score < 35)
                {
                    if (MessageBox.Show(L.F("enc.warn.weak", L.T(levelKey)), L.T("enc.button"),
                                        MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
                }
            }

            int containerCount = 0;
            for (int i = 0; i < files.Count; i++)
            {
                ContainerInfo info;
                if (SealBox.Core.Container.TryProbe(files[i], out info)) containerCount++;
            }
            if (containerCount > 0)
            {
                if (MessageBox.Show(L.F("enc.warn.encrypted", containerCount), L.T("enc.button"),
                                    MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            }

            string outputDir = _outputDir.Value.Trim();
            if (outputDir.Length > 0)
            {
                try { Directory.CreateDirectory(outputDir); }
                catch (Exception ex)
                {
                    SetStatus(L.F("enc.err.outdir", Describe(ex)), Theme.Danger);
                    return;
                }
            }

            bool shred = _shred.Checked;
            if (shred)
            {
                if (MessageBox.Show(L.T("enc.shred.confirm"), L.T("enc.shred.title"),
                                    MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            }

            if (Settings.RememberLast)
            {
                Settings.LastExtension = extension;
                Settings.LastOutputDir = outputDir;
                Settings.Save();
            }

            EncryptOptions options = BuildEncryptOptions(password, master);

            Cancellation = new CancellationTokenSource();
            CancellationToken token = Cancellation.Token;
            SetRunning(true);
            SetProgress(0);
            ResetProgressTracking();
            LastOutputFolder = null;
            OpenFolder.Visible = false;
            SetStatus(L.T("enc.working"), Theme.Muted);

            Task.Run(delegate
            {
                int ok = 0;
                int failed = 0;
                var errors = new List<string>();
                var succeeded = new List<string>();
                string firstOutputDir = null;

                for (int i = 0; i < files.Count; i++)
                {
                    if (token.IsCancellationRequested) break;
                    string file = files[i];
                    int index = i;
                    try
                    {
                        string destinationDir = outputDir.Length > 0
                            ? outputDir
                            : Path.GetDirectoryName(Path.GetFullPath(file));
                        TempCleaner.CleanStale(destinationDir, TimeSpan.FromHours(1));
                        string destination = NameUtil.UniquePath(destinationDir, Path.GetFileName(file) + extension);

                        SealBox.Core.Container.EncryptFile(file, destination, options,
                            delegate (long done, long total) { ReportProgress(file, done, total, index, files.Count); },
                            token);

                        ok++;
                        succeeded.Add(file);
                        if (firstOutputDir == null) firstOutputDir = destinationDir;
                        if (shred)
                        {
                            try
                            {
                                // 先覆写内容再删除，尽量不让原文件留在空闲簇里（SSD 等介质仍不保证）
                                BinUtil.SecureDelete(file, token);
                            }
                            catch (Exception ex)
                            {
                                errors.Add(Path.GetFileName(file) + "：" + ex.Message);
                            }
                        }
                    }
                    catch (OperationCanceledException) { break; }
                    catch (Exception ex)
                    {
                        failed++;
                        errors.Add(Path.GetFileName(file) + "：" + Describe(ex));
                    }
                }

                LastOutputFolder = firstOutputDir;
                bool cancelled = token.IsCancellationRequested;

                PostToUi(delegate
                {
                    SetRunning(false);
                    SetProgress(cancelled ? 0 : 1);
                    if (cancelled) SetStatus(L.F("enc.cancelled", ok), Theme.Warn);
                    else if (failed == 0) SetStatus(L.F("enc.done", ok), Theme.Success);
                    else SetStatus(L.F("enc.donePartial", ok, failed), Theme.Warn);

                    OpenFolder.Visible = ok > 0 && !string.IsNullOrEmpty(LastOutputFolder);
                    for (int i = 0; i < succeeded.Count; i++) List.Remove(succeeded[i]);

                    if (errors.Count > 0) ShowResults("enc.donePartial", ok, failed, errors);
                });
            });
        }
    }

    // ================================================================== 解密页

    internal sealed class PageDecrypt : TaskPage
    {
        private readonly UiText _password;
        private readonly UiText _keyPath;
        private readonly UiText _outputDir;
        private readonly FlatButton _reveal;
        private readonly FlatButton _pickKey;
        private readonly FlatButton _clearKey;
        private readonly FlatButton _browseOut;
        private byte[] _keyMaster;

        public PageDecrypt(AppSettings settings)
            : base(settings, "dec.title", "dec.subtitle", "dec.button", OptionsHeight(3, false), "dec.options")
        {
            List.EmptyText = L.T("dec.empty");

            var body = new TableLayoutPanel();
            body.Dock = DockStyle.Fill;
            body.ColumnCount = 1;
            body.RowCount = 3;
            body.BackColor = Theme.Card;
            body.Margin = new Padding(0);
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            body.RowStyles.Add(new RowStyle(SizeType.Absolute, FieldRowHeight));
            body.RowStyles.Add(new RowStyle(SizeType.Absolute, FieldRowHeight));
            body.RowStyles.Add(new RowStyle(SizeType.Absolute, FieldRowHeight));
            OptionsCard.Controls.Add(body);

            _password = new UiText();
            _password.IsPassword = true;
            _password.SurroundColor = Theme.Card;

            _reveal = new FlatButton("◉", BtnKind.Ghost);
            _reveal.SurroundColor = Theme.Card;
            bool revealed = false;
            _reveal.Click += delegate
            {
                revealed = !revealed;
                _password.RevealPassword = revealed;
                _reveal.Kind = revealed ? BtnKind.Secondary : BtnKind.Ghost;
            };

            var row1 = new TableLayoutPanel();
            row1.Dock = DockStyle.Fill;
            row1.ColumnCount = 2;
            row1.RowCount = 1;
            row1.BackColor = Theme.Card;
            row1.Margin = new Padding(0);
            row1.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            row1.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 64f));
            row1.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            row1.Controls.Add(Field(L.T("dec.password.label"), _password), 0, 0);
            row1.Controls.Add(Field(string.Empty, _reveal), 1, 0);

            _keyPath = new UiText();
            _keyPath.IsReadOnly = true;
            _keyPath.SurroundColor = Theme.Card;

            _pickKey = new FlatButton(L.T("common.choose"), BtnKind.Secondary);
            _pickKey.SurroundColor = Theme.Card;
            _pickKey.Click += delegate { PickKeyFile(); };

            _clearKey = new FlatButton(L.T("common.remove"), BtnKind.Ghost);
            _clearKey.SurroundColor = Theme.Card;
            _clearKey.Click += delegate { ClearKeyFile(); };

            var keyInner = new TableLayoutPanel();
            keyInner.Dock = DockStyle.Fill;
            keyInner.ColumnCount = 3;
            keyInner.RowCount = 1;
            keyInner.BackColor = Theme.Card;
            keyInner.Margin = new Padding(0);
            keyInner.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            keyInner.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Math.Max(UiScale.S(this, 72), UiMetrics.ButtonWidth(this, L.T("common.choose")) + UiScale.S(this, 6))));
            keyInner.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Math.Max(UiScale.S(this, 66), UiMetrics.ButtonWidth(this, L.T("common.remove")) + UiScale.S(this, 6))));
            keyInner.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            _keyPath.Dock = DockStyle.Fill;
            _keyPath.Margin = new Padding(0, 0, 4, 0);
            keyInner.Controls.Add(_keyPath, 0, 0);
            _pickKey.Dock = DockStyle.Fill;
            _pickKey.Margin = new Padding(0);
            keyInner.Controls.Add(_pickKey, 1, 0);
            _clearKey.Dock = DockStyle.Fill;
            _clearKey.Margin = new Padding(0);
            keyInner.Controls.Add(_clearKey, 2, 0);

            var row2 = Field(L.T("dec.keyfile.label"), keyInner);

            _outputDir = new UiText(Settings.RememberLast ? Settings.LastOutputDir : string.Empty);
            _outputDir.SurroundColor = Theme.Card;

            _browseOut = new FlatButton(L.T("common.browse"), BtnKind.Secondary);
            _browseOut.SurroundColor = Theme.Card;
            _browseOut.Click += delegate { BrowseOutputDir(); };

            var outInner = new TableLayoutPanel();
            outInner.Dock = DockStyle.Fill;
            outInner.ColumnCount = 2;
            outInner.RowCount = 1;
            outInner.BackColor = Theme.Card;
            outInner.Margin = new Padding(0);
            outInner.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            outInner.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Math.Max(UiScale.S(this, 72), UiMetrics.ButtonWidth(this, L.T("common.browse")) + UiScale.S(this, 6))));
            outInner.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            _outputDir.Dock = DockStyle.Fill;
            _outputDir.Margin = new Padding(0, 0, 4, 0);
            outInner.Controls.Add(_outputDir, 0, 0);
            _browseOut.Dock = DockStyle.Fill;
            _browseOut.Margin = new Padding(0);
            outInner.Controls.Add(_browseOut, 1, 0);

            var row3 = Field(L.T("dec.outdir.label"), outInner);

            body.Controls.Add(row1, 0, 0);
            body.Controls.Add(row2, 0, 1);
            body.Controls.Add(row3, 0, 2);

            List.FilesChanged += delegate { ShowHint(); };
        }

        protected override string WorkingDetailKey { get { return "dec.workingDetail"; } }

        /// <summary>页面销毁时清掉内存里的密钥材料与密码框内容。</summary>
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                Crypto.Wipe(_keyMaster);
                _keyMaster = null;
                try
                {
                    if (_password != null) _password.Value = string.Empty;
                    if (_keyPath != null) _keyPath.Value = string.Empty;
                }
                catch { }
            }
            base.Dispose(disposing);
        }

        /// <summary>供界面自检工具使用。</summary>
        internal void ProbeSetup(string password)
        {
            _password.Value = password;
        }

        internal void ProbeSetup(string password, string outDir)
        {
            _password.Value = password;
            if (!string.IsNullOrEmpty(outDir)) _outputDir.Value = outDir;
        }

        private void ShowHint()
        {
            if (Running) return;

            IList<string> files = List.Files;
            if (files.Count == 0)
            {
                SetStatus(string.Empty, Theme.Muted);
                return;
            }

            ContainerInfo info = SealBox.Core.Container.Probe(files[0]);
            if (!info.Valid && info.Version != 2)
            {
                SetStatus(L.F("dec.hint.notContainer", "?"), Theme.Warn);
                return;
            }

            string text = info.Mode == KdfMode.Password ? L.T("dec.hint.password")
                        : info.Mode == KdfMode.KeyFile ? L.T("dec.hint.keyfile")
                        : L.T("dec.hint.both");
            if (info.Version == 2) text += L.T("dec.hint.legacy");
            if (files.Count > 1) text = L.F("dec.hint.multi", files.Count, text);
            SetStatus(text, Theme.Muted);
        }

        private void PickKeyFile()
        {
            using (var dialog = new OpenFileDialog())
            {
                dialog.Title = L.T("keys.dlg.pick");
                dialog.Filter = L.T("dlg.filterKey");
                if (dialog.ShowDialog(FindForm()) != DialogResult.OK) return;

                byte[] master = LoadKeyFile(dialog.FileName);
                if (master == null) return;
                Crypto.Wipe(_keyMaster);
                _keyMaster = master;
                _keyPath.Value = dialog.FileName;
                SetStatus(L.F("enc.key.loaded", KeyFile.Fingerprint(master)), Theme.Success);
            }
        }

        private void ClearKeyFile()
        {
            Crypto.Wipe(_keyMaster);
            _keyMaster = null;
            _keyPath.Value = string.Empty;
            SetStatus(L.T("enc.key.cleared"), Theme.Muted);
        }

        private void BrowseOutputDir()
        {
            using (var dialog = new FolderBrowserDialog())
            {
                dialog.Description = L.T("dec.dlg.outdir");
                if (dialog.ShowDialog(FindForm()) == DialogResult.OK) _outputDir.Value = dialog.SelectedPath;
            }
        }

        protected override void Execute()
        {
            var files = List.Files.ToList();
            if (files.Count == 0)
            {
                SetStatus(L.T("enc.warn.noFiles"), Theme.Warn);
                return;
            }

            string password = _password.Value;
            byte[] master = _keyMaster;
            if (string.IsNullOrEmpty(password) && master == null)
            {
                SetStatus(L.T("err.passwordRequired"), Theme.Warn);
                return;
            }

            string outputDir = _outputDir.Value.Trim();
            if (outputDir.Length > 0)
            {
                try { Directory.CreateDirectory(outputDir); }
                catch (Exception ex)
                {
                    SetStatus(L.F("enc.err.outdir", Describe(ex)), Theme.Danger);
                    return;
                }
            }

            if (Settings.RememberLast)
            {
                Settings.LastOutputDir = outputDir;
                Settings.Save();
            }

            var options = new DecryptOptions(password, master);
            options.AllowPartialRecovery = Settings.AllowPartialRecovery;
            options.RestoreTimestamp = Settings.RestoreTimestamp;

            Cancellation = new CancellationTokenSource();
            CancellationToken token = Cancellation.Token;
            SetRunning(true);
            SetProgress(0);
            ResetProgressTracking();
            OpenFolder.Visible = false;
            LastOutputFolder = null;
            SetStatus(L.T("dec.working"), Theme.Muted);

            Task.Run(delegate
            {
                int ok = 0;
                int failed = 0;
                var errors = new List<string>();
                var succeeded = new List<string>();
                var partials = new List<DecryptResult>();
                string firstOutputDir = null;

                for (int i = 0; i < files.Count; i++)
                {
                    if (token.IsCancellationRequested) break;
                    string file = files[i];
                    int index = i;
                    try
                    {
                        string destination = outputDir.Length > 0
                            ? outputDir
                            : Path.GetDirectoryName(Path.GetFullPath(file));
                        // 顺手清掉上次中断留下的 *.part-* 残片（无人占用才会删）
                        TempCleaner.CleanStale(destination);

                        DecryptResult result = SealBox.Core.Container.DecryptFile(file, destination, options,
                            delegate (long done, long total) { ReportProgress(file, done, total, index, files.Count); },
                            token);

                        ok++;
                        succeeded.Add(file);
                        if (result.Partial) partials.Add(result);
                        if (firstOutputDir == null) firstOutputDir = Path.GetDirectoryName(result.OutputPath);
                    }
                    catch (OperationCanceledException) { break; }
                    catch (Exception ex)
                    {
                        failed++;
                        errors.Add(Path.GetFileName(file) + "：" + Describe(ex));
                    }
                }

                LastOutputFolder = firstOutputDir;
                bool cancelled = token.IsCancellationRequested;

                PostToUi(delegate
                {
                    SetRunning(false);
                    SetProgress(cancelled ? 0 : 1);
                    if (cancelled) SetStatus(L.F("dec.cancelled", ok), Theme.Warn);
                    else if (failed == 0) SetStatus(L.F("dec.done", ok), Theme.Success);
                    else SetStatus(L.F("dec.donePartial", ok, failed), Theme.Warn);

                    OpenFolder.Visible = ok > 0 && !string.IsNullOrEmpty(LastOutputFolder);
                    for (int i = 0; i < succeeded.Count; i++) List.Remove(succeeded[i]);

                    for (int i = 0; i < partials.Count; i++) AskPartial(partials[i]);
                    if (errors.Count > 0) ShowResults("dec.donePartial", ok, failed, errors);
                });
            });
        }

        private void AskPartial(DecryptResult result)
        {
            DialogResult answer = MessageBox.Show(
                L.F("dec.partial.body", result.Warning, result.OutputPath),
                L.T("dec.partial.title"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (answer == DialogResult.No)
            {
                // 用户选择丢弃：覆写后再删除，避免半截明文留在磁盘上
                BinUtil.SecureDelete(result.OutputPath);
            }
        }
    }
}
