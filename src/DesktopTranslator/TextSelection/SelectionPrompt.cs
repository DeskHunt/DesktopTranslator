namespace DesktopTranslator
{
    public enum SelectionRecoveryAction
    {
        None,
        TranslateRegion,
        RestartAsAdministrator
    }

    public sealed class SelectionPrompt
    {
        public string Message = "";
        public string ActionText = "";
        public SelectionRecoveryAction Action = SelectionRecoveryAction.None;
    }

    // Текст и действие для окна «Текст не выделен» вынесены отдельно, чтобы покрыть тестами
    // обычный сценарий и подсказку для программ, запущенных от имени администратора.
    public static class SelectionPromptBuilder
    {
        public static SelectionPrompt Build(AppSettings settings, SelectionResult selection)
        {
            settings = settings ?? new AppSettings();
            selection = selection ?? new SelectionResult();
            var prompt = new SelectionPrompt();

            if (selection.ElevatedTargetBlocked)
            {
                prompt.Message = "Активная программа запущена от имени администратора. Windows не разрешает обычному процессу копировать выделенный текст из такой программы.\n\n" +
                                 "Нажмите «Запустить от администратора» и подтвердите запрос UAC, затем повторите перевод. Можно также перевести область экрана";
                if (settings.RegionTranslationEnabled)
                {
                    prompt.Message += string.IsNullOrWhiteSpace(settings.HotkeyRegion)
                        ? " (меню трея) — изображение распознаётся локально."
                        : " (" + settings.HotkeyRegion + ") — изображение распознаётся локально.";
                }
                else
                {
                    prompt.Message += " — включите её на вкладке «Распознавание OCR».";
                }
                prompt.ActionText = "Запустить от администратора";
                prompt.Action = SelectionRecoveryAction.RestartAsAdministrator;
                return prompt;
            }

            prompt.Message = "Текст не выделен.\n" +
                             (string.IsNullOrWhiteSpace(settings.HotkeySelection)
                                 ? "Вызовите перевод выделенного текста из меню трея."
                                 : "Выделите текст и нажмите " + settings.HotkeySelection + ".");
            if (settings.RegionTranslationEnabled)
            {
                prompt.Message += "\n\nЕсли текст нельзя выделить в этой программе, переведите область экрана — она распознаётся локально.";
                prompt.ActionText = "Перевести область экрана";
                prompt.Action = SelectionRecoveryAction.TranslateRegion;
            }
            else
            {
                prompt.Message += "\n\nПеревод области экрана отключён в настройках. Включить его можно на вкладке «Распознавание OCR».";
            }
            if (!string.IsNullOrWhiteSpace(selection.Error)) prompt.Message += "\n\n" + selection.Error;
            return prompt;
        }
    }
}
