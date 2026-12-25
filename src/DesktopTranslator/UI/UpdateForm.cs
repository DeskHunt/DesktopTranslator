using System;
using System.Diagnostics;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DesktopTranslator
{
    public sealed class UpdateForm : Form
    {
        private readonly UpdateService _service;
        private readonly Action _requestExit;
        private readonly CancellationTokenSource _cts = new CancellationTokenSource();
        private Label _lblCurrent, _lblLatest, _lblStatus;
        private TextBox _txtNotes;
        private ProgressBar _progress;
        private LinkLabel _linkRelease;
        private Button _btnInstall, _btnClose;
        private UpdateInfo _info;
        private bool _busy;

        public UpdateForm(UpdateService service, Action requestExit)
        {
            _service = service ?? new UpdateService();
            _requestExit = requestExit;
            Text = "Обновления Desktop Translator 2.2.1 Portable";
            Font = new Font("Segoe UI", 9f);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterScreen;
            TopMost = true;
            ClientSize = new Size(590, 480);
            BackColor = Color.FromArgb(248, 249, 251);
            ForeColor = Color.FromArgb(24, 28, 36);
            AutoScaleMode = AutoScaleMode.Dpi;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            var title = new Label { Text = "Обновление программы", Font = new Font("Segoe UI", 13f, FontStyle.Bold), ForeColor = ForeColor };
            title.SetBounds(20, 16, 400, 28);
            Controls.Add(title);

            _lblCurrent = new Label { Text = "Текущая версия: " + (System.Reflection.Assembly.GetExecutingAssembly().GetName().Version ?? new Version(2, 1, 5, 0)), ForeColor = Color.FromArgb(86, 94, 106) };
            _lblCurrent.SetBounds(20, 52, 540, 20);
            Controls.Add(_lblCurrent);

            _lblLatest = new Label { Text = "Проверка обновлений…", ForeColor = Color.FromArgb(24, 28, 36), Font = new Font("Segoe UI", 9f, FontStyle.Bold) };
            _lblLatest.SetBounds(20, 78, 540, 22);
            Controls.Add(_lblLatest);

            _lblStatus = new Label { Text = "", ForeColor = Color.FromArgb(86, 94, 106) };
            _lblStatus.SetBounds(20, 104, 540, 36);
            Controls.Add(_lblStatus);

            _txtNotes = new TextBox
            {
                Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.FixedSingle,
                BackColor = Color.White, ForeColor = ForeColor, Font = new Font("Segoe UI", 9f)
            };
            _txtNotes.SetBounds(20, 146, 550, 216);
            Controls.Add(_txtNotes);

            _progress = new ProgressBar { Minimum = 0, Maximum = 100, Style = ProgressBarStyle.Continuous, Visible = false };
            _progress.SetBounds(20, 374, 550, 18);
            Controls.Add(_progress);

            _linkRelease = new LinkLabel { Text = "Страница релиза на GitHub", AutoSize = true, Visible = false, LinkColor = Color.FromArgb(37, 99, 235) };
            _linkRelease.SetBounds(20, 404, 260, 22);
            _linkRelease.LinkClicked += delegate
            {
                if (_info != null && !string.IsNullOrEmpty(_info.ReleaseUrl))
                {
                    try { Process.Start(new ProcessStartInfo(_info.ReleaseUrl) { UseShellExecute = true }); } catch { }
                }
            };
            Controls.Add(_linkRelease);

            _btnInstall = new Button
            {
                Text = "Скачать и обновить", FlatStyle = FlatStyle.Flat, UseVisualStyleBackColor = false,
                BackColor = Color.FromArgb(37, 99, 235), ForeColor = Color.White, Font = new Font("Segoe UI", 9f, FontStyle.Bold),
                Visible = false, Enabled = false, Cursor = Cursors.Hand
            };
            _btnInstall.FlatAppearance.BorderSize = 0;
            _btnInstall.SetBounds(286, 432, 178, 34);
            _btnInstall.Click += async delegate { await InstallAsync(); };
            Controls.Add(_btnInstall);

            _btnClose = new Button
            {
                Text = "Закрыть", FlatStyle = FlatStyle.Flat, UseVisualStyleBackColor = false, BackColor = Color.White, ForeColor = ForeColor,
                DialogResult = DialogResult.Cancel, Cursor = Cursors.Hand
            };
            _btnClose.FlatAppearance.BorderColor = Color.FromArgb(203, 210, 220);
            _btnClose.SetBounds(476, 432, 94, 34);
            Controls.Add(_btnClose);

            Shown += async delegate { await CheckAsync(); };
            FormClosing += delegate { try { _cts.Cancel(); } catch { } };
            FormClosed += delegate { try { _cts.Cancel(); _cts.Dispose(); } catch { } };
        }

        private async Task CheckAsync()
        {
            _busy = true;
            _btnClose.Enabled = false;
            try
            {
                _info = await _service.CheckAsync(_cts.Token);
                if (IsDisposed) return;
                if (_info.Error != null && _info.Error.Length > 0)
                {
                    _lblLatest.Text = "Проверка не выполнена";
                    _lblStatus.Text = _info.Error;
                    _lblStatus.ForeColor = Color.FromArgb(190, 50, 50);
                    return;
                }
                _lblLatest.Text = "Последняя версия: " + _info.LatestVersion;
                _txtNotes.Text = string.IsNullOrWhiteSpace(_info.ReleaseNotes) ? "Описание релиза не заполнено." : _info.ReleaseNotes.Replace("\r\n", "\n").Replace("\n", "\r\n");
                _linkRelease.Visible = !string.IsNullOrEmpty(_info.ReleaseUrl);
                if (_info.HasUpdate)
                {
                    _lblStatus.Text = "Доступна новая версия " + _info.LatestVersion + ". Текущая версия " + _info.CurrentVersion + ".";
                    _lblStatus.ForeColor = Color.FromArgb(24, 28, 36);
                    _btnInstall.Visible = true;
                    _btnInstall.Enabled = !string.IsNullOrEmpty(_info.AssetUrl);
                    if (string.IsNullOrEmpty(_info.AssetUrl))
                        _lblStatus.Text += " В релизе не найден файл DesktopTranslator.exe; откройте страницу релиза.";
                }
                else
                {
                    _lblStatus.Text = "Установлена последняя версия.";
                    _lblStatus.ForeColor = Color.FromArgb(86, 94, 106);
                }
            }
            catch (OperationCanceledException)
            {
                if (IsDisposed) return;
                _lblStatus.Text = "Проверка отменена.";
            }
            catch (Exception ex)
            {
                if (IsDisposed) return;
                _lblLatest.Text = "Проверка не выполнена";
                _lblStatus.Text = "Не удалось проверить обновления: " + ex.Message;
                _lblStatus.ForeColor = Color.FromArgb(190, 50, 50);
            }
            finally
            {
                _busy = false;
                if (!IsDisposed) _btnClose.Enabled = true;
            }
        }

        private static string PsQuote(string value)
        {
            return "'" + (value ?? "").Replace("'", "''") + "'";
        }

        private static string CreateApplyUpdateScript(string downloadedExe, string targetExe)
        {
            string errorLog = System.IO.Path.Combine(AppPaths.UpdatesDir, "update-error.log");
            string script =
                "$ErrorActionPreference = 'Stop'\r\n" +
                "Start-Sleep -Seconds 2\r\n" +
                "try {\r\n" +
                "    Copy-Item -LiteralPath " + PsQuote(downloadedExe) + " -Destination " + PsQuote(targetExe) + " -Force\r\n" +
                "    Start-Process -FilePath " + PsQuote(targetExe) + "\r\n" +
                "} catch {\r\n" +
                "    Add-Content -LiteralPath " + PsQuote(errorLog) + " -Value ((Get-Date -Format o) + ' ' + $_.Exception.Message)\r\n" +
                "    try { Start-Process -FilePath " + PsQuote(targetExe) + " } catch { }\r\n" +
                "}\r\n";
            string scriptPath = System.IO.Path.Combine(AppPaths.UpdatesDir, "apply-update.ps1");
            System.IO.File.WriteAllText(scriptPath, script, new System.Text.UTF8Encoding(true));
            return scriptPath;
        }

        private async Task InstallAsync()
        {
            if (_info == null || !_info.HasUpdate || _busy) return;
            var confirm = MessageBox.Show(this,
                "Скачать новый файл Desktop Translator " + _info.LatestVersion + " и заменить текущий EXE?\r\n\r\n" +
                "Программа будет закрыта. Скачанный файл проверяется по SHA-256 из релиза, заменяет текущий DesktopTranslator.exe и запускается заново.\r\n" +
                "Настройки в %LOCALAPPDATA%\\DeskHunt\\DesktopTranslator сохраняются.",
                "Обновление Portable", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (confirm != DialogResult.Yes) return;

            _busy = true;
            _btnInstall.Enabled = false;
            _btnClose.Enabled = false;
            _progress.Visible = true;
            _progress.Value = 0;
            _lblStatus.ForeColor = Color.FromArgb(86, 94, 106);
            _lblStatus.Text = "Загрузка обновления…";
            try
            {
                var progress = new Progress<int>(p => { if (!IsDisposed) _progress.Value = Math.Max(0, Math.Min(100, p)); });
                string path = await _service.DownloadAndVerifyAsync(_info, progress, _cts.Token);
                if (IsDisposed || _cts.IsCancellationRequested) return;
                _lblStatus.Text = "Контрольная сумма SHA-256 подтверждена. Подготовка замены EXE…";
                string targetExe = Environment.ProcessPath ?? Application.ExecutablePath;
                try
                {
                    string scriptPath = CreateApplyUpdateScript(path, targetExe);
                    var psi = new ProcessStartInfo
                    {
                        FileName = "powershell.exe",
                        Arguments = "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"" + scriptPath + "\"",
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        WindowStyle = ProcessWindowStyle.Hidden
                    };
                    Process.Start(psi);
                }
                catch (Exception ex)
                {
                    _lblStatus.Text = "Не удалось подготовить замену EXE: " + ex.Message + "\r\nСкачанный файл сохранён: " + path;
                    _lblStatus.ForeColor = Color.FromArgb(190, 50, 50);
                    _btnInstall.Enabled = true;
                    _progress.Visible = false;
                    return;
                }
                if (_requestExit != null) _requestExit();
                Close();
            }
            catch (OperationCanceledException)
            {
                if (IsDisposed) return;
                _lblStatus.Text = "Загрузка отменена.";
                _btnInstall.Enabled = true;
                _progress.Visible = false;
            }
            catch (Exception ex)
            {
                if (IsDisposed) return;
                _lblStatus.Text = "Ошибка обновления: " + ex.Message;
                _lblStatus.ForeColor = Color.FromArgb(190, 50, 50);
                _btnInstall.Enabled = true;
                _progress.Visible = false;
            }
            finally
            {
                _busy = false;
                if (!IsDisposed) _btnClose.Enabled = true;
            }
        }
    }
}
