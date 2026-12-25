using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using DesktopTranslator;
using Xunit;

namespace DesktopTranslator.Tests
{
    public class HotkeyManagerTests
    {
        private const uint WM_HOTKEY = 0x0312;
        private const uint MOD_ALT = 0x1, MOD_CONTROL = 0x2, MOD_SHIFT = 0x4, MOD_WIN = 0x8, MOD_NOREPEAT = 0x4000;

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        private static AppSettings Settings(string sel, string reg, string full)
        {
            return new AppSettings { HotkeySelection = sel, HotkeyRegion = reg, HotkeyFullScreen = full };
        }

        private static bool ProbeFree(string gesture)
        {
            uint mods, vk;
            Assert.True(HotkeyGesture.TryParse(gesture, out mods, out vk));
            bool ok = RegisterHotKey(IntPtr.Zero, 990, mods | MOD_NOREPEAT, vk);
            if (ok) UnregisterHotKey(IntPtr.Zero, 990);
            return ok;
        }

        private static int LastError()
        {
            return Marshal.GetLastWin32Error();
        }

        [Fact]
        public void RegisterInitial_RegistersAllThree_DispatchesWmHotkey_AndReleasesOnDispose()
        {
            string a = "Ctrl+Alt+Shift+F13", b = "Ctrl+Alt+Shift+F14", c = "Ctrl+Alt+Shift+F15";
            Assert.True(ProbeFree(a) && ProbeFree(b) && ProbeFree(c));
            var received = new List<HotkeyAction>();
            using (var manager = new GlobalHotkeyManager())
            {
                manager.Pressed += action => received.Add(action);
                List<string> failures = manager.RegisterInitial(Settings(a, b, c));
                Assert.Empty(failures);
                Assert.NotEqual(IntPtr.Zero, manager.MessageWindowHandle);
                List<HotkeyStatusInfo> statuses = manager.GetStatuses();
                Assert.Equal(3, statuses.Count);
                Assert.All(statuses, s => Assert.True(s.Registered, s.DisplayStatus));
                Assert.Equal("Ctrl+Alt+Shift+F13", statuses.Single(s => s.Action == HotkeyAction.TranslateSelection).HotkeyText);
                Assert.Equal("Ctrl+Alt+Shift+F14", statuses.Single(s => s.Action == HotkeyAction.TranslateRegion).HotkeyText);
                Assert.Equal("Ctrl+Alt+Shift+F15", statuses.Single(s => s.Action == HotkeyAction.TranslateFullScreen).HotkeyText);
                Assert.False(ProbeFree(a));
                Assert.False(ProbeFree(b));
                Assert.False(ProbeFree(c));

                SendMessage(manager.MessageWindowHandle, WM_HOTKEY, new IntPtr((int)HotkeyAction.TranslateSelection), IntPtr.Zero);
                SendMessage(manager.MessageWindowHandle, WM_HOTKEY, new IntPtr((int)HotkeyAction.TranslateRegion), IntPtr.Zero);
                SendMessage(manager.MessageWindowHandle, WM_HOTKEY, new IntPtr((int)HotkeyAction.TranslateFullScreen), IntPtr.Zero);
                Assert.Equal(new[] { HotkeyAction.TranslateSelection, HotkeyAction.TranslateRegion, HotkeyAction.TranslateFullScreen }, received);
            }
            Assert.True(ProbeFree(a));
            Assert.True(ProbeFree(b));
            Assert.True(ProbeFree(c));
        }

        [Fact]
        public void TryReplaceAll_Success_RegistersNew_ReleasesOld_AndKeepsDispatcher()
        {
            string oldA = "Ctrl+Alt+Shift+F16", oldB = "Ctrl+Alt+Shift+F17", oldC = "Ctrl+Alt+Shift+F18";
            string newB = "Ctrl+Alt+Shift+F19";
            using (var manager = new GlobalHotkeyManager())
            {
                var received = new List<HotkeyAction>();
                manager.Pressed += action => received.Add(action);
                Assert.Empty(manager.RegisterInitial(Settings(oldA, oldB, oldC)));
                List<string> failures;
                Assert.True(manager.TryReplaceAll(Settings(oldA, newB, oldC), out failures), string.Join("; ", failures));
                Assert.Empty(failures);
                Assert.True(ProbeFree(oldB));
                Assert.False(ProbeFree(newB));
                Assert.False(ProbeFree(oldA));
                Assert.False(ProbeFree(oldC));
                var region = manager.GetStatuses().Single(s => s.Action == HotkeyAction.TranslateRegion);
                Assert.True(region.Registered);
                Assert.Equal(newB, region.HotkeyText);
                SendMessage(manager.MessageWindowHandle, WM_HOTKEY, new IntPtr((int)HotkeyAction.TranslateRegion), IntPtr.Zero);
                Assert.Equal(new[] { HotkeyAction.TranslateRegion }, received);
            }
            Assert.True(ProbeFree(oldA));
            Assert.True(ProbeFree(newB));
            Assert.True(ProbeFree(oldC));
        }

        [Fact]
        public void TryReplaceAll_Conflict_RollsBack_OldHotkeyStillWorks()
        {
            string oldA = "Ctrl+Alt+Shift+F20", oldB = "Ctrl+Alt+Shift+F21", oldC = "Ctrl+Alt+Shift+F22";
            string busy = "Ctrl+Alt+Shift+F23";
            uint busyMods, busyVk;
            Assert.True(HotkeyGesture.TryParse(busy, out busyMods, out busyVk));
            Assert.True(RegisterHotKey(IntPtr.Zero, 991, busyMods | MOD_NOREPEAT, busyVk), "test conflict combo is unexpectedly occupied");
            try
            {
                using (var manager = new GlobalHotkeyManager())
                {
                    var received = new List<HotkeyAction>();
                    manager.Pressed += action => received.Add(action);
                    Assert.Empty(manager.RegisterInitial(Settings(oldA, oldB, oldC)));
                    List<string> failures;
                    Assert.False(manager.TryReplaceAll(Settings(oldA, busy, oldC), out failures));
                    Assert.Contains(failures, f => f.Contains("уже используется другой программой"));
                    List<HotkeyStatusInfo> statuses = manager.GetStatuses();
                    Assert.All(statuses, s => Assert.True(s.Registered, s.DisplayStatus));
                    var region = statuses.Single(s => s.Action == HotkeyAction.TranslateRegion);
                    Assert.Equal(oldB, region.HotkeyText);
                    Assert.Equal(HotkeyAction.TranslateRegion, region.Action);
                    Assert.False(ProbeFree(oldA));
                    Assert.False(ProbeFree(oldB));
                    Assert.False(ProbeFree(oldC));
                    SendMessage(manager.MessageWindowHandle, WM_HOTKEY, new IntPtr((int)HotkeyAction.TranslateRegion), IntPtr.Zero);
                    Assert.Equal(new[] { HotkeyAction.TranslateRegion }, received);
                }
                Assert.True(ProbeFree(oldA));
                Assert.True(ProbeFree(oldB));
                Assert.True(ProbeFree(oldC));
            }
            finally
            {
                UnregisterHotKey(IntPtr.Zero, 991);
            }
        }

        [Fact]
        public void Suspend_ReleasesActiveHotkeys_ResumeRestoresAndDispatches()
        {
            string a = "Ctrl+Alt+Shift+F13", b = "Ctrl+Alt+Shift+F14", c = "Ctrl+Alt+Shift+F15";
            using (var manager = new GlobalHotkeyManager())
            {
                var received = new List<HotkeyAction>();
                manager.Pressed += action => received.Add(action);
                Assert.Empty(manager.RegisterInitial(Settings(a, b, c)));
                Assert.False(ProbeFree(a));
                Assert.False(ProbeFree(b));
                Assert.False(ProbeFree(c));

                manager.Suspend();
                Assert.True(ProbeFree(a));
                Assert.True(ProbeFree(b));
                Assert.True(ProbeFree(c));
                // Логические статусы сохраняются, пока запись поля приостановлена.
                Assert.All(manager.GetStatuses(), s => Assert.True(s.Registered, s.DisplayStatus));

                manager.Resume();
                Assert.False(ProbeFree(a));
                Assert.False(ProbeFree(b));
                Assert.False(ProbeFree(c));
                Assert.All(manager.GetStatuses(), s => Assert.True(s.Registered, s.DisplayStatus));
                SendMessage(manager.MessageWindowHandle, WM_HOTKEY, new IntPtr((int)HotkeyAction.TranslateRegion), IntPtr.Zero);
                Assert.Equal(new[] { HotkeyAction.TranslateRegion }, received);
            }
            Assert.True(ProbeFree(a));
            Assert.True(ProbeFree(b));
            Assert.True(ProbeFree(c));
        }

        [Fact]
        public void Suspend_Then_TryReplaceAll_ResumesAndRegistersNewHotkeys()
        {
            string oldA = "Ctrl+Alt+Shift+F13", oldB = "Ctrl+Alt+Shift+F14", oldC = "Ctrl+Alt+Shift+F15";
            string newA = "Ctrl+Alt+Shift+F16", newB = "Ctrl+Alt+Shift+F17";
            using (var manager = new GlobalHotkeyManager())
            {
                Assert.Empty(manager.RegisterInitial(Settings(oldA, oldB, oldC)));
                manager.Suspend();
                Assert.True(ProbeFree(oldA));
                Assert.True(ProbeFree(oldB));
                Assert.True(ProbeFree(oldC));

                List<string> failures;
                Assert.True(manager.TryReplaceAll(Settings(newA, "", newB), out failures), string.Join("; ", failures));
                Assert.True(ProbeFree(oldA));
                Assert.True(ProbeFree(oldB));
                Assert.True(ProbeFree(oldC));
                Assert.False(ProbeFree(newA));
                Assert.False(ProbeFree(newB));
                List<HotkeyStatusInfo> statuses = manager.GetStatuses();
                Assert.Equal(newA, statuses.Single(s => s.Action == HotkeyAction.TranslateSelection).HotkeyText);
                Assert.Equal(HotkeyRegistrationState.Disabled, statuses.Single(s => s.Action == HotkeyAction.TranslateRegion).State);
                Assert.Equal(newB, statuses.Single(s => s.Action == HotkeyAction.TranslateFullScreen).HotkeyText);
            }
            Assert.True(ProbeFree(newA));
            Assert.True(ProbeFree(newB));
        }

        [Fact]
        public void RegisterInitial_DuplicateAndInvalidGestures_AreNotRegistered()
        {
            string dup = "Ctrl+Alt+Shift+F24";
            using (var manager = new GlobalHotkeyManager())
            {
                List<string> failures = manager.RegisterInitial(Settings(dup, dup, dup));
                Assert.Equal(2, failures.Count);
                Assert.Contains(failures, f => f.Contains("уже используется"));
                var statuses = manager.GetStatuses();
                Assert.Equal(HotkeyRegistrationState.Registered, statuses[0].State);
                Assert.Equal(HotkeyRegistrationState.Duplicate, statuses[1].State);
                Assert.Equal(HotkeyRegistrationState.Duplicate, statuses[2].State);
                Assert.False(statuses[1].Registered);
            }
            Assert.True(ProbeFree(dup));

            using (var manager = new GlobalHotkeyManager())
            {
                List<string> failures = manager.RegisterInitial(Settings("Ctrl+Alt", "F13", "Ctrl+Alt+Shift+NotAKey"));
                Assert.Equal(3, failures.Count);
                Assert.All(manager.GetStatuses(), s => Assert.Equal(HotkeyRegistrationState.Invalid, s.State));
            }
        }

        [Fact]
        public void RefreshStatuses_DetectsLostRegistration_ThenReplaceRestoresIt()
        {
            string a = "Ctrl+Alt+Shift+F13", b = "Ctrl+Alt+Shift+F14", c = "Ctrl+Alt+Shift+F15";
            using (var manager = new GlobalHotkeyManager())
            {
                Assert.Empty(manager.RegisterInitial(Settings(a, b, c)));
                Assert.True(UnregisterHotKey(manager.MessageWindowHandle, (int)HotkeyAction.TranslateSelection));
                List<HotkeyStatusInfo> refreshed = manager.RefreshStatuses();
                Assert.Equal(HotkeyRegistrationState.NotRegistered, refreshed.Single(s => s.Action == HotkeyAction.TranslateSelection).State);
                Assert.Equal(HotkeyRegistrationState.Registered, refreshed.Single(s => s.Action == HotkeyAction.TranslateRegion).State);
                Assert.Equal(HotkeyRegistrationState.Registered, refreshed.Single(s => s.Action == HotkeyAction.TranslateFullScreen).State);

                List<string> failures;
                Assert.True(manager.TryReplaceAll(Settings(a, b, c), out failures), string.Join("; ", failures));
                Assert.All(manager.GetStatuses(), s => Assert.True(s.Registered, s.DisplayStatus));
                Assert.False(ProbeFree(a));
            }
            Assert.True(ProbeFree(a));
            Assert.True(ProbeFree(b));
            Assert.True(ProbeFree(c));
        }

        [Fact]
        public void DisabledModes_ReleaseAndSkipHotkeys_EnableRegistersThemAgain()
        {
            string a = "Ctrl+Alt+Shift+F13", b = "Ctrl+Alt+Shift+F14", c = "Ctrl+Alt+Shift+F15";
            using (var manager = new GlobalHotkeyManager())
            {
                var regionOff = Settings(a, b, c);
                regionOff.RegionTranslationEnabled = false;
                Assert.Empty(manager.RegisterInitial(regionOff));
                var statuses = manager.GetStatuses();
                Assert.Equal(HotkeyRegistrationState.Registered, statuses.Single(s => s.Action == HotkeyAction.TranslateSelection).State);
                Assert.Equal(HotkeyRegistrationState.Disabled, statuses.Single(s => s.Action == HotkeyAction.TranslateRegion).State);
                Assert.Equal(HotkeyRegistrationState.Registered, statuses.Single(s => s.Action == HotkeyAction.TranslateFullScreen).State);
                Assert.Equal("Отключена", statuses.Single(s => s.Action == HotkeyAction.TranslateRegion).DisplayStatus);
                Assert.True(ProbeFree(b));
                Assert.False(ProbeFree(a));
                Assert.False(ProbeFree(c));

                // Включаем область, отключаем весь экран: F14 должна зарегистрироваться, F15 — освободиться.
                var fullOff = Settings(a, b, c);
                fullOff.FullScreenTranslationEnabled = false;
                List<string> failures;
                Assert.True(manager.TryReplaceAll(fullOff, out failures), string.Join("; ", failures));
                statuses = manager.GetStatuses();
                Assert.Equal(HotkeyRegistrationState.Registered, statuses.Single(s => s.Action == HotkeyAction.TranslateRegion).State);
                Assert.Equal(HotkeyRegistrationState.Disabled, statuses.Single(s => s.Action == HotkeyAction.TranslateFullScreen).State);
                Assert.False(ProbeFree(b));
                Assert.True(ProbeFree(c));
                Assert.False(ProbeFree(a));

                // Оба OCR-режима выключены: остаётся только базовый перевод выделенного текста.
                var bothOff = Settings(a, b, c);
                bothOff.RegionTranslationEnabled = false;
                bothOff.FullScreenTranslationEnabled = false;
                Assert.True(manager.TryReplaceAll(bothOff, out failures), string.Join("; ", failures));
                statuses = manager.GetStatuses();
                Assert.Single(statuses, s => s.Registered);
                Assert.True(statuses.Single(s => s.Action == HotkeyAction.TranslateSelection).Registered);
                Assert.True(ProbeFree(b));
                Assert.True(ProbeFree(c));
                Assert.False(ProbeFree(a));

                // Включаем оба обратно.
                var bothOn = Settings(a, b, c);
                Assert.True(manager.TryReplaceAll(bothOn, out failures), string.Join("; ", failures));
                Assert.All(manager.GetStatuses(), s => Assert.True(s.Registered, s.DisplayStatus));
                Assert.False(ProbeFree(a));
                Assert.False(ProbeFree(b));
                Assert.False(ProbeFree(c));
            }
            Assert.True(ProbeFree(a));
            Assert.True(ProbeFree(b));
            Assert.True(ProbeFree(c));
        }

        [Fact]
        public void HotkeyGesture_SupportsWinNavigationNumpadAndOemKeys()
        {
            uint mods, vk;
            Assert.True(HotkeyGesture.TryParse("Ctrl+Win+F13", out mods, out vk));
            Assert.Equal(MOD_CONTROL | MOD_WIN, mods);
            Assert.Equal((uint)0x7C, vk);
            Assert.Equal("Ctrl+Win+F13", HotkeyGesture.Format(mods, vk));

            Assert.True(HotkeyGesture.TryParse("Alt+Shift+Num5", out mods, out vk));
            Assert.Equal("Alt+Shift+Num5", HotkeyGesture.Format(mods, vk));

            Assert.True(HotkeyGesture.TryParse("Ctrl+Alt+OemPeriod", out mods, out vk));
            Assert.Equal("Ctrl+Alt+Period", HotkeyGesture.Format(mods, vk));
            Assert.Equal("Ctrl+Alt+Period", HotkeyGesture.Normalize("alt + ctrl + period"));

            Assert.True(HotkeyGesture.TryParse("Ctrl+Win+Left", out mods, out vk));
            Assert.Equal("Ctrl+Win+Left", HotkeyGesture.Format(mods, vk));

            Assert.False(HotkeyGesture.TryParse("Win", out mods, out vk));
            Assert.False(HotkeyGesture.TryParse("Ctrl+Alt+F25", out mods, out vk));
            Assert.False(HotkeyGesture.TryParse("Ctrl+Alt+UnknownKey", out mods, out vk));

            Assert.Equal("Ctrl+Win+T", HotkeyGesture.Capture(System.Windows.Forms.Keys.T,
                System.Windows.Forms.Keys.Control, true));
            Assert.Null(HotkeyGesture.Capture(System.Windows.Forms.Keys.ControlKey,
                System.Windows.Forms.Keys.Control, false));
        }

        [Fact]
        public void EmptyGestures_DisableOnlyHotkeys_NotFunctions_AndCanBeReenabled()
        {
            string a = "Ctrl+Alt+Shift+F13", b = "Ctrl+Alt+Shift+F14", c = "Ctrl+Alt+Shift+F15";
            using (var manager = new GlobalHotkeyManager())
            {
                var onlySelection = Settings(a, "", "");
                Assert.Empty(manager.RegisterInitial(onlySelection));
                var statuses = manager.GetStatuses();
                Assert.True(statuses.Single(s => s.Action == HotkeyAction.TranslateSelection).Registered);
                Assert.Equal(HotkeyRegistrationState.Disabled, statuses.Single(s => s.Action == HotkeyAction.TranslateRegion).State);
                Assert.Equal("", statuses.Single(s => s.Action == HotkeyAction.TranslateRegion).HotkeyText);
                Assert.Equal(HotkeyRegistrationState.Disabled, statuses.Single(s => s.Action == HotkeyAction.TranslateFullScreen).State);
                Assert.False(ProbeFree(a));
                Assert.True(ProbeFree(b));
                Assert.True(ProbeFree(c));

                List<string> failures;
                var allEmpty = Settings("", "", "");
                Assert.True(manager.TryReplaceAll(allEmpty, out failures), string.Join("; ", failures));
                Assert.All(manager.GetStatuses(), s => Assert.Equal(HotkeyRegistrationState.Disabled, s.State));
                Assert.True(ProbeFree(a));
                Assert.True(ProbeFree(b));
                Assert.True(ProbeFree(c));

                var allOn = Settings(a, b, c);
                Assert.True(manager.TryReplaceAll(allOn, out failures), string.Join("; ", failures));
                Assert.All(manager.GetStatuses(), s => Assert.True(s.Registered, s.DisplayStatus));
                Assert.False(ProbeFree(a));
                Assert.False(ProbeFree(b));
                Assert.False(ProbeFree(c));
            }
            Assert.True(ProbeFree(a));
            Assert.True(ProbeFree(b));
            Assert.True(ProbeFree(c));
        }

        [Fact]
        public void SettingsForm_EmptyHotkeys_AreSavedAsDisabled()
        {
            Exception error = null;
            var thread = new System.Threading.Thread(() =>
            {
                try
                {
                    using (var form = new SettingsForm(new AppSettings(), false, null))
                    {
                        form.CreateControl();
                        var boxes = Descendants(form).OfType<TextBox>()
                            .Where(t => t.ReadOnly && t.Parent is TabPage && ((TabPage)t.Parent).Text == "Горячие клавиши")
                            .OrderBy(t => t.Top).ToList();
                        Assert.Equal(3, boxes.Count);
                        boxes[0].Text = "";
                        boxes[1].Text = "Ctrl+Alt+Q";
                        boxes[2].Text = "";
                        typeof(SettingsForm).GetMethod("BtnSave_Click", BindingFlags.Instance | BindingFlags.NonPublic)
                            .Invoke(form, new object[] { form, EventArgs.Empty });
                        Assert.NotNull(form.ResultSettings);
                        Assert.Equal("", form.ResultSettings.HotkeySelection);
                        Assert.Equal("Ctrl+Alt+Q", form.ResultSettings.HotkeyRegion);
                        Assert.Equal("", form.ResultSettings.HotkeyFullScreen);
                    }
                }
                catch (Exception ex) { error = ex; }
            });
            thread.SetApartmentState(System.Threading.ApartmentState.STA);
            thread.IsBackground = true;
            thread.Start();
            Assert.True(thread.Join(15000), "STA test thread did not finish");
            Assert.Null(error);
        }

        [Fact]
        public void SettingsForm_HotkeyField_AppliesImmediately_OnCaptureAndClear()
        {
            var statuses = InitialStatuses();
            var applyCalls = new List<string[]>();
            var captureStates = new List<bool>();
            Exception error = null;
            var thread = new System.Threading.Thread(() =>
            {
                try
                {
                    using (var form = new SettingsForm(new AppSettings(), false, null, statuses, null, null,
                               (sel, reg, full) =>
                               {
                                   applyCalls.Add(new[] { sel, reg, full });
                                   var updated = new List<HotkeyStatusInfo>
                                   {
                                       Status(HotkeyAction.TranslateSelection, sel),
                                       Status(HotkeyAction.TranslateRegion, reg),
                                       Status(HotkeyAction.TranslateFullScreen, full)
                                   };
                                   return new HotkeyResetResult { Ok = true, Statuses = updated, ActualSelection = sel, ActualRegion = reg, ActualFullScreen = full };
                               },
                               capture => captureStates.Add(capture)))
                    {
                        form.CreateControl();
                        var boxes = Descendants(form).OfType<TextBox>()
                            .Where(t => t.ReadOnly && t.Parent is TabPage && ((TabPage)t.Parent).Text == "Горячие клавиши")
                            .OrderBy(t => t.Top).ToList();
                        Assert.Equal(3, boxes.Count);
                        var labels = Descendants(form).OfType<Label>().ToList();

                        // Реальный захват Ctrl+F8 в поле выделенного текста сразу применяет новую клавишу.
                        InvokePrivate(form, "HandleHotkeyKey", boxes[0], Keys.F8, Keys.Control, false);
                        Assert.Single(applyCalls);
                        Assert.Equal(new[] { "Ctrl+F8", "Ctrl+F2", "Ctrl+F3" }, applyCalls[0]);
                        Assert.Equal("Ctrl+F8", boxes[0].Text);
                        Assert.Contains(false, captureStates); // старые клавиши возобновлены перед заменой
                        Assert.Contains(labels, l => l.Text.Contains("Сочетания применены, зарегистрированы и сохранены."));

                        // Backspace без модификаторов очищает поле области экрана и сразу применяет отключение.
                        InvokePrivate(form, "HandleHotkeyKey", boxes[1], Keys.Back, Keys.None, false);
                        Assert.Equal(2, applyCalls.Count);
                        Assert.Equal(new[] { "Ctrl+F8", "", "Ctrl+F3" }, applyCalls[1]);
                        Assert.Equal("", boxes[1].Text);
                        Assert.Contains(labels, l => l.Text.Contains("Сочетания применены, зарегистрированы и сохранены."));

                        // Сохранение окна использует уже применённые значения.
                        InvokePrivate(form, "BtnSave_Click", form, EventArgs.Empty);
                        Assert.NotNull(form.ResultSettings);
                        Assert.Equal("Ctrl+F8", form.ResultSettings.HotkeySelection);
                        Assert.Equal("", form.ResultSettings.HotkeyRegion);
                        Assert.Equal("Ctrl+F3", form.ResultSettings.HotkeyFullScreen);
                    }
                }
                catch (Exception ex) { error = ex; }
            });
            thread.SetApartmentState(System.Threading.ApartmentState.STA);
            thread.IsBackground = true;
            thread.Start();
            Assert.True(thread.Join(15000), "STA test thread did not finish");
            Assert.Null(error);
        }

        [Fact]
        public void SettingsForm_HotkeyField_FailedApplyRestoresPreviousValues()
        {
            var statuses = InitialStatuses();
            Exception error = null;
            var thread = new System.Threading.Thread(() =>
            {
                try
                {
                    using (var form = new SettingsForm(new AppSettings(), false, null, statuses, null, null,
                               (sel, reg, full) => new HotkeyResetResult
                               {
                                   Ok = false, Statuses = statuses,
                                   ActualSelection = "Ctrl+F1", ActualRegion = "Ctrl+F2", ActualFullScreen = "Ctrl+F3"
                               }))
                    {
                        form.CreateControl();
                        var boxes = Descendants(form).OfType<TextBox>()
                            .Where(t => t.ReadOnly && t.Parent is TabPage && ((TabPage)t.Parent).Text == "Горячие клавиши")
                            .OrderBy(t => t.Top).ToList();
                        boxes[0].Text = "Ctrl+Alt+Shift+F23"; // конфликт/ошибка регистрации
                        InvokePrivate(form, "ApplyCapturedHotkeys");
                        Assert.Equal("Ctrl+F1", boxes[0].Text);
                        Assert.Equal("Ctrl+F2", boxes[1].Text);
                        Assert.Equal("Ctrl+F3", boxes[2].Text);
                        var labels = Descendants(form).OfType<Label>().ToList();
                        Assert.Contains(labels, l => l.Text.Contains("не применено"));
                    }
                }
                catch (Exception ex) { error = ex; }
            });
            thread.SetApartmentState(System.Threading.ApartmentState.STA);
            thread.IsBackground = true;
            thread.Start();
            Assert.True(thread.Join(15000), "STA test thread did not finish");
            Assert.Null(error);
        }

        private static List<HotkeyStatusInfo> InitialStatuses()
        {
            return new List<HotkeyStatusInfo>
            {
                new HotkeyStatusInfo { Action = HotkeyAction.TranslateSelection, State = HotkeyRegistrationState.Registered, HotkeyText = "Ctrl+F1" },
                new HotkeyStatusInfo { Action = HotkeyAction.TranslateRegion, State = HotkeyRegistrationState.Registered, HotkeyText = "Ctrl+F2" },
                new HotkeyStatusInfo { Action = HotkeyAction.TranslateFullScreen, State = HotkeyRegistrationState.Registered, HotkeyText = "Ctrl+F3" }
            };
        }

        private static HotkeyStatusInfo Status(HotkeyAction action, string text)
        {
            return new HotkeyStatusInfo
            {
                Action = action, HotkeyText = text,
                State = string.IsNullOrEmpty(text) ? HotkeyRegistrationState.Disabled : HotkeyRegistrationState.Registered
            };
        }

        private static void InvokePrivate(object target, string name, params object[] args)
        {
            typeof(SettingsForm).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(target, args);
        }

        [Fact]
        public void SettingsForm_HotkeyStatusesCheckAndReset_UseRealCallbacks()
        {
            var statuses = new List<HotkeyStatusInfo>
            {
                new HotkeyStatusInfo { Action = HotkeyAction.TranslateSelection, State = HotkeyRegistrationState.Registered, HotkeyText = "Ctrl+F1" },
                new HotkeyStatusInfo { Action = HotkeyAction.TranslateRegion, State = HotkeyRegistrationState.Registered, HotkeyText = "Ctrl+F2" },
                new HotkeyStatusInfo { Action = HotkeyAction.TranslateFullScreen, State = HotkeyRegistrationState.Registered, HotkeyText = "Ctrl+F3" }
            };
            int checkCalls = 0, resetCalls = 0;
            Exception error = null;
            var thread = new System.Threading.Thread(() =>
            {
                try
                {
                    using (var form = new SettingsForm(new AppSettings(), false, null, statuses,
                               () => { checkCalls++; return statuses; },
                               () => { resetCalls++; return new HotkeyResetResult { Ok = true, Statuses = statuses, ActualSelection = "Ctrl+F1", ActualRegion = "Ctrl+F2", ActualFullScreen = "Ctrl+F3" }; }))
                    {
                        form.CreateControl();
                        form.ConfirmReset = false;
                        var labels = Descendants(form).OfType<Label>().ToList();
                        Assert.Contains(labels, l => l.Text == "Статус: Зарегистрирована");
                        var checkButton = Descendants(form).OfType<Button>().Single(b => b.Text == "Проверить горячие клавиши");
                        InvokeClick(checkButton);
                        Assert.Equal(1, checkCalls);
                        Assert.Contains(labels, l => l.Text == "Проверено: зарегистрировано 3 из 3.");
                        var resetButton = Descendants(form).OfType<Button>().Single(b => b.Text.StartsWith("Сбросить стандартные"));
                        InvokeClick(resetButton);
                        Assert.Equal(1, resetCalls);
                        Assert.Contains(labels, l => l.Text.Contains("Стандартные комбинации Ctrl+F1 / F2 / F3 применены"));
                        var regionCheck = Descendants(form).OfType<CheckBox>().Single(c => c.Text.StartsWith("Разрешить перевод области"));
                        var fullCheck = Descendants(form).OfType<CheckBox>().Single(c => c.Text.StartsWith("Разрешить перевод всего"));
                        Assert.True(regionCheck.Checked);
                        Assert.True(fullCheck.Checked);
                        fullCheck.Checked = false;
                        typeof(SettingsForm).GetMethod("BtnSave_Click", BindingFlags.Instance | BindingFlags.NonPublic)
                            .Invoke(form, new object[] { form, EventArgs.Empty });
                        Assert.NotNull(form.ResultSettings);
                        Assert.Equal("Ctrl+F1", form.ResultSettings.HotkeySelection);
                        Assert.Equal("Ctrl+F2", form.ResultSettings.HotkeyRegion);
                        Assert.Equal("Ctrl+F3", form.ResultSettings.HotkeyFullScreen);
                        Assert.True(form.ResultSettings.RegionTranslationEnabled);
                        Assert.False(form.ResultSettings.FullScreenTranslationEnabled);
                        Assert.True(form.ResultSettings.ShowStartupNotification);
                    }
                }
                catch (Exception ex) { error = ex; }
            });
            thread.SetApartmentState(System.Threading.ApartmentState.STA);
            thread.IsBackground = true;
            thread.Start();
            Assert.True(thread.Join(15000), "STA test thread did not finish");
            Assert.Null(error);
        }

        private static IEnumerable<System.Windows.Forms.Control> Descendants(System.Windows.Forms.Control root)
        {
            foreach (System.Windows.Forms.Control c in root.Controls)
            {
                yield return c;
                foreach (var d in Descendants(c)) yield return d;
            }
        }

        private static void InvokeClick(System.Windows.Forms.Button button)
        {
            typeof(System.Windows.Forms.Button)
                .GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(button, new object[] { EventArgs.Empty });
        }
    }
}
