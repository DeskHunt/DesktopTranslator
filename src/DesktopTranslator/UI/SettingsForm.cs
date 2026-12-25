using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace DesktopTranslator
{
    public sealed class SettingsForm : Form
    {
        private static readonly Color FormBack = Color.FromArgb(248, 249, 251);
        private static readonly Color PageBack = Color.White;
        private static readonly Color TextColor = Color.FromArgb(24, 28, 36);
        private static readonly Color MutedText = Color.FromArgb(86, 94, 106);
        private static readonly Color BorderColor = Color.FromArgb(203, 210, 220);
        private static readonly Color Primary = Color.FromArgb(37, 99, 235);
        private static readonly Color PrimaryHover = Color.FromArgb(29, 78, 216);
        private static readonly Color PrimaryDown = Color.FromArgb(23, 64, 170);

        private readonly AppSettings _settings;
        private ComboBox _cmbSource, _cmbTarget;
        private CheckBox _chkAutostart, _chkStartupNotification, _chkStartupNotificationOnAutostart;
        private TextBox _txtHotkeySelection, _txtHotkeyRegion, _txtHotkeyFullScreen;
        private CheckBox _chkRegionTranslation, _chkFullScreenTranslation;
        private CheckedListBox _clbOcrLanguages;
        private CheckBox _chkOcrAuto;
        private ComboBox _cmbPreprocess, _cmbMonitorTarget, _cmbCpuSaving;
        private TrackBar _trOpacity;
        private Label _lblOpacityValue;
        private NumericUpDown _numWidth, _numMaxHeight;
        private ComboBox _cmbPosition, _cmbRepeat;
        private Button _btnSave, _btnCancel;
        private Label _lblHotkeySelectionStatus, _lblHotkeyRegionStatus, _lblHotkeyFullScreenStatus, _lblHotkeyCheckSummary;
        private Button _btnResetHotkeys, _btnCheckHotkeys;
        private readonly Action _checkUpdatesAction;
        private readonly IReadOnlyList<HotkeyStatusInfo> _initialHotkeyStatuses;
        private readonly Func<IReadOnlyList<HotkeyStatusInfo>> _hotkeyStatusProvider;
        private readonly Func<HotkeyResetResult> _resetHotkeys;
        private readonly Func<string, string, string, HotkeyResetResult> _applyHotkeys;
        private readonly Action<bool> _hotkeyCaptureState;

        private static readonly Color StatusOk = Color.FromArgb(22, 128, 72);
        private static readonly Color StatusError = Color.FromArgb(190, 50, 50);
        private static readonly Color StatusNeutral = Color.FromArgb(86, 94, 106);

        public AppSettings ResultSettings { get; private set; }
        public bool AutostartEnabled { get { return _chkAutostart.Checked; } }
        [Browsable(false)]
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool ConfirmReset { get; set; } = true;

        public SettingsForm(AppSettings settings, bool autostartEnabled, Action checkUpdatesAction = null,
            IReadOnlyList<HotkeyStatusInfo> initialHotkeyStatuses = null,
            Func<IReadOnlyList<HotkeyStatusInfo>> hotkeyStatusProvider = null,
            Func<HotkeyResetResult> resetHotkeys = null,
            Func<string, string, string, HotkeyResetResult> applyHotkeys = null,
            Action<bool> hotkeyCaptureState = null)
        {
            _settings = (settings ?? new AppSettings()).Clone();
            _checkUpdatesAction = checkUpdatesAction;
            _initialHotkeyStatuses = initialHotkeyStatuses;
            _hotkeyStatusProvider = hotkeyStatusProvider;
            _resetHotkeys = resetHotkeys;
            _applyHotkeys = applyHotkeys;
            _hotkeyCaptureState = hotkeyCaptureState;
            Text = "Настройки Desktop Translator 2.2.1 Portable — DeskHunt";
            Font = new Font("Segoe UI", 9f);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterScreen;
            TopMost = true;
            ClientSize = new Size(700, 690);
            BackColor = FormBack;
            ForeColor = TextColor;
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96f, 96f);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            var header = new Label
            {
                Text = "Настройки программы", Font = new Font("Segoe UI", 13f, FontStyle.Bold),
                ForeColor = TextColor
            };
            header.SetBounds(22, 14, 400, 30);
            Controls.Add(header);
            var dev = new Label { Text = "Desktop Translator 2.2.1 Portable · разработчик DeskHunt", ForeColor = MutedText };
            dev.SetBounds(22, 43, 450, 18);
            Controls.Add(dev);

            var tabs = new TabControl { Font = new Font("Segoe UI", 9f), AccessibleName = "Разделы настроек" };
            tabs.SetBounds(16, 68, 668, 540);
            Controls.Add(tabs);

            var pageMain = MakePage(tabs, "Основные");
            var pageHotkeys = MakePage(tabs, "Горячие клавиши");
            var pageOcr = MakePage(tabs, "Распознавание OCR");
            var pagePopup = MakePage(tabs, "Окно перевода");
            var pageAbout = MakePage(tabs, "О программе");

            BuildMainPage(pageMain, autostartEnabled);
            BuildHotkeysPage(pageHotkeys);
            BuildOcrPage(pageOcr);
            BuildPopupPage(pagePopup);
            BuildAboutPage(pageAbout);

            _btnSave = new Button
            {
                Text = "Сохранить настройки", Font = new Font("Segoe UI", 9f, FontStyle.Bold),
                FlatStyle = FlatStyle.Flat, UseVisualStyleBackColor = false, BackColor = Primary, ForeColor = Color.White,
                Cursor = Cursors.Hand
            };
            _btnSave.FlatAppearance.BorderSize = 0;
            _btnSave.FlatAppearance.MouseOverBackColor = PrimaryHover;
            _btnSave.FlatAppearance.MouseDownBackColor = PrimaryDown;
            _btnSave.SetBounds(410, 632, 190, 38);
            _btnSave.Click += BtnSave_Click;
            Controls.Add(_btnSave);

            _btnCancel = new Button
            {
                Text = "Отмена", FlatStyle = FlatStyle.Flat, UseVisualStyleBackColor = false, BackColor = Color.White,
                ForeColor = TextColor, DialogResult = DialogResult.Cancel, Cursor = Cursors.Hand
            };
            _btnCancel.FlatAppearance.BorderSize = 1;
            _btnCancel.FlatAppearance.BorderColor = BorderColor;
            _btnCancel.SetBounds(610, 632, 78, 38);
            Controls.Add(_btnCancel);

            AcceptButton = _btnSave;
            CancelButton = _btnCancel;
            FormClosed += delegate
            {
                if (_hotkeyCaptureState != null) _hotkeyCaptureState(false);
            };
        }

        private TabPage MakePage(TabControl tabs, string title)
        {
            var page = new TabPage(title) { BackColor = PageBack, ForeColor = TextColor, Padding = new Padding(16) };
            tabs.TabPages.Add(page);
            return page;
        }

        private Label AddLabel(Control parent, string text, int x, int y, int w, int h = 20, bool muted = false, bool bold = false)
        {
            var l = new Label
            {
                Text = text, ForeColor = muted ? MutedText : TextColor, BackColor = Color.Transparent,
                Font = new Font("Segoe UI", 9f, bold ? FontStyle.Bold : FontStyle.Regular)
            };
            l.SetBounds(x, y, w, h);
            parent.Controls.Add(l);
            return l;
        }

        private ComboBox AddCombo(Control parent, int x, int y, int w)
        {
            var c = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Standard,
                BackColor = Color.White, ForeColor = TextColor, Font = new Font("Segoe UI", 9.5f)
            };
            c.SetBounds(x, y, w, 28);
            parent.Controls.Add(c);
            return c;
        }

        private static string[] TargetCodes()
        {
            return LanguageCatalog.TargetLanguages.Select(x => x.Code).ToArray();
        }

        private void BuildMainPage(TabPage p, bool autostartEnabled)
        {
            AddLabel(p, "Исходный язык текста:", 16, 20, 300);
            _cmbSource = AddCombo(p, 16, 44, 360);
            _cmbSource.Items.Add("Авто (определять автоматически)");
            foreach (var l in LanguageCatalog.TargetLanguages) _cmbSource.Items.Add(l.Name + " (" + l.Code + ")");
            _cmbSource.SelectedIndex = 0;
            if (!string.Equals(_settings.SourceLanguage, "auto", StringComparison.OrdinalIgnoreCase))
            {
                for (int i = 0; i < LanguageCatalog.TargetLanguages.Length; i++)
                    if (LanguageCatalog.TargetLanguages[i].Code.Equals(_settings.SourceLanguage, StringComparison.OrdinalIgnoreCase))
                        _cmbSource.SelectedIndex = i + 1;
            }
            AddLabel(p, "При автоматическом режиме язык определяется по тексту при переводе.", 16, 76, 580, 18, true);

            AddLabel(p, "Язык перевода:", 16, 112, 300);
            _cmbTarget = AddCombo(p, 16, 136, 300);
            int targetIdx = 0;
            for (int i = 0; i < LanguageCatalog.TargetLanguages.Length; i++)
            {
                var l = LanguageCatalog.TargetLanguages[i];
                _cmbTarget.Items.Add(l.Name + " (" + l.Code + ")");
                if (l.Code.Equals(_settings.TargetLanguage, StringComparison.OrdinalIgnoreCase)) targetIdx = i;
            }
            _cmbTarget.SelectedIndex = targetIdx;

            _chkAutostart = new CheckBox
            {
                Text = "Запускать Desktop Translator автоматически при входе в Windows",
                ForeColor = TextColor, BackColor = PageBack, Checked = autostartEnabled
            };
            _chkAutostart.SetBounds(16, 190, 590, 26);
            p.Controls.Add(_chkAutostart);

            _chkStartupNotification = new CheckBox
            {
                Text = "Показывать уведомление при запуске программы",
                ForeColor = TextColor, BackColor = PageBack, Checked = _settings.ShowStartupNotification
            };
            _chkStartupNotification.SetBounds(16, 218, 590, 24);
            _chkStartupNotification.CheckedChanged += delegate
            {
                if (_chkStartupNotificationOnAutostart != null)
                    _chkStartupNotificationOnAutostart.Enabled = _chkStartupNotification.Checked;
            };
            p.Controls.Add(_chkStartupNotification);

            _chkStartupNotificationOnAutostart = new CheckBox
            {
                Text = "Показывать уведомление также при автозапуске Windows",
                ForeColor = TextColor, BackColor = PageBack,
                Checked = _settings.ShowStartupNotificationOnAutostart && _settings.ShowStartupNotification,
                Enabled = _settings.ShowStartupNotification
            };
            _chkStartupNotificationOnAutostart.SetBounds(34, 243, 572, 24);
            p.Controls.Add(_chkStartupNotificationOnAutostart);

            var note = AddLabel(p,
                "Язык перевода применяется ко всем трём режимам: выделенный текст, область экрана и весь экран.\r\n" +
                "Исходный язык можно определить автоматически или указать вручную.",
                16, 274, 600, 32, true);
            note.AutoEllipsis = false;

            AddLabel(p, "Автозапуск по умолчанию выключен. Настройки хранятся в %LOCALAPPDATA%\\DeskHunt\\DesktopTranslator независимо от папки EXE.\r\nПеред удалением или перемещением DesktopTranslator.exe сначала отключите автозапуск.",
                16, 312, 600, 34, true);

            var privacy = AddLabel(p,
                "Конфиденциальность: изображения экрана обрабатываются локально (OCR) и никуда не отправляются.\r\n" +
                "На внешний сервис перевода отправляется только текст, предназначенный для перевода.",
                16, 356, 600, 32, true);
            privacy.AutoEllipsis = false;
        }

        private TextBox AddHotkeyBox(TabPage p, string label, string value, int y)
        {
            AddLabel(p, label, 16, y, 420);
            var box = new TextBox
            {
                ReadOnly = true, BorderStyle = BorderStyle.FixedSingle, BackColor = Color.White, ForeColor = TextColor,
                Font = new Font("Segoe UI", 10f, FontStyle.Bold)
            };
            box.SetBounds(16, y + 24, 240, 30);
            box.Text = value;
            box.KeyDown += HotkeyBox_KeyDown;
            box.Enter += delegate
            {
                box.BackColor = Color.FromArgb(232, 240, 255);
                if (_hotkeyCaptureState != null) _hotkeyCaptureState(true);
            };
            box.Leave += delegate
            {
                box.BackColor = Color.White;
                if (_hotkeyCaptureState != null) _hotkeyCaptureState(false);
            };
            p.Controls.Add(box);
            return box;
        }

        private Label AddHotkeyStatusLabel(TabPage p, int y)
        {
            var label = new Label
            {
                Text = "Статус: не проверено", ForeColor = StatusNeutral, BackColor = Color.Transparent,
                Font = new Font("Segoe UI", 9f), AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft
            };
            label.SetBounds(276, y, 344, 24);
            p.Controls.Add(label);
            return label;
        }

        private static Button MakeFlatButton(string text, int x, int y, int w)
        {
            var b = new Button
            {
                Text = text, FlatStyle = FlatStyle.Flat, BackColor = Color.White, ForeColor = TextColor,
                UseVisualStyleBackColor = false, Cursor = Cursors.Hand
            };
            b.FlatAppearance.BorderColor = BorderColor;
            b.SetBounds(x, y, w, 32);
            return b;
        }

        private void BuildHotkeysPage(TabPage p)
        {
            AddLabel(p, "Нажмите на поле и введите новое сочетание (Ctrl/Alt/Shift/Win + клавиша).\r\nBackspace или Delete отключает клавишу. Изменения применяются сразу.",
                16, 6, 610, 38, true);
            _txtHotkeySelection = AddHotkeyBox(p, "Перевод выделенного текста:", _settings.HotkeySelection, 46);
            _lblHotkeySelectionStatus = AddHotkeyStatusLabel(p, 74);
            _txtHotkeyRegion = AddHotkeyBox(p, "Перевод области экрана:", _settings.HotkeyRegion, 108);
            _lblHotkeyRegionStatus = AddHotkeyStatusLabel(p, 136);
            _txtHotkeyFullScreen = AddHotkeyBox(p, "Перевод всего экрана:", _settings.HotkeyFullScreen, 170);
            _lblHotkeyFullScreenStatus = AddHotkeyStatusLabel(p, 198);

            _btnResetHotkeys = MakeFlatButton("Сбросить стандартные комбинации", 16, 232, 300);
            _btnResetHotkeys.Click += BtnResetHotkeys_Click;
            p.Controls.Add(_btnResetHotkeys);

            _btnCheckHotkeys = MakeFlatButton("Проверить горячие клавиши", 328, 232, 240);
            _btnCheckHotkeys.Click += BtnCheckHotkeys_Click;
            p.Controls.Add(_btnCheckHotkeys);

            _lblHotkeyCheckSummary = new Label
            {
                Text = "", ForeColor = MutedText, BackColor = Color.Transparent, Font = new Font("Segoe UI", 9f),
                AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft
            };
            _lblHotkeyCheckSummary.SetBounds(16, 270, 610, 22);
            p.Controls.Add(_lblHotkeyCheckSummary);

            AddLabel(p, "Отключённые горячие клавиши не влияют на работу соответствующих функций — они доступны из меню трея.\r\nЕсли сочетание занято другой программой, оно не сохранится: прежняя рабочая комбинация останется зарегистрированной.\r\nРегистрация глобальная и работает при открытых и закрытых настройках, в фоне и в других приложениях. Все три сочетания должны быть разными.",
                16, 300, 610, 92, true);

            List<HotkeyStatusInfo> initial = null;
            if (_initialHotkeyStatuses != null) initial = _initialHotkeyStatuses.ToList();
            ShowHotkeyStatuses(initial, initial == null ? "Статус регистрации доступен из главного окна программы." : "Проверьте регистрацию кнопкой «Проверить горячие клавиши».");
        }

        private void ShowHotkeyStatuses(IEnumerable<HotkeyStatusInfo> statuses, string summary = null)
        {
            var all = statuses == null ? new List<HotkeyStatusInfo>() : statuses.ToList();
            ApplyHotkeyStatus(HotkeyAction.TranslateSelection, _lblHotkeySelectionStatus, all);
            ApplyHotkeyStatus(HotkeyAction.TranslateRegion, _lblHotkeyRegionStatus, all);
            ApplyHotkeyStatus(HotkeyAction.TranslateFullScreen, _lblHotkeyFullScreenStatus, all);
            if (summary != null && _lblHotkeyCheckSummary != null) _lblHotkeyCheckSummary.Text = summary;
        }

        private static void ApplyHotkeyStatus(HotkeyAction action, Label label, List<HotkeyStatusInfo> statuses)
        {
            if (label == null) return;
            HotkeyStatusInfo info = statuses.FirstOrDefault(x => x.Action == action);
            if (info == null)
            {
                label.Text = "Статус: нет данных";
                label.ForeColor = StatusNeutral;
                return;
            }
            label.Text = "Статус: " + info.DisplayStatus + (info.Win32Error != 0 ? " (" + info.Win32Error + ")" : "");
            label.ForeColor = info.Registered ? StatusOk :
                (info.State == HotkeyRegistrationState.NotRegistered || info.State == HotkeyRegistrationState.Disabled ? StatusNeutral : StatusError);
        }

        private void BtnResetHotkeys_Click(object sender, EventArgs e)
        {
            if (_resetHotkeys == null)
            {
                _txtHotkeySelection.Text = AppSettings.DefaultHotkeySelection;
                _txtHotkeyRegion.Text = AppSettings.DefaultHotkeyRegion;
                _txtHotkeyFullScreen.Text = AppSettings.DefaultHotkeyFullScreen;
                return;
            }
            if (ConfirmReset)
            {
                DialogResult answer = MessageBox.Show(this,
                    "Сбросить горячие клавиши на стандартные:\r\n\r\n" +
                    "Перевод выделенного текста — " + AppSettings.DefaultHotkeySelection + "\r\n" +
                    "Перевод области экрана — " + AppSettings.DefaultHotkeyRegion + "\r\n" +
                    "Перевод всего экрана — " + AppSettings.DefaultHotkeyFullScreen + "\r\n\r\n" +
                    "Сочетания будут сразу зарегистрированы и сохранены.",
                    "Сброс горячих клавиш", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                if (answer != DialogResult.Yes) return;
            }
            if (_hotkeyCaptureState != null) _hotkeyCaptureState(false);
            HotkeyResetResult result = _resetHotkeys();
            if (result == null) return;
            ShowHotkeyStatuses(result.Statuses);
            if (result.Ok)
            {
                _txtHotkeySelection.Text = AppSettings.DefaultHotkeySelection;
                _txtHotkeyRegion.Text = AppSettings.DefaultHotkeyRegion;
                _txtHotkeyFullScreen.Text = AppSettings.DefaultHotkeyFullScreen;
                _lblHotkeyCheckSummary.Text = "Стандартные комбинации Ctrl+F1 / F2 / F3 применены и зарегистрированы.";
                _lblHotkeyCheckSummary.ForeColor = StatusOk;
            }
            else
            {
                _txtHotkeySelection.Text = result.ActualSelection;
                _txtHotkeyRegion.Text = result.ActualRegion;
                _txtHotkeyFullScreen.Text = result.ActualFullScreen;
                _lblHotkeyCheckSummary.Text = "Сброс не выполнен: прежние рабочие сочетания сохранены.";
                _lblHotkeyCheckSummary.ForeColor = StatusError;
            }
            _btnCheckHotkeys.Focus();
        }

        private void ApplyCapturedHotkeys()
        {
            if (_applyHotkeys == null) return;
            try
            {
                // Возобновляем действие старых клавиш перед транзакционной заменой.
                if (_hotkeyCaptureState != null) _hotkeyCaptureState(false);
                HotkeyResetResult result = _applyHotkeys(_txtHotkeySelection.Text, _txtHotkeyRegion.Text, _txtHotkeyFullScreen.Text);
                if (result == null) return;
                ShowHotkeyStatuses(result.Statuses);
                if (result.Ok)
                {
                    _txtHotkeySelection.Text = result.ActualSelection;
                    _txtHotkeyRegion.Text = result.ActualRegion;
                    _txtHotkeyFullScreen.Text = result.ActualFullScreen;
                    _lblHotkeyCheckSummary.Text = string.IsNullOrWhiteSpace(result.ActualSelection) && string.IsNullOrWhiteSpace(result.ActualRegion) && string.IsNullOrWhiteSpace(result.ActualFullScreen)
                        ? "Все горячие клавиши отключены. Функции доступны из меню трея."
                        : "Сочетания применены, зарегистрированы и сохранены.";
                    _lblHotkeyCheckSummary.ForeColor = StatusOk;
                }
                else
                {
                    _txtHotkeySelection.Text = result.ActualSelection;
                    _txtHotkeyRegion.Text = result.ActualRegion;
                    _txtHotkeyFullScreen.Text = result.ActualFullScreen;
                    _lblHotkeyCheckSummary.Text = "Сочетание не применено: прежние рабочие клавиши сохранены.";
                    _lblHotkeyCheckSummary.ForeColor = StatusError;
                }
            }
            finally
            {
                if (!IsDisposed) _btnCheckHotkeys.Focus();
            }
        }

        private void BtnCheckHotkeys_Click(object sender, EventArgs e)
        {
            if (_hotkeyStatusProvider == null)
            {
                _lblHotkeyCheckSummary.Text = "Проверка недоступна в этом окне.";
                _lblHotkeyCheckSummary.ForeColor = StatusNeutral;
                return;
            }
            try
            {
                var statuses = _hotkeyStatusProvider().ToList();
                ShowHotkeyStatuses(statuses);
                int registered = statuses.Count(x => x.Registered);
                int enabled = statuses.Count(x => x.State != HotkeyRegistrationState.Disabled);
                int disabled = statuses.Count - enabled;
                _lblHotkeyCheckSummary.Text = "Проверено: зарегистрировано " + registered + " из " + enabled + "." +
                                              (disabled > 0 ? " Отключено режимов: " + disabled + "." : "");
                _lblHotkeyCheckSummary.ForeColor = registered == enabled ? StatusOk : StatusError;
            }
            catch (Exception ex)
            {
                _lblHotkeyCheckSummary.Text = "Ошибка проверки: " + ex.Message;
                _lblHotkeyCheckSummary.ForeColor = StatusError;
            }
        }

        private sealed class MonitorTargetItem
        {
            public string Target;
            public string Display;
            public override string ToString() { return Display; }
        }

        private void BuildOcrPage(TabPage p)
        {
            AddLabel(p, "Режимы перевода с распознаванием текста (OCR):", 16, 12, 500, 20, false, true);
            _chkRegionTranslation = new CheckBox
            {
                Text = "Разрешить перевод области экрана", ForeColor = TextColor, BackColor = PageBack,
                Checked = _settings.RegionTranslationEnabled
            };
            _chkRegionTranslation.SetBounds(16, 38, 600, 24);
            p.Controls.Add(_chkRegionTranslation);

            _chkFullScreenTranslation = new CheckBox
            {
                Text = "Разрешить перевод всего экрана", ForeColor = TextColor, BackColor = PageBack,
                Checked = _settings.FullScreenTranslationEnabled
            };
            _chkFullScreenTranslation.SetBounds(16, 64, 600, 24);
            p.Controls.Add(_chkFullScreenTranslation);

            AddLabel(p, "Перевод выделенного текста работает всегда и в OCR не нуждается. Для отключённого режима его горячая клавиша не регистрируется, а пункт в меню трея становится недоступен.",
                16, 94, 610, 34, true);

            AddLabel(p, "Языки распознавания (модели Tesseract):", 16, 136, 400);
            _clbOcrLanguages = new CheckedListBox
            {
                CheckOnClick = true, BackColor = Color.White, ForeColor = TextColor, BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Segoe UI", 9f), IntegralHeight = false
            };
            _clbOcrLanguages.SetBounds(16, 158, 310, 196);
            var selected = _settings.GetOcrLanguageList();
            foreach (var opt in LanguageCatalog.OcrLanguages)
                _clbOcrLanguages.Items.Add(opt, selected.Contains(opt.Code, StringComparer.OrdinalIgnoreCase));
            p.Controls.Add(_clbOcrLanguages);

            _chkOcrAuto = new CheckBox
            {
                Text = "Автоматически подбирать языки по письменности (OSD)", ForeColor = TextColor, BackColor = PageBack,
                Checked = _settings.OcrAutoLanguage
            };
            _chkOcrAuto.SetBounds(346, 154, 300, 38);
            p.Controls.Add(_chkOcrAuto);
            AddLabel(p, "Без автоподбора — только отмеченные языки.", 346, 192, 300, 18, true);

            AddLabel(p, "Улучшение изображения перед распознаванием:", 346, 218, 300);
            _cmbPreprocess = AddCombo(p, 346, 242, 290);
            _cmbPreprocess.Items.AddRange(new object[] { "Выключено", "Автоматически", "Всегда" });
            _cmbPreprocess.SelectedIndex = _settings.OcrPreprocess == "always" ? 2 : (_settings.OcrPreprocess == "off" ? 0 : 1);

            AddLabel(p, "Перевод всего экрана — монитор:", 346, 284, 300);
            _cmbMonitorTarget = AddCombo(p, 346, 308, 290);
            string activeTarget = _settings.FullScreenTarget;
            bool targetFound = false;
            _cmbMonitorTarget.Items.Add(new MonitorTargetItem { Target = "current", Display = "Текущий монитор (под курсором)" });
            int targetIndex = 0;
            if (string.Equals(activeTarget, "current", StringComparison.OrdinalIgnoreCase)) targetFound = true;
            foreach (MonitorChoice mc in MonitorManager.GetChoices())
            {
                _cmbMonitorTarget.Items.Add(new MonitorTargetItem { Target = mc.Target, Display = mc.DisplayName });
                if (string.Equals(activeTarget, mc.Target, StringComparison.OrdinalIgnoreCase))
                {
                    targetIndex = _cmbMonitorTarget.Items.Count - 1;
                    targetFound = true;
                }
            }
            _cmbMonitorTarget.Items.Add(new MonitorTargetItem { Target = "all", Display = "Все мониторы" });
            if (string.Equals(activeTarget, "all", StringComparison.OrdinalIgnoreCase))
            {
                targetIndex = _cmbMonitorTarget.Items.Count - 1;
                targetFound = true;
            }
            _cmbMonitorTarget.SelectedIndex = targetFound ? targetIndex : 0;

            AddLabel(p,
                "Ручной выбор языков — основной и самый точный режим; по умолчанию русский + английский.\r\n" +
                "Автоподбор по письменности помогает для смешанных интерфейсов, но не различает близкие языки.\r\n" +
                "Распознавание выполняется локально, изображения не отправляются в интернет.",
                16, 372, 610, 54, true);

            AddLabel(p, "Экономия CPU при распознавании:", 16, 438, 330);
            _cmbCpuSaving = AddCombo(p, 16, 460, 330);
            _cmbCpuSaving.Items.AddRange(new object[]
            {
                "Быстро — без ограничения",
                "Сбалансированно — 50% одного ядра",
                "Экономно — 25% одного ядра"
            });
            _cmbCpuSaving.SelectedIndex = _settings.OcrCpuSaving == OcrCpuLimiter.ModeBalanced ? 1 :
                (_settings.OcrCpuSaving == OcrCpuLimiter.ModeEco ? 2 : 0);
            AddLabel(p,
                "Экономия CPU увеличивает время распознавания. Ограничивается только OCR-процесс (Ctrl+F2, Ctrl+F3); снижается средняя нагрузка, кратковременные всплески возможны. Ctrl+F1 не ограничивается.",
                360, 438, 292, 70, true);
        }

        private void BuildPopupPage(TabPage p)
        {
            AddLabel(p, "Непрозрачность окна перевода:", 16, 16, 300);
            _lblOpacityValue = new Label { Text = _settings.PopupOpacity + "%", ForeColor = Primary, Font = new Font("Segoe UI", 10f, FontStyle.Bold), TextAlign = ContentAlignment.MiddleRight };
            _lblOpacityValue.SetBounds(430, 14, 80, 22);
            p.Controls.Add(_lblOpacityValue);
            _trOpacity = new TrackBar { Minimum = 20, Maximum = 100, TickFrequency = 10, LargeChange = 10, SmallChange = 5, AutoSize = false, BackColor = PageBack };
            _trOpacity.SetBounds(16, 40, 494, 42);
            _trOpacity.Value = Math.Max(20, Math.Min(100, _settings.PopupOpacity));
            _trOpacity.ValueChanged += delegate { _lblOpacityValue.Text = _trOpacity.Value + "%"; };
            p.Controls.Add(_trOpacity);
            AddLabel(p, "20% — почти прозрачное окно, 100% — полностью непрозрачное.", 16, 84, 500, 18, true);

            AddLabel(p, "Ширина окна, пикселей:", 16, 122, 240);
            _numWidth = new NumericUpDown { Minimum = 360, Maximum = 1000, Increment = 20, Value = Math.Max(360, Math.Min(1000, _settings.PopupWidth)), BackColor = Color.White, ForeColor = TextColor };
            _numWidth.SetBounds(16, 146, 120, 28);
            p.Controls.Add(_numWidth);

            AddLabel(p, "Максимальная высота, пикселей:", 170, 122, 260);
            _numMaxHeight = new NumericUpDown { Minimum = 220, Maximum = 1200, Increment = 20, Value = Math.Max(220, Math.Min(1200, _settings.PopupMaxHeight)), BackColor = Color.White, ForeColor = TextColor };
            _numMaxHeight.SetBounds(170, 146, 120, 28);
            p.Controls.Add(_numMaxHeight);

            AddLabel(p, "Позиционирование:", 16, 194, 240);
            _cmbPosition = AddCombo(p, 16, 218, 300);
            _cmbPosition.Items.AddRange(new object[] { "Авто — рядом с источником", "Рядом с курсором", "Справа вверху экрана" });
            _cmbPosition.SelectedIndex = _settings.PopupPosition == "cursor" ? 1 : (_settings.PopupPosition == "topright" ? 2 : 0);

            AddLabel(p, "Поведение при повторном вызове:", 346, 194, 280);
            _cmbRepeat = AddCombo(p, 346, 218, 290);
            _cmbRepeat.Items.AddRange(new object[] { "Отменить текущую операцию и начать новую", "Игнорировать повторный вызов" });
            _cmbRepeat.SelectedIndex = _settings.RepeatInvocation == "ignore" ? 1 : 0;

            AddLabel(p, "Длинный перевод прокручивается внутри окна. Кнопка «Копировать» копирует только итоговый перевод.",
                16, 290, 610, 36, true);
        }

        private void BuildAboutPage(TabPage p)
        {
            AddLabel(p, "Desktop Translator 2.2.1 Portable", 16, 20, 400, 28, false, true).Font = new Font("Segoe UI", 13f, FontStyle.Bold);
            AddLabel(p, "Разработчик: DeskHunt", 16, 56, 400);
            AddLabel(p, "Версия: " + (System.Reflection.Assembly.GetExecutingAssembly().GetName().Version ?? new Version(2, 1, 5, 0)), 16, 80, 400);

            var repo = new UpdateService().Repository;
            string url = "https://github.com/" + repo;
            var link = new LinkLabel { Text = "GitHub: " + url, AutoSize = true, LinkColor = Primary, ActiveLinkColor = PrimaryDown };
            link.SetBounds(16, 110, 600, 22);
            link.LinkClicked += delegate { try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { } };
            p.Controls.Add(link);

            var btnUpdate = new Button
            {
                Text = "Проверить обновления", FlatStyle = FlatStyle.Flat, BackColor = Color.White, ForeColor = TextColor,
                UseVisualStyleBackColor = false, Cursor = Cursors.Hand
            };
            btnUpdate.FlatAppearance.BorderColor = BorderColor;
            btnUpdate.SetBounds(16, 144, 200, 32);
            btnUpdate.Click += delegate { if (_checkUpdatesAction != null) _checkUpdatesAction(); };
            p.Controls.Add(btnUpdate);

            AddLabel(p,
                "Конфиденциальность и внешние сервисы\r\n\r\n" +
                "• Распознавание текста с изображений экрана выполняется локально (Tesseract OCR).\r\n" +
                "• Скриншоты не отправляются на серверы перевода и не сохраняются на диск.\r\n" +
                "• На внешний сервис Google Translate отправляется только текст, предназначенный для перевода.\r\n" +
                "• В OCR-режиме буфер обмена не изменяется.\r\n" +
                "• Журнал содержит только технические события, длины текста и коды языков, без содержимого.",
                16, 194, 610, 160, true);
        }

        private void HotkeyBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Tab) return;
            e.Handled = true;
            e.SuppressKeyPress = true;
            bool winDown = NativeMethods.IsKeyDown(NativeMethods.VK_LWIN) || NativeMethods.IsKeyDown(NativeMethods.VK_RWIN);
            HandleHotkeyKey(sender as TextBox, e.KeyCode, Control.ModifierKeys, winDown);
        }

        private void HandleHotkeyKey(TextBox box, Keys key, Keys modifiers, bool winDown)
        {
            if (box == null) return;
            if ((key == Keys.Back || key == Keys.Delete) && modifiers == Keys.None)
            {
                // Пустое поле означает «Отключено»; комбинация не подставляется автоматически.
                box.Text = "";
                ApplyCapturedHotkeys();
                return;
            }
            string captured = HotkeyGesture.Capture(key, modifiers, winDown);
            if (captured != null)
            {
                box.Text = captured;
                ApplyCapturedHotkeys();
            }
        }

        private void BtnSave_Click(object sender, EventArgs e)
        {
            uint mods, vk;
            var boxes = new[] { _txtHotkeySelection, _txtHotkeyRegion, _txtHotkeyFullScreen };
            foreach (var box in boxes)
            {
                if (string.IsNullOrWhiteSpace(box.Text)) continue; // пустое поле = отключённая комбинация
                if (!HotkeyGesture.TryParse(box.Text, out mods, out vk))
                {
                    MessageBox.Show(this, "Некорректная горячая клавиша «" + box.Text + "». Кликните в поле и нажмите сочетание с Ctrl, Alt, Shift или Win, либо нажмите Backspace/Delete, чтобы отключить комбинацию.",
                        "Настройки Desktop Translator", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    box.Focus();
                    return;
                }
            }
            string[] combos =
            {
                string.IsNullOrWhiteSpace(_txtHotkeySelection.Text) ? "" : HotkeyGesture.Normalize(_txtHotkeySelection.Text),
                string.IsNullOrWhiteSpace(_txtHotkeyRegion.Text) ? "" : HotkeyGesture.Normalize(_txtHotkeyRegion.Text),
                string.IsNullOrWhiteSpace(_txtHotkeyFullScreen.Text) ? "" : HotkeyGesture.Normalize(_txtHotkeyFullScreen.Text)
            };
            var activeCombos = combos.Where(c => c.Length > 0).ToList();
            if (activeCombos.Distinct(StringComparer.OrdinalIgnoreCase).Count() != activeCombos.Count)
            {
                MessageBox.Show(this, "Активные горячие клавиши должны быть разными. Очистите лишнее поле или выберите другое сочетание.",
                    "Настройки Desktop Translator", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            var s = _settings.Clone();
            s.SourceLanguage = _cmbSource.SelectedIndex <= 0 ? "auto" : LanguageCatalog.TargetLanguages[_cmbSource.SelectedIndex - 1].Code;
            s.TargetLanguage = LanguageCatalog.TargetLanguages[Math.Max(0, _cmbTarget.SelectedIndex)].Code;
            s.HotkeySelection = combos[0];
            s.HotkeyRegion = combos[1];
            s.HotkeyFullScreen = combos[2];
            s.RegionTranslationEnabled = _chkRegionTranslation.Checked;
            s.FullScreenTranslationEnabled = _chkFullScreenTranslation.Checked;
            var langs = _clbOcrLanguages.CheckedItems.OfType<OcrLanguageOption>().Select(x => x.Code).ToList();
            if (langs.Count == 0)
            {
                MessageBox.Show(this, "Выберите хотя бы один язык распознавания OCR.", "Настройки Desktop Translator", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            s.OcrLanguages = string.Join("+", langs);
            s.OcrAutoLanguage = _chkOcrAuto.Checked;
            s.OcrPreprocess = _cmbPreprocess.SelectedIndex == 2 ? "always" : (_cmbPreprocess.SelectedIndex == 0 ? "off" : "auto");
            s.OcrCpuSaving = _cmbCpuSaving.SelectedIndex == 1 ? OcrCpuLimiter.ModeBalanced :
                (_cmbCpuSaving.SelectedIndex == 2 ? OcrCpuLimiter.ModeEco : OcrCpuLimiter.ModeFast);
            var monitorItem = _cmbMonitorTarget.SelectedItem as MonitorTargetItem;
            s.FullScreenTarget = monitorItem != null ? monitorItem.Target : "current";
            s.ShowStartupNotification = _chkStartupNotification.Checked;
            s.ShowStartupNotificationOnAutostart = _chkStartupNotification.Checked && _chkStartupNotificationOnAutostart.Checked;
            s.PopupOpacity = _trOpacity.Value;
            s.PopupWidth = (int)_numWidth.Value;
            s.PopupMaxHeight = (int)_numMaxHeight.Value;
            s.PopupPosition = _cmbPosition.SelectedIndex == 1 ? "cursor" : (_cmbPosition.SelectedIndex == 2 ? "topright" : "auto");
            s.RepeatInvocation = _cmbRepeat.SelectedIndex == 1 ? "ignore" : "cancel";
            s.Normalize();
            ResultSettings = s;
            DialogResult = DialogResult.OK;
            Close();
        }
    }
}
