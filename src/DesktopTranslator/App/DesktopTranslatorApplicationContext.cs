using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DesktopTranslator
{
    public sealed class DesktopTranslatorApplicationContext : ApplicationContext
    {
        private readonly string _baseDir;
        private readonly ConfigManager _config;
        private AppSettings _settings;
        private readonly OperationCoordinator _coordinator = new OperationCoordinator();
        private readonly GlobalHotkeyManager _hotkeys;
        // Сервисы создаются по требованию: в режиме трея не загружаются сеть, OCR и UpdateService.
        private TranslatorService _translator;
        private SelectedTextService _selection;
        private ScreenCaptureService _capture;
        private ScreenTextRecognizer _ocr;
        private UpdateService _updates;

        private TranslatorService Translator
        {
            get { return _translator ?? (_translator = new TranslatorService(new GoogleTranslationProvider())); }
        }

        private SelectedTextService Selection
        {
            get { return _selection ?? (_selection = new SelectedTextService()); }
        }

        private ScreenCaptureService Capture
        {
            get { return _capture ?? (_capture = new ScreenCaptureService()); }
        }

        private ScreenTextRecognizer Ocr
        {
            get { return _ocr ?? (_ocr = new ScreenTextRecognizer()); }
        }

        private UpdateService Updates
        {
            get { return _updates ?? (_updates = new UpdateService()); }
        }

        private NotifyIcon _tray;
        private Icon _trayIcon;
        private ContextMenuStrip _menu;
        private ToolStripMenuItem _miSelection, _miRegion, _miFullScreen;
        private TranslationPopup _popup;
        private OperationToken _popupToken;
        private bool _pickingRegion;
        private bool _pendingExit;
        private bool _exiting;
        private SettingsForm _activeSettings;
        private readonly bool _startedFromAutostart;
        private readonly bool _selfElevated = ProcessElevation.IsCurrentProcessElevated();
        private readonly bool _silentStartup;
        private readonly IntPtr _retrySelectionWindow = IntPtr.Zero;
        private bool _elevationPromptDeclined;
        private bool _restartInProgress;
        private System.Windows.Forms.Timer _startupNotifyTimer;
        private System.Windows.Forms.Timer _retrySelectionTimer;
        private readonly Control _uiInvoker;
        private readonly EventWaitHandle _activationEvent;
        private readonly ManualResetEvent _activationStop = new ManualResetEvent(false);
        private Thread _activationThread;

        public DesktopTranslatorApplicationContext(EventWaitHandle activationEvent = null, bool startedFromAutostart = false,
            long retrySelectionWindow = 0, bool silentStartup = false)
        {
            AppPaths.Initialize();
            _baseDir = AppPaths.DataDir;
            _activationEvent = activationEvent;
            _startedFromAutostart = startedFromAutostart;
            _silentStartup = silentStartup;
            if (retrySelectionWindow != 0) _retrySelectionWindow = new IntPtr(retrySelectionWindow);
            AutostartManager.NormalizeAutostartArgument(Application.ExecutablePath);
            _config = new ConfigManager(_baseDir);
            _settings = _config.Load();
            AppLog.Configure(_baseDir, _settings.LoggingEnabled);
            HotkeyLog.Configure(_baseDir, _settings.LoggingEnabled);
            HotkeyLog.Info("Application startup (portable 2.2.1): dataDir=" + _baseDir + "; settings loaded from " + _config.Path +
                           "; startedFromAutostart=" + _startedFromAutostart +
                           "; elevatedSelf=" + _selfElevated +
                           "; retrySelection=0x" + _retrySelectionWindow.ToInt64().ToString("X") +
                           "; silentStartup=" + _silentStartup +
                           "; selection='" + _settings.HotkeySelection + "', region='" + _settings.HotkeyRegion +
                           "', fullscreen='" + _settings.HotkeyFullScreen + "'");
            _hotkeys = new GlobalHotkeyManager();

            _hotkeys.Pressed += OnHotkeyPressed;
            SetupTray();
            UpdateTrayTexts();
            UpdateTrayEnabled();

            var failures = _hotkeys.RegisterInitial(_settings);
            var startupStatuses = _hotkeys.GetStatuses();
            int startupRegistered = startupStatuses.Count(s => s.Registered);
            int startupDisabled = startupStatuses.Count(s => s.State == HotkeyRegistrationState.Disabled);
            string startupSummary = "Startup finished: registered=" + startupRegistered + "/3, disabledHotkeys=" + startupDisabled + ", failures=" + failures.Count;
            if (failures.Count > 0)
            {
                string msg = "Не удалось зарегистрировать некоторые горячие клавиши:\n\n" + string.Join("\n", failures) +
                             "\n\nЭти действия доступны из меню значка в трее. Изменить сочетания можно в настройках.";
                AppLog.Warn("Hotkey registration failures: " + failures.Count);
                HotkeyLog.Warn(startupSummary);
                MessageBox.Show(msg, "Desktop Translator", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            else
            {
                HotkeyLog.Info(startupSummary);
            }
            _uiInvoker = new Control();
            _uiInvoker.CreateControl();
            AppLog.Info("Desktop Translator 2.2.1 Portable started. Update repository=" + UpdateService.ConfiguredRepository);
            StartActivationListener();
            ScheduleStartupNotification();
            ScheduleElevatedSelectionRetry();
        }

        public static bool ShouldShowStartupNotification(AppSettings settings, bool startedFromAutostart)
        {
            if (settings == null || !settings.ShowStartupNotification) return false;
            return !startedFromAutostart || settings.ShowStartupNotificationOnAutostart;
        }

        private void ScheduleStartupNotification()
        {
            if (_silentStartup)
            {
                AppLog.Info("Startup notification skipped: restart after elevation");
                return;
            }
            if (!ShouldShowStartupNotification(_settings, _startedFromAutostart))
            {
                string reason = _startedFromAutostart ? "autostart and ShowOnAutostart=false" : "ShowNotification=false";
                AppLog.Info("Startup notification skipped: " + reason);
                return;
            }
            string mode = _startedFromAutostart ? "autostart" : "manual launch";
            _startupNotifyTimer = new System.Windows.Forms.Timer { Interval = 900 };
            _startupNotifyTimer.Tick += delegate
            {
                try
                {
                    _startupNotifyTimer.Stop();
                    _startupNotifyTimer.Dispose();
                    _startupNotifyTimer = null;
                    if (_tray != null && !_exiting)
                    {
                        _tray.ShowBalloonTip(5000, "Desktop Translator запущен",
                            "Программа работает в фоновом режиме. Для открытия настроек нажмите на значок Desktop Translator в системном трее.",
                            ToolTipIcon.Info);
                        AppLog.Info("Startup notification shown (" + mode + ")");
                    }
                }
                catch (Exception ex) { AppLog.Warn("Startup notification failed: " + ex.Message); }
            };
            AppLog.Info("Startup notification scheduled (" + mode + ")");
            _startupNotifyTimer.Start();
        }

        private void StartActivationListener()
        {
            if (_activationEvent == null) return;
            _activationThread = new Thread(ActivationLoop)
            {
                IsBackground = true, Name = "DesktopTranslator.ActivationListener"
            };
            _activationThread.Start();
        }

        private void ActivationLoop()
        {
            var handles = new WaitHandle[] { _activationEvent, _activationStop };
            while (true)
            {
                int index;
                try { index = WaitHandle.WaitAny(handles); }
                catch { return; }
                if (index != 0) return;
                try
                {
                    if (_uiInvoker.IsHandleCreated)
                        _uiInvoker.BeginInvoke((Action)OnActivationRequested);
                }
                catch { }
            }
        }

        private void OnActivationRequested()
        {
            if (_exiting) return;
            HotkeyLog.Info("Second launch detected: activating existing instance");
            if (_activeSettings != null && !_activeSettings.IsDisposed)
            {
                try { _activeSettings.Activate(); _activeSettings.BringToFront(); } catch { }
                return;
            }
            if (!_coordinator.IsBusy && !_pickingRegion)
            {
                OpenSettings();
            }
            else
            {
                try
                {
                    _tray.ShowBalloonTip(2000, "Desktop Translator", "Программа уже запущена и работает в области уведомлений.", ToolTipIcon.Info);
                }
                catch { }
            }
        }

        private void SetupTray()
        {
            _menu = new ContextMenuStrip();
            _miSelection = new ToolStripMenuItem("Перевести выделенный текст", null, (s, e) => OnActionRequested(HotkeyAction.TranslateSelection));
            _miRegion = new ToolStripMenuItem("Перевести область экрана", null, (s, e) => OnActionRequested(HotkeyAction.TranslateRegion));
            _miFullScreen = new ToolStripMenuItem("Перевести весь экран", null, (s, e) => OnActionRequested(HotkeyAction.TranslateFullScreen));
            _menu.Items.Add(_miSelection);
            _menu.Items.Add(_miRegion);
            _menu.Items.Add(_miFullScreen);
            _menu.Items.Add(new ToolStripSeparator());
            _menu.Items.Add(new ToolStripMenuItem("Настройки…", null, (s, e) => OpenSettings()));
            _menu.Items.Add(new ToolStripMenuItem("Проверить обновления…", null, (s, e) => OpenUpdates()));
            if (!_selfElevated)
            {
                _menu.Items.Add(new ToolStripSeparator());
                _menu.Items.Add(new ToolStripMenuItem("Перезапустить от имени администратора…", null, (s, e) => { AttemptElevatedRestart(IntPtr.Zero, true); }));
            }
            _menu.Items.Add(new ToolStripSeparator());
            _menu.Items.Add(new ToolStripMenuItem("Выход", null, (s, e) => ExitApplication()));
            _menu.Items.Add(new ToolStripSeparator());
            var brand = new ToolStripMenuItem("Разработчик: DeskHunt") { Enabled = false };
            _menu.Items.Add(brand);

            _tray = new NotifyIcon();
            try { _trayIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { _trayIcon = null; }
            _tray.Icon = _trayIcon ?? SystemIcons.Application;
            _tray.ContextMenuStrip = _menu;
            _tray.Visible = true;
            _tray.DoubleClick += (s, e) => OnActionRequested(HotkeyAction.TranslateSelection);
        }

        private static string FormatTrayItem(string title, string hotkey)
        {
            return string.IsNullOrWhiteSpace(hotkey) ? title : title + " (" + hotkey + ")";
        }

        public static string GetTrayTooltip()
        {
            // Короткое отображаемое имя значка в трее и в списке значков Windows: «Desktop Translator (версия)».
            return "Desktop Translator (" + AppPaths.AppVersion + ")";
        }

        private void UpdateTrayTexts()
        {
            if (_miSelection != null) _miSelection.Text = FormatTrayItem("Перевести выделенный текст", _settings.HotkeySelection);
            if (_miRegion != null) _miRegion.Text = FormatTrayItem("Перевести область экрана", _settings.HotkeyRegion);
            if (_miFullScreen != null) _miFullScreen.Text = FormatTrayItem("Перевести весь экран", _settings.HotkeyFullScreen);
            if (_tray != null) _tray.Text = GetTrayTooltip();
        }

        private void UpdateTrayEnabled()
        {
            if (_miRegion != null)
            {
                _miRegion.Enabled = _settings.RegionTranslationEnabled;
                _miRegion.ToolTipText = _settings.RegionTranslationEnabled ? "" : "Перевод области экрана отключён в настройках";
            }
            if (_miFullScreen != null)
            {
                _miFullScreen.Enabled = _settings.FullScreenTranslationEnabled;
                _miFullScreen.ToolTipText = _settings.FullScreenTranslationEnabled ? "" : "Перевод всего экрана отключён в настройках";
            }
        }

        private static string GetActionPipeline(HotkeyAction action)
        {
            switch (action)
            {
                case HotkeyAction.TranslateSelection: return "SelectedTextService -> TranslatorService";
                case HotkeyAction.TranslateRegion: return "ScreenCaptureOverlay -> ScreenTextRecognizer -> TranslatorService";
                case HotkeyAction.TranslateFullScreen: return "ScreenCaptureService -> ScreenTextRecognizer -> TranslatorService";
                case HotkeyAction.Escape: return "Close active popup";
                default: return action.ToString();
            }
        }

        private void OnHotkeyPressed(HotkeyAction action)
        {
            HotkeyLog.Info("Action received: " + action + " (" + GlobalHotkeyManager.GetActionName(action) +
                           "); exiting=" + _exiting + ", pickingRegion=" + _pickingRegion);
            if (_exiting)
            {
                HotkeyLog.Info("Action ignored: application is exiting");
                return;
            }
            if (action == HotkeyAction.Escape)
            {
                var p = _popup;
                if (p != null && !p.IsDisposed)
                {
                    HotkeyLog.Info("Escape handling: closing active popup");
                    p.IsClosedByUser = true;
                    p.Close();
                }
                else
                {
                    HotkeyLog.Info("Escape handling: no active popup");
                }
                return;
            }
            if (_pickingRegion)
            {
                HotkeyLog.Info("Action ignored: region selection is active");
                return;
            }
            OnActionRequested(action);
        }

        private async void OnActionRequested(HotkeyAction action)
        {
            if (_exiting || _pickingRegion)
            {
                HotkeyLog.Info("Function start ignored: " + action + " (exiting=" + _exiting + ", pickingRegion=" + _pickingRegion + ")");
                return;
            }
            HotkeyLog.Info("Function start: " + action + " -> " + GetActionPipeline(action));
            try
            {
                if (action == HotkeyAction.TranslateSelection) await StartSelectionAsync();
                else if (action == HotkeyAction.TranslateRegion) await StartRegionAsync();
                else if (action == HotkeyAction.TranslateFullScreen) await StartFullScreenAsync();
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                AppLog.Error("Unhandled action error: " + ex);
                var p = _popup;
                if (p != null && !p.IsDisposed)
                {
                    p.ShowError("Произошла ошибка: " + ex.Message);
                }
            }
        }

        private void RemovePopupForNewOperation()
        {
            var old = _popup;
            _popup = null;
            _popupToken = null;
            _hotkeys.UnregisterEscape();
            if (old != null)
            {
                try { old.Close(); old.Dispose(); } catch { }
            }
        }

        private TranslationPopup CreatePopup(Rectangle anchor, OperationToken token, string initialStatus, bool topRight = false)
        {
            RemovePopupForNewOperation();
            var popup = new TranslationPopup(anchor, _settings, topRight);
            popup.Tag = token;
            popup.FormClosed += OnPopupFormClosed;
            _popup = popup;
            _popupToken = token;
            popup.Show();
            if (initialStatus != null) popup.ShowStatus(initialStatus);
            // Esc needed only while a popup is visible and no modal region overlay is active.
            if (!_pickingRegion) _hotkeys.RegisterEscape();
            return popup;
        }

        private void OnPopupFormClosed(object sender, FormClosedEventArgs e)
        {
            var popup = sender as TranslationPopup;
            if (popup == null || !ReferenceEquals(popup, _popup)) return;
            AppLog.Debug("Popup closed by user=" + popup.IsClosedByUser);
            _popup = null;
            _popupToken = null;
            _hotkeys.UnregisterEscape();
            var token = popup.Tag as OperationToken;
            if (token != null) _coordinator.Cancel(token);
        }

        private void Complete(OperationToken token)
        {
            _coordinator.Complete(token);
            if (ReferenceEquals(_popupToken, token)) _popupToken = null;
        }

        private void ShowOperationError(OperationToken token, Exception ex)
        {
            AppLog.Error("Operation failed: " + ex.Message);
            if (!_coordinator.IsCurrent(token)) return;
            var popup = _popup;
            if (popup == null || popup.IsDisposed)
            {
                try { popup = CreatePopup(new Rectangle(Cursor.Position, new Size(1, 1)), token, "Ошибка"); }
                catch { popup = null; }
            }
            if (popup != null && !popup.IsDisposed) popup.ShowError("Произошла ошибка: " + ex.Message);
            Complete(token);
        }

        private async Task StartSelectionAsync()
        {
            var token = _coordinator.Begin(_settings.RepeatCancelsCurrent);
            if (token == null) { AppLog.Debug("Selection ignored: busy"); return; }
            RemovePopupForNewOperation();
            try
            {
                // Сначала получаем выделение, пока окно перевода ещё не создано и не может перехватить фокус.
                AppLog.Debug("Selection capture started");
                SelectionResult selection = await Selection.GetSelectedTextAsync(_settings, token.Token);
                if (!_coordinator.IsCurrent(token)) return;

                Rectangle anchor = (selection.Anchor.Width > 0 && selection.Anchor.Height > 0)
                    ? selection.Anchor
                    : new Rectangle(Cursor.Position, new Size(1, 1));

                if (string.IsNullOrWhiteSpace(selection.Text))
                {
                    // Для окна с правами администратора автоматически запрашиваем повышение прав
                    // и после перезапуска повторяем перевод выделенного текста из того же окна.
                    if (selection.ElevatedTargetBlocked && !_selfElevated && !_elevationPromptDeclined && !_restartInProgress &&
                        selection.TargetWindow != IntPtr.Zero)
                    {
                        _restartInProgress = true;
                        AppLog.Info("Selection blocked by UIPI; requesting administrator restart with automatic retry: hwnd=0x" +
                                    selection.TargetWindow.ToInt64().ToString("X"));
                        bool started = AttemptElevatedRestart(selection.TargetWindow, true);
                        _restartInProgress = false;
                        if (started)
                        {
                            Complete(token);
                            return;
                        }
                        _elevationPromptDeclined = true;
                        if (_exiting) return;
                    }

                    AppLog.Info("Selection empty. fromUia=" + selection.FromUia + " fromClipboard=" + selection.FromClipboard +
                                " elevatedBlocked=" + selection.ElevatedTargetBlocked +
                                " targetProcess='" + (selection.TargetProcess ?? "") + "' err=" + (selection.Error ?? ""));
                    var emptyPopup = CreatePopup(anchor, token, "Текст не выделен");
                    SelectionPrompt prompt = SelectionPromptBuilder.Build(_settings, selection);
                    Action recoveryAction = null;
                    if (prompt.Action == SelectionRecoveryAction.TranslateRegion)
                        recoveryAction = () => OnActionRequested(HotkeyAction.TranslateRegion);
                    else if (prompt.Action == SelectionRecoveryAction.RestartAsAdministrator)
                    {
                        IntPtr retryWindow = selection.TargetWindow;
                        recoveryAction = () => { AttemptElevatedRestart(retryWindow, true); };
                    }
                    emptyPopup.ShowMessage("Текст не выделен", prompt.Message, prompt.ActionText, recoveryAction);
                    Complete(token);
                    return;
                }

                AppLog.Info("Selection acquired: length=" + selection.Text.Length + " fromUia=" + selection.FromUia +
                            " fromClipboard=" + selection.FromClipboard + " anchor=" + selection.Anchor);
                var popup = CreatePopup(anchor, token, "Перевод текста…");
                await TranslateIntoPopupAsync(selection.Text, token, popup);
            }
            catch (OperationCanceledException)
            {
                AppLog.Debug("Selection operation cancelled");
            }
            catch (Exception ex)
            {
                ShowOperationError(token, ex);
            }
        }

        private async Task TranslateIntoPopupAsync(string text, OperationToken token, TranslationPopup popup)
        {
            try
            {
                Action<int, int> progress = (done, total) =>
                {
                    try
                    {
                        if (popup.IsDisposed || !popup.IsHandleCreated) return;
                        popup.BeginInvoke((Action)(() =>
                        {
                            if (ReferenceEquals(_popup, popup) && _coordinator.IsCurrent(token)) popup.ShowProgress(done, total);
                        }));
                    }
                    catch { }
                };
                TranslationResult result = await Translator.TranslateAsync(text, _settings, progress,
                    (level, msg) => AppLog.Write(level, msg), token.Token);
                if (!_coordinator.IsCurrent(token) || token.Token.IsCancellationRequested || !ReferenceEquals(_popup, popup) || popup.IsDisposed)
                    return;

                if (result.Ok && result.SameLanguage)
                {
                    AppLog.Info("Translation skipped: same language detected=" + result.DetectedLang);
                    popup.ShowMessage("Перевод не требуется",
                        "Текст уже на языке перевода (" + LanguageCatalog.GetLanguageName(_settings.TargetLanguage) + "). Перевод не требуется.");
                }
                else if (result.Ok)
                {
                    AppLog.Info("Translation OK: source=" + result.DetectedLang + " target=" + _settings.TargetLanguage + " outLen=" + result.Translation.Length);
                    popup.ShowResult(result.Translation, result.DetectedLang, _settings.TargetLanguage);
                }
                else
                {
                    AppLog.Error("Translation failed: " + result.Error);
                    popup.ShowError(string.IsNullOrWhiteSpace(result.Error) ? "Не удалось получить перевод." : result.Error);
                }
                Complete(token);
            }
            catch (OperationCanceledException)
            {
                AppLog.Debug("Translation cancelled");
            }
            catch (Exception ex)
            {
                ShowOperationError(token, ex);
            }
        }

        private void ShowModeDisabled(OperationToken token, string modeName)
        {
            var popup = CreatePopup(new Rectangle(Cursor.Position, new Size(1, 1)), token, "Режим отключён");
            popup.ShowMessage("Режим отключён",
                modeName + " отключён в настройках. Включите его на вкладке «Распознавание OCR» — тогда горячая клавиша этого режима снова будет зарегистрирована.",
                "Открыть настройки", OpenSettings);
            Complete(token);
        }

        private const string OcrEmptyMessage =
            "Не удалось распознать текст в выбранной области. Попробуйте выбрать область большего размера или улучшить качество изображения.";

        private async Task StartRegionAsync()
        {
            var token = _coordinator.Begin(_settings.RepeatCancelsCurrent);
            if (token == null) { AppLog.Debug("Region capture ignored: busy"); return; }
            RemovePopupForNewOperation();
            if (!_settings.RegionTranslationEnabled) { ShowModeDisabled(token, "Перевод области экрана"); return; }

            Bitmap region = null;
            Rectangle selectedRect = Rectangle.Empty;
            bool picked = false;
            _pickingRegion = true;
            try
            {
                picked = Capture.TryPickRegion(out region, out selectedRect);
            }
            finally
            {
                _pickingRegion = false;
            }
            if (!picked || region == null)
            {
                AppLog.Debug("Region selection cancelled");
                if (_coordinator.IsCurrent(token)) Complete(token);
                return;
            }

            try
            {
                var popup = CreatePopup(selectedRect, token, "Распознавание текста…");
                OcrWorkerResponse ocr;
                using (OcrOperation ocrOperation = Ocr.BeginOperation())
                using (region)
                {
                    ocr = await ocrOperation.RecognizeAsync(region, _settings, token.Token);
                }
                region = null;
                if (!_coordinator.IsCurrent(token) || !ReferenceEquals(_popup, popup) || popup.IsDisposed) return;

                if (!ocr.Ok)
                {
                    AppLog.Error("OCR region error: " + ocr.Error);
                    popup.ShowError("Не удалось распознать текст: " + ocr.Error,
                        "Повторить выбор области", () => OnActionRequested(HotkeyAction.TranslateRegion));
                    Complete(token);
                    return;
                }
                if (string.IsNullOrWhiteSpace(ocr.Text))
                {
                    AppLog.Info("OCR region empty: confidence=" + ocr.Confidence.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + " variants=" + ocr.Variants);
                    popup.ShowMessage("Текст не распознан", OcrEmptyMessage,
                        "Выбрать другую область", () => OnActionRequested(HotkeyAction.TranslateRegion));
                    Complete(token);
                    return;
                }

                AppLog.Info("OCR region OK: length=" + ocr.Text.Length + " confidence=" + ocr.Confidence.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) +
                            " languages=" + ocr.LanguagesUsed + " autoScript='" + ocr.AutoScript + "' variants=" + ocr.Variants);
                popup.ShowStatus("Перевод текста…");
                await TranslateIntoPopupAsync(ocr.Text, token, popup);
            }
            catch (OperationCanceledException)
            {
                AppLog.Debug("Region OCR operation cancelled");
            }
            catch (Exception ex)
            {
                ShowOperationError(token, ex);
            }
            finally
            {
                if (region != null) region.Dispose();
            }
        }

        private async Task StartFullScreenAsync()
        {
            var token = _coordinator.Begin(_settings.RepeatCancelsCurrent);
            if (token == null) { AppLog.Debug("Full screen translation ignored: busy"); return; }
            RemovePopupForNewOperation();
            if (!_settings.FullScreenTranslationEnabled) { ShowModeDisabled(token, "Перевод всего экрана"); return; }

            List<CapturedScreen> shots = null;
            try
            {
                await Task.Delay(90);
                Capture.WaitForComposition();
                shots = Capture.CaptureFullScreen(_settings.FullScreenTarget);
                if (shots.Count == 0) throw new InvalidOperationException("Не удалось сделать снимок экрана.");
                Rectangle anchor = string.Equals(_settings.FullScreenTarget, "all", StringComparison.OrdinalIgnoreCase)
                    ? Screen.FromPoint(Cursor.Position).Bounds
                    : shots[0].Bounds;
                var popup = CreatePopup(anchor, token, "Распознавание текста…", true);

                var sb = new StringBuilder();
                string lastError = "";
                int index = 0;
                // Один OCR-процесс и одни загруженные модели на все мониторы этой операции.
                using (OcrOperation ocrOperation = Ocr.BeginOperation())
                foreach (CapturedScreen shot in shots)
                {
                    index++;
                    token.Token.ThrowIfCancellationRequested();
                    OcrWorkerResponse ocr;
                    using (shot)
                    {
                        ocr = await ocrOperation.RecognizeAsync(shot.Image, _settings, token.Token);
                    }
                    if (!_coordinator.IsCurrent(token) || !ReferenceEquals(_popup, popup) || popup.IsDisposed) return;
                    if (ocr.Ok)
                    {
                        if (!string.IsNullOrWhiteSpace(ocr.Text))
                        {
                            if (sb.Length > 0) sb.Append("\n\n");
                            sb.Append(ocr.Text.Trim());
                        }
                        AppLog.Info("OCR screen " + index + "/" + shots.Count + " OK: length=" + ocr.Text.Length +
                                    " confidence=" + ocr.Confidence.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) +
                                    " variants=" + ocr.Variants);
                    }
                    else
                    {
                        lastError = ocr.Error;
                        AppLog.Error("OCR screen " + index + "/" + shots.Count + " error: " + ocr.Error);
                    }
                }

                if (sb.Length == 0)
                {
                    string msg = lastError.Length > 0 ? OcrEmptyMessage + "\n\n" + lastError : OcrEmptyMessage;
                    popup.ShowMessage("Текст не распознан", msg,
                        "Повторить перевод экрана", () => OnActionRequested(HotkeyAction.TranslateFullScreen));
                    Complete(token);
                    return;
                }

                popup.ShowStatus("Перевод текста…");
                await TranslateIntoPopupAsync(sb.ToString(), token, popup);
            }
            catch (OperationCanceledException)
            {
                AppLog.Debug("Full screen operation cancelled");
            }
            catch (Exception ex)
            {
                ShowOperationError(token, ex);
            }
            finally
            {
                if (shots != null)
                {
                    foreach (CapturedScreen shot in shots)
                    {
                        try { shot.Dispose(); } catch { }
                    }
                }
            }
        }

        private void OpenSettings()
        {
            if (_exiting || _pickingRegion) return;
            if (_coordinator.IsBusy)
            {
                MessageBox.Show("Дождитесь завершения перевода или закройте окно перевода.", "Desktop Translator",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            try
            {
                using (var sf = new SettingsForm(_settings, AutostartManager.IsEnabledFor(Application.ExecutablePath), OpenUpdates,
                           _hotkeys.GetStatuses(), () => _hotkeys.RefreshStatuses(), ResetHotkeysToDefaults,
                           ApplyHotkeysFromFields, SetHotkeyCaptureMode))
                {
                    _activeSettings = sf;
                    DialogResult dr;
                    try { dr = sf.ShowDialog(); }
                    finally { _activeSettings = null; }
                    if (_pendingExit) return;
                    if (dr != DialogResult.OK || sf.ResultSettings == null) return;
                    AppSettings old = _settings;
                    AppSettings next = sf.ResultSettings;
                    next.Normalize();
                    if (!ApplySettings(next, sf.AutostartEnabled))
                        _settings = old;
                }
            }
            finally
            {
                _hotkeys.Resume();
                UpdateTrayTexts();
                UpdateTrayEnabled();
                if (_pendingExit)
                {
                    _pendingExit = false;
                    ExitApplication();
                }
            }
        }

        private void SetHotkeyCaptureMode(bool capture)
        {
            if (_exiting) return;
            if (capture)
            {
                HotkeyLog.Info("Hotkey field focused: suspending active global hotkeys until capture completes");
                _hotkeys.Suspend();
            }
            else
            {
                HotkeyLog.Info("Hotkey field focus left: resuming global hotkeys");
                _hotkeys.Resume();
            }
        }

        private HotkeyResetResult ApplyHotkeysFromFields(string selection, string region, string fullScreen)
        {
            selection = (selection ?? "").Trim();
            region = (region ?? "").Trim();
            fullScreen = (fullScreen ?? "").Trim();
            HotkeyLog.Info("ApplyHotkeysFromFields: selection='" + selection + "', region='" + region + "', fullscreen='" + fullScreen + "'");
            AppSettings candidate = _settings.Clone();
            candidate.HotkeySelection = selection.Length == 0 ? "" : HotkeyGesture.Normalize(selection);
            candidate.HotkeyRegion = region.Length == 0 ? "" : HotkeyGesture.Normalize(region);
            candidate.HotkeyFullScreen = fullScreen.Length == 0 ? "" : HotkeyGesture.Normalize(fullScreen);
            candidate.Normalize();
            bool ok = ApplySettings(candidate, AutostartManager.IsEnabledFor(Application.ExecutablePath), false);
            return new HotkeyResetResult
            {
                Ok = ok,
                Statuses = _hotkeys.GetStatuses(),
                ActualSelection = _settings.HotkeySelection,
                ActualRegion = _settings.HotkeyRegion,
                ActualFullScreen = _settings.HotkeyFullScreen
            };
        }

        private HotkeyResetResult ResetHotkeysToDefaults()
        {
            HotkeyLog.Info("Reset hotkeys to defaults requested: Ctrl+F1 / Ctrl+F2 / Ctrl+F3");
            return ApplyHotkeysFromFields(AppSettings.DefaultHotkeySelection, AppSettings.DefaultHotkeyRegion,
                AppSettings.DefaultHotkeyFullScreen);
        }

        private void RestoreHotkeysAfterFailedApply()
        {
            List<string> rollbackFailures;
            bool ok = _hotkeys.TryReplaceAll(_settings, out rollbackFailures);
            if (ok) HotkeyLog.Info("Hotkeys restored after failed settings apply");
            else HotkeyLog.Error("Failed to restore hotkeys after failed settings apply: " + string.Join(" | ", rollbackFailures));
        }

        private bool ApplySettings(AppSettings next, bool autostartEnabled, bool showBalloon = true)
        {
            bool oldAutostart = AutostartManager.IsEnabledFor(Application.ExecutablePath);
            HotkeyLog.Info("ApplySettings begin: new hotkeys='" + next.HotkeySelection + "', '" + next.HotkeyRegion + "', '" + next.HotkeyFullScreen + "'");
            List<string> failures;
            if (!_hotkeys.TryReplaceAll(next, out failures))
            {
                HotkeyLog.Warn("ApplySettings rejected: hotkey registration failed: " + string.Join(" | ", failures));
                MessageBox.Show("Не удалось применить горячие клавиши:\n\n" + string.Join("\n", failures) +
                                "\n\nПрежние сочетания и настройки сохранены.",
                    "Настройки Desktop Translator", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
            try
            {
                AutostartManager.Apply(autostartEnabled, Application.ExecutablePath);
            }
            catch (Exception ex)
            {
                AppLog.Error("Autostart apply failed: " + ex.Message);
                HotkeyLog.Error("Autostart apply failed; rolling back hotkeys");
                RestoreHotkeysAfterFailedApply();
                try { AutostartManager.Apply(oldAutostart, Application.ExecutablePath); } catch { }
                MessageBox.Show("Не удалось изменить автозапуск:\n" + ex.Message, "Настройки Desktop Translator",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
            try
            {
                _config.Save(next);
            }
            catch (Exception ex)
            {
                AppLog.Error("SaveConfig failed: " + ex.Message);
                HotkeyLog.Error("Config save failed; rolling back hotkeys and autostart");
                RestoreHotkeysAfterFailedApply();
                try { AutostartManager.Apply(oldAutostart, Application.ExecutablePath); } catch { }
                MessageBox.Show("Не удалось сохранить настройки:\n" + ex.Message, "Настройки Desktop Translator",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }

            _settings = next;
            AppLog.Enabled = _settings.LoggingEnabled;
            HotkeyLog.Enabled = _settings.LoggingEnabled;
            HotkeyLog.Info("Settings applied: hotkeys='" + _settings.HotkeySelection + "', '" + _settings.HotkeyRegion + "', '" + _settings.HotkeyFullScreen +
                           "'; regionMode=" + _settings.RegionTranslationEnabled + ", fullScreenMode=" + _settings.FullScreenTranslationEnabled +
                           "; autostart=" + autostartEnabled);
            AppLog.Info("Settings saved: target=" + _settings.TargetLanguage + " source=" + _settings.SourceLanguage +
                        " regionMode=" + _settings.RegionTranslationEnabled + " fullScreenMode=" + _settings.FullScreenTranslationEnabled +
                        " ocrLang=" + _settings.OcrLanguages + " target=" + _settings.FullScreenTarget +
                        " popup=" + _settings.PopupWidth + "x" + _settings.PopupMaxHeight + "@" + _settings.PopupOpacity +
                        " autostart=" + autostartEnabled);
            UpdateTrayTexts();
            UpdateTrayEnabled();
            if (showBalloon)
                try { _tray.ShowBalloonTip(1500, "Desktop Translator", "Настройки сохранены.", ToolTipIcon.Info); } catch { }
            return true;
        }

        private void OpenUpdates()
        {
            if (_exiting || _pickingRegion) return;
            bool exitAfter = false;
            using (var form = new UpdateForm(Updates, delegate { exitAfter = true; }))
            {
                form.ShowDialog();
            }
            if (exitAfter)
            {
                if (_activeSettings != null && !_activeSettings.IsDisposed)
                {
                    // Обновление запущено из окна настроек: сначала закрываем его,
                    // а ExitApplication вызовем после возврата из ShowDialog настроек.
                    _pendingExit = true;
                    _activeSettings.Close();
                }
                else
                {
                    ExitApplication();
                }
            }
        }

        private void ScheduleElevatedSelectionRetry()
        {
            if (_retrySelectionWindow == IntPtr.Zero) return;
            AppLog.Info("Elevated selection retry scheduled: target hwnd=0x" + _retrySelectionWindow.ToInt64().ToString("X") +
                        ", elevatedSelf=" + _selfElevated);
            var timer = new System.Windows.Forms.Timer { Interval = 800 };
            timer.Tick += async delegate
            {
                try
                {
                    timer.Stop();
                    timer.Dispose();
                    if (ReferenceEquals(_retrySelectionTimer, timer)) _retrySelectionTimer = null;
                    IntPtr target = _retrySelectionWindow;
                    if (_exiting || target == IntPtr.Zero) return;
                    if (!NativeMethods.IsWindow(target))
                    {
                        AppLog.Info("Elevated selection retry skipped: target window no longer exists");
                        return;
                    }
                    uint pid;
                    NativeMethods.GetWindowThreadProcessId(target, out pid);
                    string processName = "";
                    try
                    {
                        using (Process p = Process.GetProcessById((int)pid)) processName = p.ProcessName ?? "";
                    }
                    catch { }
                    bool activated = WindowActivation.BringToForeground(target);
                    HotkeyLog.Info("Elevated selection retry: activating target hwnd=0x" + target.ToInt64().ToString("X") +
                                   ", pid=" + pid + ", process='" + processName + "', activated=" + activated);
                    await Task.Delay(300);
                    if (_exiting || !NativeMethods.IsWindow(target)) return;
                    if (NativeMethods.GetForegroundWindow() != target)
                    {
                        NativeMethods.ShowWindow(target, 9);
                        WindowActivation.BringToForeground(target);
                        await Task.Delay(180);
                    }
                    if (_exiting) return;
                    AppLog.Info("Elevated selection retry: invoking translation for target hwnd=0x" + target.ToInt64().ToString("X"));
                    OnActionRequested(HotkeyAction.TranslateSelection);
                }
                catch (Exception ex)
                {
                    AppLog.Warn("Elevated selection retry failed: " + ex.Message);
                }
            };
            _retrySelectionTimer = timer;
            timer.Start();
        }

        private bool AttemptElevatedRestart(IntPtr retryTargetWindow, bool exitAfterLaunch)
        {
            if (_exiting || _selfElevated) return false;
            try
            {
                string exe = Application.ExecutablePath;
                string arguments = "--wait-for-previous";
                if (retryTargetWindow != IntPtr.Zero)
                    arguments += " --retry-selection=" + retryTargetWindow.ToInt64().ToString("X");
                var psi = new ProcessStartInfo
                {
                    FileName = exe,
                    Arguments = arguments,
                    WorkingDirectory = Path.GetDirectoryName(exe) ?? "",
                    UseShellExecute = true,
                    Verb = "runas"
                };
                Process p = Process.Start(psi);
                if (p == null) throw new InvalidOperationException("Не удалось создать процесс с правами администратора.");
                AppLog.Info("Restart as administrator requested: newPid=" + p.Id + "; retrySelection=" + (retryTargetWindow != IntPtr.Zero) +
                            "; targetHwnd=0x" + retryTargetWindow.ToInt64().ToString("X"));
                if (exitAfterLaunch) ExitApplication();
                return true;
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
            {
                AppLog.Info("Restart as administrator cancelled by user (UAC)");
                return false;
            }
            catch (Exception ex)
            {
                AppLog.Error("Restart as administrator failed: " + ex.Message);
                try
                {
                    MessageBox.Show("Не удалось перезапустить программу от имени администратора:\n" + ex.Message +
                                    "\n\nМожно закрыть программу и запустить DesktopTranslator.exe вручную через «Запуск от имени администратора».",
                        "Desktop Translator", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                catch { }
                return false;
            }
        }

        private void ExitApplication()
        {
            if (_exiting) return;
            _exiting = true;
            HotkeyLog.Info("ExitApplication: unregistering hotkeys and closing");
            AppLog.Info("Desktop Translator stopped");
            try { _activationStop.Set(); } catch { }
            try { if (_startupNotifyTimer != null) { _startupNotifyTimer.Stop(); _startupNotifyTimer.Dispose(); _startupNotifyTimer = null; } } catch { }
            try { if (_retrySelectionTimer != null) { _retrySelectionTimer.Stop(); _retrySelectionTimer.Dispose(); _retrySelectionTimer = null; } } catch { }
            try { _coordinator.CancelCurrent(); } catch { }
            RemovePopupForNewOperation();
            try { if (_tray != null) { _tray.Visible = false; _tray.Dispose(); } } catch { }
            try { if (_trayIcon != null) { _trayIcon.Dispose(); _trayIcon = null; } } catch { }
            try { if (_menu != null) _menu.Dispose(); } catch { }
            try { _hotkeys.Dispose(); } catch { }
            try { _uiInvoker.Dispose(); } catch { }
            try { _activationStop.Dispose(); } catch { }
            ExitThread();
        }
    }
}
