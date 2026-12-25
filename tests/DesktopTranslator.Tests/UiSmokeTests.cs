using System;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using DesktopTranslator;
using Xunit;

namespace DesktopTranslator.Tests
{
    public class UiSmokeTests
    {
        private static Exception RunSta(Action action)
        {
            Exception error = null;
            var thread = new Thread(() =>
            {
                try { action(); }
                catch (Exception ex) { error = ex; }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.IsBackground = true;
            thread.Start();
            Assert.True(thread.Join(15000), "STA test thread did not finish");
            return error;
        }

        [Fact]
        public void SettingsForm_ConstructsOnStaThread()
        {
            Exception error = RunSta(() =>
            {
                using (var form = new SettingsForm(new AppSettings(), false, null))
                {
                    form.CreateControl();
                    Assert.Contains("Desktop Translator 2.2.1", form.Text);
                    Assert.True(form.ClientSize.Width >= 700);
                }
            });
            Assert.Null(error);
        }

        [Fact]
        public void TranslationPopup_HandlesStatusAndResultStates()
        {
            Exception error = RunSta(() =>
            {
                var settings = new AppSettings { PopupOpacity = 90, PopupWidth = 560, PopupMaxHeight = 620 };
                using (var popup = new TranslationPopup(new Rectangle(100, 100, 200, 30), settings))
                {
                    popup.CreateControl();
                    popup.ShowStatus("Распознавание текста…");
                    popup.ShowProgress(1, 3);
                    popup.ShowResult("Hello\nworld", "en", "ru");
                    popup.ShowMessage("Текст не распознан", "Сообщение", "Повторить", delegate { });
                    popup.ShowError("Ошибка", "Выбрать область", delegate { });
                    popup.UpdateAnchor(new Rectangle(1500, 800, 100, 20));
                }
            });
            Assert.Null(error);
        }

        [Fact]
        public void SettingsForm_OcrLabelsMonitorChoicesAndStartupOptions_ReflectDefaults()
        {
            Exception error = RunSta(() =>
            {
                using (var form = new SettingsForm(new AppSettings(), false, null))
                {
                    form.CreateControl();
                    Assert.True(form.ConfirmReset);
                    var controls = Descendants(form).ToList();
                    Assert.Contains(controls.OfType<Label>(), l => l.Text == "Улучшение изображения перед распознаванием:");

                    var preprocess = controls.OfType<ComboBox>().Single(c =>
                        c.Items.Count == 3 && c.Items[0].ToString() == "Выключено" &&
                        c.Items[1].ToString() == "Автоматически" && c.Items[2].ToString() == "Всегда");
                    Assert.Equal(1, preprocess.SelectedIndex); // по умолчанию «Автоматически»

                    var cpuSaving = controls.OfType<ComboBox>().Single(c =>
                        c.Items.Count == 3 && c.Items[0].ToString().StartsWith("Быстро") &&
                        c.Items[1].ToString().StartsWith("Сбалансированно") && c.Items[2].ToString().StartsWith("Экономно"));
                    Assert.Equal(0, cpuSaving.SelectedIndex); // по умолчанию «Быстро», без ограничения CPU
                    Assert.Contains(controls.OfType<Label>(), l => l.Text == "Экономия CPU при распознавании:");
                    Assert.Contains(controls.OfType<Label>(), l => l.Text.Contains("увеличивает время распознавания"));
                    Assert.Contains(controls.OfType<Label>(), l => l.Text.Contains("кратковременные всплески"));

                    var monitors = controls.OfType<ComboBox>().Single(c =>
                        c.Items.Count >= 3 && c.Items[0].ToString().StartsWith("Текущий монитор") &&
                        c.Items[c.Items.Count - 1].ToString() == "Все мониторы");
                    int realMonitors = System.Windows.Forms.Screen.AllScreens.Length;
                    Assert.Equal(realMonitors + 2, monitors.Items.Count);
                    for (int i = 0; i < realMonitors; i++)
                        Assert.StartsWith("Монитор " + (i + 1) + " — ", monitors.Items[i + 1].ToString());
                    Assert.Equal(0, monitors.SelectedIndex);

                    var startupNotify = controls.OfType<CheckBox>().Single(c => c.Text == "Показывать уведомление при запуске программы");
                    var startupAutostart = controls.OfType<CheckBox>().Single(c => c.Text == "Показывать уведомление также при автозапуске Windows");
                    Assert.True(startupNotify.Checked);
                    Assert.False(startupAutostart.Checked);
                    Assert.True(startupAutostart.Enabled);
                    startupNotify.Checked = false;
                    Assert.False(startupAutostart.Enabled);
                }
            });
            Assert.Null(error);
        }

        [Fact]
        public void SettingsForm_CpuSavingCombo_ReflectsSavedMode()
        {
            Exception error = RunSta(() =>
            {
                foreach (var pair in new[] { new[] { "balanced", "1" }, new[] { "eco", "2" } })
                {
                    var settings = new AppSettings { OcrCpuSaving = pair[0] };
                    using (var form = new SettingsForm(settings, false, null))
                    {
                        form.CreateControl();
                        var controls = Descendants(form).ToList();
                        var cpuSaving = controls.OfType<ComboBox>().Single(c =>
                            c.Items.Count == 3 && c.Items[0].ToString().StartsWith("Быстро") &&
                            c.Items[1].ToString().StartsWith("Сбалансированно") && c.Items[2].ToString().StartsWith("Экономно"));
                        Assert.Equal(int.Parse(pair[1]), cpuSaving.SelectedIndex);
                    }
                }
            });
            Assert.Null(error);
        }

        private static System.Collections.Generic.IEnumerable<System.Windows.Forms.Control> Descendants(System.Windows.Forms.Control root)
        {
            foreach (System.Windows.Forms.Control c in root.Controls)
            {
                yield return c;
                foreach (var d in Descendants(c)) yield return d;
            }
        }

        [Fact]
        public void UpdateForm_ConstructsOnStaThread()
        {
            Exception error = RunSta(() =>
            {
                using (var form = new UpdateForm(new UpdateService(), delegate { }))
                {
                    form.CreateControl();
                }
            });
            Assert.Null(error);
        }
    }
}
