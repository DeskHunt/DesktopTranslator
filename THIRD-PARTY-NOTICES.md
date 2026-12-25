# Сторонние компоненты Desktop Translator 2.1 Portable

Desktop Translator использует следующие сторонние компоненты. OCR-библиотеки, runtime-библиотеки и языковые модели встроены в `DesktopTranslator.exe`; тексты лицензий находятся в репозитории:
`src\DesktopTranslator\Resources\Licenses\Apache-2.0.txt`, `Leptonica-LICENSE.txt`, `src\DesktopTranslator\Resources\Tessdata\LICENSE-tessdata.txt`. При первом OCR модель лицензии `tessdata` извлекается в `%LOCALAPPDATA%\DeskHunt\DesktopTranslator\Runtime\2.1.0\tessdata\LICENSE-tessdata.txt`.

| Компонент | Назначение | Лицензия | Источник |
|---|---|---|---|
| Tesseract OCR 5 (`tesseract50.dll`, `leptonica-1.82.0.dll`) | Локальное распознавание текста | Apache License 2.0 (Tesseract), BSD 2-Clause (Leptonica) | https://github.com/tesseract-ocr/tesseract , https://github.com/DanBloomberg/leptonica |
| Обёртка Tesseract для .NET (`Tesseract.dll`, пакет `Tesseract` 5.2.0) | Вызов Tesseract из C# | Apache License 2.0 | https://github.com/charlesw/tesseract |
| Языковые модели `tessdata_fast` (`*.traineddata`) | Модели распознавания 14 языков и OSD | Apache License 2.0 | https://github.com/tesseract-ocr/tessdata_fast |
| Microsoft Visual C++ Runtime DLL (`msvcp140.dll`, `vcruntime140.dll`, `vcruntime140_1.dll`) | Среда выполнения native-библиотек Tesseract | Microsoft Visual C++ Redistributable (распространяется вместе с приложением) | https://learn.microsoft.com/cpp/windows/latest-supported-vc-redist |
| .NET 10 Windows Desktop Runtime (self-contained single-file) | Среда выполнения WinForms/WPF-приложения | MIT License | https://github.com/dotnet/runtime , https://github.com/dotnet/windowsdesktop |

Сервис перевода использует публичные веб-интерфейсы Google Translate. Текст, отправляемый на перевод, передаётся внешнему сервису Google; изображения экрана и результаты OCR на внешние сервисы не отправляются.
