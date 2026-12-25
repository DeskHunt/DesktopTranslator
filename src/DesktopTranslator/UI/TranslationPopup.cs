using System;
using System.ComponentModel;
using System.Drawing;
using System.Windows.Forms;

namespace DesktopTranslator
{
    public sealed class TranslationPopup : Form
    {
        private Label _lblHeader;
        private Label _lblBrand;
        private TextBox _txt;
        private Button _btnCopy;
        private Button _btnClose;
        private Button _btnAction;
        private Timer _clickTimer;
        private Timer _statusTimer;

        private readonly AppSettings _settings;
        private readonly double _scale;
        private Rectangle _anchor;
        private bool _topRight;
        private bool _prevMouseDown;
        private bool _copyEnabled;
        private bool _hasAction;
        private string _fullTitle = "";
        private string _actionText;
        private Action _action;

        private static readonly Color BgDark = Color.FromArgb(30, 30, 30);
        private static readonly Color BgInput = Color.FromArgb(43, 43, 43);
        private static readonly Color FgText = Color.FromArgb(240, 240, 240);
        private static readonly Color FgMuted = Color.FromArgb(170, 170, 170);
        private static readonly Color FgBrand = Color.FromArgb(125, 125, 125);
        private static readonly Color FgError = Color.FromArgb(235, 135, 135);
        private static readonly Color ButtonBg = Color.FromArgb(58, 58, 58);
        private static readonly Color ButtonBorder = Color.FromArgb(85, 85, 85);
        private static readonly Color Accent = Color.FromArgb(82, 156, 255);

        [Browsable(false)]
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool IsClosedByUser { get; set; }

        public TranslationPopup(Rectangle anchor, AppSettings settings, bool topRightPlacement = false)
        {
            _settings = settings ?? new AppSettings();
            _topRight = topRightPlacement || string.Equals(_settings.PopupPosition, "topright", StringComparison.OrdinalIgnoreCase);
            _anchor = anchor;
            if (_anchor.Width <= 0 || _anchor.Height <= 0) _anchor = new Rectangle(Cursor.Position, new Size(1, 1));
            _scale = DpiHelper.GetScaleAt(new Point(_anchor.Left + _anchor.Width / 2, _anchor.Top + _anchor.Height / 2));

            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            KeyPreview = true;
            BackColor = BgDark;
            DoubleBuffered = true;
            Text = "Desktop Translator";
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            _lblHeader = new Label
            {
                AutoSize = false, BackColor = Color.Transparent, ForeColor = FgMuted,
                Font = new Font("Segoe UI", 9f), Text = "Получение текста…",
                TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true
            };
            Controls.Add(_lblHeader);

            _txt = new TextBox
            {
                Multiline = true, ReadOnly = true, BorderStyle = BorderStyle.None,
                BackColor = BgInput, ForeColor = FgText, Font = new Font("Segoe UI", 10.5f),
                ScrollBars = ScrollBars.Vertical, TabStop = false, WordWrap = true
            };
            Controls.Add(_txt);

            _lblBrand = new Label
            {
                AutoSize = false, BackColor = Color.Transparent, ForeColor = FgBrand,
                Font = new Font("Segoe UI", 8.25f), Text = "DeskHunt",
                TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true
            };
            Controls.Add(_lblBrand);

            _btnCopy = MakeButton("Копировать");
            _btnCopy.Enabled = false;
            _btnCopy.Click += delegate { CopyText(); };
            Controls.Add(_btnCopy);

            _btnClose = MakeButton("Закрыть");
            _btnClose.Click += delegate { Close(); };
            Controls.Add(_btnClose);

            _btnAction = MakeButton("Выбрать область");
            _btnAction.Visible = false;
            _btnAction.Click += delegate
            {
                Action act = _action;
                if (act == null) return;
                Close();
                act();
            };
            Controls.Add(_btnAction);

            KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Escape)
                {
                    e.Handled = true;
                    Close();
                }
            };

            Opacity = Math.Max(20, Math.Min(100, _settings.PopupOpacity)) / 100.0;
            _clickTimer = new Timer { Interval = 55 };
            _clickTimer.Tick += ClickTimer_Tick;
            _prevMouseDown = NativeMethods.IsLeftMouseDown();

            Shown += delegate
            {
                _prevMouseDown = NativeMethods.IsLeftMouseDown();
                _clickTimer.Start();
            };
            FormClosing += delegate(object s, FormClosingEventArgs e)
            {
                if (e.CloseReason == CloseReason.UserClosing) IsClosedByUser = true;
            };
            FormClosed += delegate
            {
                try { _clickTimer.Stop(); _clickTimer.Dispose(); } catch { }
                if (_statusTimer != null) { try { _statusTimer.Stop(); _statusTimer.Dispose(); } catch { } _statusTimer = null; }
            };

            ResizeForText("");
        }

        private int Px(double logical)
        {
            return (int)Math.Round(logical * _scale);
        }

        private Button MakeButton(string text)
        {
            var b = new Button
            {
                Text = text, FlatStyle = FlatStyle.Flat, BackColor = ButtonBg, ForeColor = Color.FromArgb(232, 232, 232),
                Font = new Font("Segoe UI", 9f), TabStop = false, UseVisualStyleBackColor = false, Cursor = Cursors.Hand
            };
            b.FlatAppearance.BorderSize = 1;
            b.FlatAppearance.BorderColor = ButtonBorder;
            b.FlatAppearance.MouseOverBackColor = Color.FromArgb(75, 75, 75);
            b.FlatAppearance.MouseDownBackColor = Color.FromArgb(45, 45, 45);
            return b;
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x08000000; // WS_EX_NOACTIVATE — не забирать фокус у исходного приложения
                cp.ExStyle |= 0x00000080; // WS_EX_TOOLWINDOW — не показывать в Alt+Tab
                return cp;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (var pen = new Pen(Color.FromArgb(78, 78, 78)))
                e.Graphics.DrawRectangle(pen, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
        }

        private void SetAction(string actionText, Action action, bool enabled)
        {
            _hasAction = enabled && !string.IsNullOrWhiteSpace(actionText) && action != null;
            _actionText = actionText;
            _action = _hasAction ? action : null;
            _btnAction.Visible = _hasAction;
            if (_hasAction) _btnAction.Text = actionText;
        }

        public void ShowStatus(string status)
        {
            if (IsDisposed) return;
            _fullTitle = "";
            _lblHeader.ForeColor = FgMuted;
            _lblHeader.Text = status;
            _copyEnabled = false;
            _btnCopy.Enabled = false;
            _txt.Text = "";
            if (_hasAction) SetAction(null, null, false);
            ResizeForText("");
        }

        public void ShowProgress(int done, int total)
        {
            if (IsDisposed) return;
            _lblHeader.Text = total > 1 ? "Перевод текста… " + done + "/" + total : "Перевод текста…";
        }

        public void ShowResult(string translation, string sourceLang, string targetLang)
        {
            if (IsDisposed) return;
            string srcName = LanguageCatalog.GetLanguageName(sourceLang);
            string tgtName = LanguageCatalog.GetLanguageName(targetLang);
            _fullTitle = srcName.Length > 0 ? "Перевод: " + srcName + " → " + tgtName : "Перевод: " + tgtName;
            _lblHeader.ForeColor = FgMuted;
            _lblHeader.Text = _fullTitle;
            _txt.Text = NormalizeNewlines(translation);
            _copyEnabled = true;
            _btnCopy.Enabled = true;
            SetAction(null, null, false);
            ResizeForText(_txt.Text);
        }

        public void ShowMessage(string title, string message, string actionText = null, Action action = null)
        {
            if (IsDisposed) return;
            _fullTitle = title ?? "";
            _lblHeader.ForeColor = FgMuted;
            _lblHeader.Text = _fullTitle;
            _txt.Text = NormalizeNewlines(message);
            _copyEnabled = false;
            _btnCopy.Enabled = false;
            SetAction(actionText, action, true);
            ResizeForText(_txt.Text);
        }

        public void ShowError(string message, string actionText = null, Action action = null)
        {
            if (IsDisposed) return;
            _fullTitle = "Ошибка";
            _lblHeader.ForeColor = FgError;
            _lblHeader.Text = _fullTitle;
            _txt.Text = NormalizeNewlines(message);
            _copyEnabled = false;
            _btnCopy.Enabled = false;
            SetAction(actionText, action, true);
            ResizeForText(_txt.Text);
        }

        public void UpdateAnchor(Rectangle anchor)
        {
            if (anchor.Width <= 0 || anchor.Height <= 0) return;
            _anchor = anchor;
            _topRight = string.Equals(_settings.PopupPosition, "topright", StringComparison.OrdinalIgnoreCase);
            PositionWindow();
        }

        private static string NormalizeNewlines(string s)
        {
            if (s == null) return "";
            return s.Replace("\r\n", "\n").Replace("\r", "\n").Replace("\n", "\r\n");
        }

        private void ResizeForText(string text)
        {
            if (IsDisposed) return;
            try
            {
                Rectangle wa = Screen.FromRectangle(_anchor).WorkingArea;
                int edge = Px(8);
                int maxWidth = Math.Max(Px(320), wa.Width - edge * 2);
                int w = Math.Min(Px(_settings.PopupWidth), maxWidth);
                int margin = Px(14);
                int headerH = Px(20);
                int txtTop = Px(36);
                int btnH = Px(30);
                int bottomPad = Px(12);
                int gap = Px(10);
                int txtW = Math.Max(50, w - margin * 2 - Px(4));
                Size measured = TextRenderer.MeasureText(text ?? "", _txt.Font, new Size(txtW, 100000),
                    TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl);
                int textH = Math.Max(Px(52), measured.Height + Px(12));
                int frame = txtTop + textH + gap + btnH + bottomPad + Px(8);
                int minH = txtTop + Px(52) + gap + btnH + bottomPad + Px(8);
                int maxH = Math.Min(Px(_settings.PopupMaxHeight), Math.Max(minH, wa.Height - edge * 2));
                int formH = Math.Min(frame, maxH);
                if (formH < minH) formH = minH;
                ClientSize = new Size(w, formH);
                LayoutControls(formH);
                PositionWindow();
                Invalidate();
            }
            catch { }
        }

        private void LayoutControls(int formH)
        {
            int w = ClientSize.Width;
            int margin = Px(14);
            _lblHeader.SetBounds(margin, Px(10), Math.Max(10, w - margin * 2), Px(20));
            int txtTop = Px(36);
            int btnH = Px(30);
            int bottomPad = Px(12);
            int btnGap = Px(8);
            int btnY = formH - bottomPad - btnH;
            int txtH = Math.Max(Px(40), btnY - Px(10) - txtTop);
            _txt.SetBounds(margin, txtTop, Math.Max(10, w - margin * 2), txtH);

            int closeW = Px(92);
            int copyW = Px(112);
            _btnClose.SetBounds(w - margin - closeW, btnY, closeW, btnH);
            _btnCopy.SetBounds(_btnClose.Left - btnGap - copyW, btnY, copyW, btnH);

            int rightOfBrand = _btnCopy.Left - btnGap;
            if (_hasAction)
            {
                int actW = Math.Min(Px(200), Math.Max(Px(130), w - margin * 2 - closeW - copyW - btnGap * 2 - Px(90)));
                actW = Math.Min(actW, Math.Max(Px(110), rightOfBrand - margin));
                _btnAction.SetBounds(rightOfBrand - actW, btnY, actW, btnH);
                rightOfBrand = _btnAction.Left - btnGap;
            }
            _lblBrand.SetBounds(margin, btnY + Px(3), Math.Max(Px(40), rightOfBrand - margin), Px(22));
        }

        private static int Clamp(int value, int min, int max)
        {
            if (max < min) return min;
            return value < min ? min : (value > max ? max : value);
        }

        private void PositionWindow()
        {
            Rectangle wa = Screen.FromRectangle(_anchor).WorkingArea;
            int w = Width, h = Height;
            int edge = Px(8), gap = Px(12);
            int minX = wa.Left + edge, maxX = Math.Max(minX, wa.Right - w - edge);
            int minY = wa.Top + edge, maxY = Math.Max(minY, wa.Bottom - h - edge);
            int x, y;
            bool preferTopRight = _topRight || string.Equals(_settings.PopupPosition, "topright", StringComparison.OrdinalIgnoreCase);
            if (preferTopRight)
            {
                x = maxX;
                y = minY;
            }
            else
            {
                int belowY = _anchor.Bottom + gap;
                int aboveY = _anchor.Top - h - gap;
                if (belowY <= wa.Bottom - edge)
                {
                    x = _anchor.Left;
                    y = belowY;
                }
                else if (aboveY >= wa.Top + edge)
                {
                    x = _anchor.Left;
                    y = aboveY;
                }
                else
                {
                    int rightX = _anchor.Right + gap;
                    int leftX = _anchor.Left - gap - w;
                    y = _anchor.Top;
                    if (rightX + w <= wa.Right - edge) x = rightX;
                    else if (leftX >= wa.Left + edge) x = leftX;
                    else { x = _anchor.Left; y = maxY; }
                }
            }
            Location = new Point(Clamp(x, minX, maxX), Clamp(y, minY, maxY));
        }

        private void CopyText()
        {
            if (!_copyEnabled || _txt.Text.Length == 0) return;
            try
            {
                Clipboard.SetText(_txt.Text);
                _lblHeader.Text = "Скопировано";
                if (_statusTimer == null)
                {
                    _statusTimer = new Timer { Interval = 1500 };
                    _statusTimer.Tick += delegate
                    {
                        _statusTimer.Stop();
                        if (!IsDisposed) _lblHeader.Text = _fullTitle;
                    };
                }
                _statusTimer.Stop();
                _statusTimer.Start();
            }
            catch
            {
                _lblHeader.Text = "Не удалось скопировать";
            }
        }

        private void ClickTimer_Tick(object sender, EventArgs e)
        {
            if (IsDisposed) return;
            bool down = NativeMethods.IsLeftMouseDown();
            if (down && !_prevMouseDown)
            {
                Point p = Cursor.Position;
                if (!Bounds.Contains(p))
                {
                    _prevMouseDown = down;
                    IsClosedByUser = true;
                    Close();
                    return;
                }
            }
            _prevMouseDown = down;
        }
    }
}
