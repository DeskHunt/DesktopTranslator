using System;
using System.Threading;
using System.Threading.Tasks;

namespace DesktopTranslator
{
    public class TranslationResult
    {
        public bool Ok;
        public bool SameLanguage;
        public string Translation = "";
        public string DetectedLang = "";
        public string Error = "";
    }

    public interface ITranslationProvider
    {
        Task<TranslationResult> TranslateAsync(string text, string source, string target, int timeoutSec, int chunkSize,
            Action<int, int> progress, Action<string, string> log, CancellationToken ct);
    }

    public sealed class GoogleTranslationProvider : ITranslationProvider
    {
        public Task<TranslationResult> TranslateAsync(string text, string source, string target, int timeoutSec, int chunkSize,
            Action<int, int> progress, Action<string, string> log, CancellationToken ct)
        {
            return Task.Run(() => GoogleTranslator.Translate(text, source, target, timeoutSec, chunkSize, progress, log, ct), ct);
        }
    }

    public sealed class TranslatorService
    {
        private readonly ITranslationProvider _provider;

        public TranslatorService(ITranslationProvider provider)
        {
            _provider = provider ?? throw new ArgumentNullException(nameof(provider));
        }

        public Task<TranslationResult> TranslateAsync(string text, AppSettings settings, Action<int, int> progress,
            Action<string, string> log, CancellationToken ct)
        {
            if (settings == null) throw new ArgumentNullException(nameof(settings));
            return _provider.TranslateAsync(text, settings.SourceLanguage, settings.TargetLanguage,
                settings.TimeoutSec, settings.ChunkSize, progress, log, ct);
        }
    }
}
