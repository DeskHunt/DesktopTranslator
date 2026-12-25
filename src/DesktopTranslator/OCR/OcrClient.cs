using System;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;

namespace DesktopTranslator
{
    public sealed class OcrClient
    {
        // Используется тестами; в приложении worker — это тот же DesktopTranslator.exe.
        public static string WorkerPathOverride { get; set; }

        // Одно изображение в отдельном OCR-процессе. Для серии изображений одной операции
        // используйте OcrWorkerSession / OcrOperation, чтобы не запускать процесс повторно.
        public async Task<OcrWorkerResponse> RecognizeAsync(Bitmap source, string tessdataPath, string languages,
            bool autoLanguage, string preprocess, CancellationToken ct)
        {
            using (var session = new OcrWorkerSession())
            {
                return await session.RecognizeAsync(source, tessdataPath, languages, autoLanguage, preprocess, ct).ConfigureAwait(false);
            }
        }
    }

    // OCR в пределах одного пользовательского действия: один worker и одни загруженные
    // языковые модели на все изображения операции (актуально для Ctrl+F3 с несколькими мониторами).
    public sealed class OcrOperation : IDisposable
    {
        private readonly OcrWorkerSession _session = new OcrWorkerSession();
        private readonly SemaphoreSlim _gate = new SemaphoreSlim(1, 1);

        public async Task<OcrWorkerResponse> RecognizeAsync(Bitmap image, AppSettings settings, CancellationToken ct)
        {
            if (image == null) throw new ArgumentNullException(nameof(image));
            await _gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                ct.ThrowIfCancellationRequested();
                return await _session.RecognizeAsync(image, AppPaths.TessdataDir, settings.OcrLanguages,
                    settings.OcrAutoLanguage, settings.OcrPreprocess, ct, settings.OcrCpuSaving).ConfigureAwait(false);
            }
            finally
            {
                _gate.Release();
            }
        }

        public void Dispose()
        {
            _session.Dispose();
            _gate.Dispose();
        }
    }

    public sealed class ScreenTextRecognizer
    {
        public OcrOperation BeginOperation()
        {
            return new OcrOperation();
        }

        // Совместимый одиночный вызов: один worker на изображение.
        public async Task<OcrWorkerResponse> RecognizeAsync(Bitmap image, AppSettings settings, CancellationToken ct)
        {
            using (OcrOperation operation = BeginOperation())
            {
                return await operation.RecognizeAsync(image, settings, ct).ConfigureAwait(false);
            }
        }
    }
}
