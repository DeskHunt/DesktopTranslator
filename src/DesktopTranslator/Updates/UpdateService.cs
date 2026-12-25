using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace DesktopTranslator
{
    public sealed class UpdateInfo
    {
        public bool Checked;
        public bool HasUpdate;
        public Version CurrentVersion;
        public Version LatestVersion;
        public string TagName = "";
        public string Title = "";
        public string ReleaseNotes = "";
        public string ReleaseUrl = "";
        public string AssetUrl = "";
        public string AssetName = "";
        public long AssetSize;
        public string AssetSha256 = "";
        public string ChecksumsUrl = "";
        public string Error = "";
    }

    public sealed class UpdateService
    {
        // HttpClient создаётся только при первой сетевой операции: запуск в трее и окно настроек
        // не загружают сетевой стек.
        private static readonly Lazy<HttpClient> HttpLazy =
            new Lazy<HttpClient>(CreateHttpClient, LazyThreadSafetyMode.ExecutionAndPublication);
        private static HttpClient Http { get { return HttpLazy.Value; } }
        public const string DefaultRepository = "DeskHunt/DesktopTranslator";

        private readonly string _repository;
        private readonly string _assetName;
        private readonly string _checksumsAssetName;
        private readonly string _currentVersionText;

        public UpdateService()
        {
            _repository = ConfiguredRepository;
            _assetName = ReadMetadata("UpdateAssetName", "DesktopTranslator.exe");
            _checksumsAssetName = ReadMetadata("UpdateChecksumsAssetName", "SHA256SUMS.txt");
            _currentVersionText = ReadMetadata("UpdateCurrentVersion", "");
        }

        public static string ConfiguredRepository
        {
            get { return ReadMetadata("UpdateRepository", DefaultRepository).Trim('/'); }
        }

        public string Repository { get { return _repository; } }

        private static HttpClient CreateHttpClient()
        {
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            }
            catch { }
            var client = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("DesktopTranslator/2.2 (DeskHunt)");
            client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            return client;
        }

        private static string ReadMetadata(string key, string fallback)
        {
            try
            {
                var attrs = Assembly.GetExecutingAssembly().GetCustomAttributes(typeof(AssemblyMetadataAttribute), false)
                    .OfType<AssemblyMetadataAttribute>();
                foreach (var a in attrs)
                    if (a.Key == key && !string.IsNullOrEmpty(a.Value)) return a.Value;
            }
            catch { }
            return fallback;
        }

        public static Version ParseVersion(string tag)
        {
            if (string.IsNullOrWhiteSpace(tag)) return null;
            string s = tag.Trim();
            if (s.StartsWith("v", StringComparison.OrdinalIgnoreCase)) s = s.Substring(1);
            var m = System.Text.RegularExpressions.Regex.Match(s, @"^\d+(\.\d+){0,3}");
            if (!m.Success) return null;
            string[] parts = m.Value.Split('.');
            int major = 0, minor = 0, build = 0, rev = 0;
            int.TryParse(parts[0], out major);
            if (parts.Length > 1) int.TryParse(parts[1], out minor);
            if (parts.Length > 2) int.TryParse(parts[2], out build);
            if (parts.Length > 3) int.TryParse(parts[3], out rev);
            return new Version(major, minor, build, rev);
        }

        public static string FindChecksum(string sumsText, string assetName)
        {
            if (string.IsNullOrEmpty(sumsText) || string.IsNullOrEmpty(assetName)) return "";
            foreach (string raw in sumsText.Split(new[] { "\r\n", "\n", "\r" }, StringSplitOptions.RemoveEmptyEntries))
            {
                string line = raw.Trim();
                if (line.StartsWith("#")) continue;
                int idx = line.IndexOf(assetName, StringComparison.OrdinalIgnoreCase);
                if (idx < 0) continue;
                string prefix = line.Substring(0, idx).Trim();
                string[] tokens = prefix.Split(new[] { ' ', '\t', '*' }, StringSplitOptions.RemoveEmptyEntries);
                string hash = tokens.Length > 0 ? tokens[0] : "";
                if (hash.Length == 64 && hash.All(Uri.IsHexDigit)) return hash.ToLowerInvariant();
            }
            return "";
        }

        private static Version GetCurrentVersion()
        {
            return Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 0, 0, 0);
        }

        public async Task<UpdateInfo> CheckAsync(CancellationToken ct)
        {
            var info = new UpdateInfo { CurrentVersion = GetCurrentVersion() };
            if (string.IsNullOrWhiteSpace(_repository))
            {
                info.Error = "Источник обновлений не настроен в конфигурации сборки.";
                return info;
            }
            try
            {
                string url = "https://api.github.com/repos/" + _repository + "/releases/latest";
                using (var resp = await Http.GetAsync(url, ct).ConfigureAwait(false))
                {
                    if (resp.StatusCode == HttpStatusCode.NotFound)
                    {
                        info.Error = "Опубликованных релизов пока нет.";
                        return info;
                    }
                    resp.EnsureSuccessStatusCode();
                    string body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                    using (JsonDocument doc = JsonDocument.Parse(body))
                    {
                        JsonElement root = doc.RootElement;
                        if (root.ValueKind != JsonValueKind.Object) { info.Error = "Некорректный ответ GitHub Releases."; return info; }

                        info.TagName = GetString(root, "tag_name");
                        info.Title = GetString(root, "name");
                        info.ReleaseNotes = GetString(root, "body");
                        info.ReleaseUrl = GetString(root, "html_url");
                        info.LatestVersion = ParseVersion(info.TagName);
                        if (info.LatestVersion == null) { info.Error = "Не удалось определить версию последнего релиза."; return info; }
                        info.HasUpdate = info.LatestVersion > info.CurrentVersion;

                        JsonElement assets;
                        if (root.TryGetProperty("assets", out assets) && assets.ValueKind == JsonValueKind.Array)
                        {
                            foreach (JsonElement asset in assets.EnumerateArray())
                            {
                                if (asset.ValueKind != JsonValueKind.Object) continue;
                                string name = GetString(asset, "name");
                                string dl = GetString(asset, "browser_download_url");
                                if (name.Equals(_assetName, StringComparison.OrdinalIgnoreCase))
                                {
                                    info.AssetUrl = dl;
                                    info.AssetName = name;
                                    info.AssetSize = GetLong(asset, "size");
                                    string digest = GetString(asset, "digest");
                                    if (digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
                                        info.AssetSha256 = digest.Substring(7).Trim().ToLowerInvariant();
                                }
                                else if (name.Equals(_checksumsAssetName, StringComparison.OrdinalIgnoreCase))
                                {
                                    info.ChecksumsUrl = dl;
                                }
                            }
                        }
                        info.Checked = true;
                    }
                }
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                info.Error = "Не удалось проверить обновления: " + ex.Message;
            }
            return info;
        }

        private static string GetString(JsonElement parent, string name)
        {
            JsonElement v;
            if (parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out v) && v.ValueKind != JsonValueKind.Null)
                return v.ValueKind == JsonValueKind.String ? (v.GetString() ?? "") : v.ToString();
            return "";
        }

        private static long GetLong(JsonElement parent, string name)
        {
            JsonElement v;
            if (parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out v))
            {
                long l;
                if (v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out l)) return l;
            }
            return 0;
        }

        public static string GetUpdateDirectory()
        {
            return AppPaths.UpdatesDir;
        }

        public async Task<string> DownloadAndVerifyAsync(UpdateInfo info, IProgress<int> progress, CancellationToken ct)
        {
            if (info == null || string.IsNullOrEmpty(info.AssetUrl)) throw new InvalidOperationException("В релизе нет файла программы для загрузки.");
            string safeName = string.Concat((info.AssetName ?? _assetName).Where(c => !Path.GetInvalidFileNameChars().Contains(c)));
            if (safeName.Length == 0) safeName = "DesktopTranslator.exe";
            string dir = GetUpdateDirectory();
            Directory.CreateDirectory(dir);
            string finalPath = Path.Combine(dir, safeName);
            string tmpPath = finalPath + ".download";

            string expectedHash = "";
            if (!string.IsNullOrEmpty(info.ChecksumsUrl))
            {
                string sums = await Http.GetStringAsync(info.ChecksumsUrl).ConfigureAwait(false);
                expectedHash = FindChecksum(sums, info.AssetName);
            }
            if (expectedHash.Length != 64 && !string.IsNullOrEmpty(info.AssetSha256)) expectedHash = info.AssetSha256;
            if (expectedHash.Length != 64) throw new InvalidDataException("В релизе нет контрольной суммы SHA-256 для файла программы. Загрузка отменена.");

            try
            {
                using (var resp = await Http.GetAsync(info.AssetUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
                {
                    resp.EnsureSuccessStatusCode();
                    long total = resp.Content.Headers.ContentLength ?? info.AssetSize;
                    using (var input = await resp.Content.ReadAsStreamAsync().ConfigureAwait(false))
                    using (var output = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.None))
                    using (var sha = SHA256.Create())
                    {
                        byte[] buffer = new byte[81920];
                        long readTotal = 0;
                        int lastPercent = -1;
                        while (true)
                        {
                            int n = await input.ReadAsync(buffer, 0, buffer.Length, ct).ConfigureAwait(false);
                            if (n <= 0) break;
                            await output.WriteAsync(buffer, 0, n, ct).ConfigureAwait(false);
                            sha.TransformBlock(buffer, 0, n, null, 0);
                            readTotal += n;
                            if (total > 0 && progress != null)
                            {
                                int percent = (int)Math.Min(100, readTotal * 100 / total);
                                if (percent != lastPercent) { lastPercent = percent; progress.Report(percent); }
                            }
                        }
                        sha.TransformFinalBlock(new byte[0], 0, 0);
                        string actual = BitConverter.ToString(sha.Hash).Replace("-", "").ToLowerInvariant();
                        if (!actual.Equals(expectedHash, StringComparison.OrdinalIgnoreCase))
                            throw new InvalidDataException("Контрольная сумма загруженного файла программы не совпадает с SHA-256 из релиза. Файл удалён.");
                    }
                }
                if (File.Exists(finalPath)) File.Delete(finalPath);
                File.Move(tmpPath, finalPath);
                if (progress != null) progress.Report(100);
                return finalPath;
            }
            catch
            {
                try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch { }
                throw;
            }
        }
    }
}
