using MuseumUpdate;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace MuseumClient.Services
{
    /// <summary>Что нашли на GitHub: новая версия и всё нужное для её загрузки.</summary>
    public sealed record UpdateInfo(
        Version Version,
        string Tag,
        string Notes,
        UpdateManifest Manifest,
        string ArchiveUrl,
        long ArchiveSize);

    /// <summary>Загрузка не прошла проверку целостности — ничего не установлено.</summary>
    public sealed class UpdateVerificationException : Exception
    {
        public UpdateVerificationException(string message) : base(message) { }
    }

    /// <summary>
    /// Проверка и загрузка обновлений из GitHub Releases.
    /// Версия берётся из последнего релиза, целостность — из manifest.json (SHA256).
    /// </summary>
    public sealed class UpdateService
    {
        private const string Owner = "Ginerus";
        private const string Repo = "MuseumSpace";

        // Релизы клиента помечены тегами client-v1.0.1, релизы сервера — server-v1.0.0.
        private const string ClientTagPrefix = "client-v";
        private const string UpdaterFileName = "MuseumUpdater.exe";

        private const long MaxManifestBytes = 5 * 1024 * 1024;
        private const long MaxUnpackedBytes = 2L * 1024 * 1024 * 1024;

        // Обычная проверка сертификатов. Отключённая проверка из ApiService
        // относится только к вашему серверу и сюда не переносится.
        private static readonly HttpClient Http = CreateClient();

        private static HttpClient CreateClient()
        {
            var client = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
            client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("MuseumSpace-Updater", "1.0"));
            client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
            client.DefaultRequestHeaders.Add("X-GitHub-Api-Version", "2022-11-28");
            return client;
        }

        private static string WorkRoot =>
            Path.Combine(Path.GetTempPath(), "MuseumSpaceUpdate");

        public static Version CurrentVersion =>
            Normalize(Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 0, 0, 0));

        /// <summary>
        /// Ищет более новую версию. Возвращает null, если обновлений нет
        /// (или релизов ещё нет). Сетевые ошибки пробрасываются наружу.
        /// </summary>
        public async Task<UpdateInfo?> CheckAsync(CancellationToken ct = default)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(20));

            var runtimeId = CurrentRuntimeId;
            if (runtimeId == null)
                return null; // другая архитектура процессора: обновления для неё не выпускаются

            using var response = await Http.GetAsync(
                $"https://api.github.com/repos/{Owner}/{Repo}/releases?per_page=30", timeout.Token);

            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                return null; // релизов нет

            if (response.StatusCode is System.Net.HttpStatusCode.Forbidden or System.Net.HttpStatusCode.TooManyRequests)
                throw new InvalidOperationException(
                    "GitHub временно ограничил число запросов. Попробуйте позже.");

            response.EnsureSuccessStatusCode();

            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(timeout.Token));

            // В репозитории лежат и релизы сервера (server-v...), и клиента (client-v...),
            // поэтому берём не "latest", а самый новый релиз клиента.
            JsonElement? best = null;
            var latest = new Version(0, 0, 0, 0);
            var tag = "";

            foreach (var release in doc.RootElement.EnumerateArray())
            {
                if (release.TryGetProperty("draft", out var draft) && draft.GetBoolean())
                    continue;
                if (release.TryGetProperty("prerelease", out var pre) && pre.GetBoolean())
                    continue;

                var releaseTag = release.GetProperty("tag_name").GetString() ?? "";
                if (!TryParseClientTag(releaseTag, out var version))
                    continue;

                if (best == null || version > latest)
                {
                    best = release;
                    latest = version;
                    tag = releaseTag;
                }
            }

            if (best == null || latest <= CurrentVersion)
                return null;

            var root = best.Value;

            var notes = root.TryGetProperty("body", out var body) ? body.GetString() ?? "" : "";

            var assets = root.GetProperty("assets").EnumerateArray()
                .Select(a => new
                {
                    Name = a.GetProperty("name").GetString() ?? "",
                    Url = a.GetProperty("browser_download_url").GetString() ?? "",
                    Size = a.GetProperty("size").GetInt64()
                })
                .ToList();

            // Для каждой разрядности свой манифест и свой архив: manifest-win-x64.json, manifest-win-x86.json.
            var manifestName = $"manifest-{runtimeId}.json";
            var manifestAsset = assets.FirstOrDefault(a => a.Name == manifestName)
                ?? throw new InvalidDataException($"В релизе нет {manifestName}.");

            EnsureGitHubUrl(manifestAsset.Url);
            if (manifestAsset.Size > MaxManifestBytes)
                throw new InvalidDataException($"{manifestName} слишком большой.");

            var manifestJson = await Http.GetStringAsync(manifestAsset.Url, timeout.Token);
            var manifest = UpdateManifest.Parse(manifestJson);

            // Версия в манифесте должна совпадать с тегом, иначе в релиз
            // могли выложить файлы от другой версии.
            if (!TryParseVersion(manifest.Version, out var manifestVersion) || manifestVersion != latest)
                throw new InvalidDataException($"Версия в {manifestName} не совпадает с версией релиза.");

            var archive = assets.FirstOrDefault(a => a.Name == manifest.Archive.Name)
                ?? throw new InvalidDataException($"В релизе нет архива {manifest.Archive.Name}.");

            EnsureGitHubUrl(archive.Url);

            return new UpdateInfo(latest, tag, notes, manifest, archive.Url, archive.Size);
        }

        /// <summary>
        /// Скачивает архив, сверяет SHA256 архива и каждого файла внутри.
        /// Возвращает папку, готовую для установки. При любой проблеме
        /// бросает исключение, а скачанное удаляет.
        /// </summary>
        public async Task<string> DownloadAndVerifyAsync(
            UpdateInfo update,
            IProgress<(string Stage, double Percent)>? progress = null,
            CancellationToken ct = default)
        {
            var stagingDir = Path.Combine(WorkRoot, update.Version.ToString());
            var zipPath = Path.Combine(stagingDir, update.Manifest.Archive.Name);
            var packageDir = Path.Combine(stagingDir, "package");

            try
            {
                if (Directory.Exists(stagingDir))
                    Directory.Delete(stagingDir, recursive: true);
                Directory.CreateDirectory(packageDir);

                // 1. Загрузка
                using (var response = await Http.GetAsync(update.ArchiveUrl, HttpCompletionOption.ResponseHeadersRead, ct))
                {
                    response.EnsureSuccessStatusCode();

                    var total = response.Content.Headers.ContentLength ?? update.ArchiveSize;
                    await using var source = await response.Content.ReadAsStreamAsync(ct);
                    await using var target = new FileStream(zipPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);

                    var buffer = new byte[81920];
                    long done = 0;
                    int read;
                    while ((read = await source.ReadAsync(buffer, ct)) > 0)
                    {
                        await target.WriteAsync(buffer.AsMemory(0, read), ct);
                        done += read;
                        if (total > 0)
                            progress?.Report(("Загрузка", done * 100.0 / total));
                    }
                }

                // 2. Хэш архива
                progress?.Report(("Проверка целостности", 100));

                var archiveHash = await Task.Run(() => UpdateHash.Sha256OfFile(zipPath), ct);
                if (!UpdateHash.Same(archiveHash, update.Manifest.Archive.Sha256))
                    throw new UpdateVerificationException(
                        "Хэш скачанного архива не совпал с указанным в релизе. Файл повреждён или подменён.");

                // 3. Распаковка (только в нашу временную папку)
                await Task.Run(() => ExtractSafely(zipPath, packageDir, update.Manifest), ct);

                // 4. Хэш каждого файла
                var problems = await Task.Run(() => UpdateHash.VerifyDirectory(packageDir, update.Manifest), ct);
                if (problems.Count > 0)
                    throw new UpdateVerificationException(
                        "Проверка файлов обновления не пройдена:\n" +
                        string.Join("\n", problems.Take(5)) +
                        (problems.Count > 5 ? $"\n…и ещё {problems.Count - 5}" : ""));

                File.WriteAllText(Path.Combine(stagingDir, "manifest.json"), update.Manifest.ToJson());

                return stagingDir;
            }
            catch
            {
                TryDeleteDirectory(stagingDir);
                throw;
            }
        }

        /// <summary>
        /// Запускает апдейтер и возвращает true, если после этого нужно закрыть программу.
        /// false — пользователь отказался от запроса прав администратора.
        /// </summary>
        public bool LaunchUpdater(string stagingDir)
        {
            var bundledUpdater = Path.Combine(AppContext.BaseDirectory, UpdaterFileName);
            if (!File.Exists(bundledUpdater))
                throw new FileNotFoundException(
                    $"Не найден {UpdaterFileName} рядом с программой. Установите последнюю версию вручную.");

            var exePath = Environment.ProcessPath
                ?? throw new InvalidOperationException("Не удалось определить путь к программе.");

            // Апдейтер запускаем из временной копии, чтобы он не блокировал
            // собственный файл и мог заменить всё в папке программы.
            var updaterDir = Path.Combine(WorkRoot, "updater");
            Directory.CreateDirectory(updaterDir);
            var updaterPath = Path.Combine(updaterDir, UpdaterFileName);
            File.Copy(bundledUpdater, updaterPath, overwrite: true);

            var appDir = AppContext.BaseDirectory.TrimEnd('\\', '/');

            // Завершающий "\" перед кавычкой съел бы кавычку, поэтому путь обрезан выше.
            var arguments =
                $"--pid {Environment.ProcessId} " +
                $"--source \"{stagingDir.TrimEnd('\\', '/')}\" " +
                $"--target \"{appDir}\" " +
                $"--exe \"{exePath}\"";

            var psi = new ProcessStartInfo
            {
                FileName = updaterPath,
                Arguments = arguments,
                UseShellExecute = true
            };

            // Программа в Program Files и т.п. — понадобятся права администратора.
            if (!CanWriteTo(appDir))
                psi.Verb = "runas";

            try
            {
                Process.Start(psi);
                return true;
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
            {
                return false; // отказ в UAC
            }
        }

        // ---------- вспомогательное ----------

        private static void ExtractSafely(string zipPath, string destination, UpdateManifest manifest)
        {
            var allowed = new HashSet<string>(
                manifest.Files.Keys.Select(k => k.Replace('\\', '/')),
                StringComparer.OrdinalIgnoreCase);

            long totalSize = 0;

            using var zip = ZipFile.OpenRead(zipPath);
            foreach (var entry in zip.Entries)
            {
                var name = entry.FullName.Replace('\\', '/');

                if (name.EndsWith('/'))
                    continue; // папка

                // В архиве не должно быть ничего, чего нет в манифесте.
                if (!allowed.Contains(name))
                    throw new UpdateVerificationException($"В архиве лишний файл: {name}");

                totalSize += entry.Length;
                if (totalSize > MaxUnpackedBytes)
                    throw new UpdateVerificationException("Архив слишком большой после распаковки.");

                var targetPath = UpdateHash.SafeCombine(destination, name);
                Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
                entry.ExtractToFile(targetPath, overwrite: true);
            }
        }

        private static bool CanWriteTo(string dir)
        {
            try
            {
                var probe = Path.Combine(dir, $".write-test-{Guid.NewGuid():N}");
                using (File.Create(probe)) { }
                File.Delete(probe);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static void EnsureGitHubUrl(string url)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
                uri.Scheme != Uri.UriSchemeHttps ||
                !uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("Недопустимая ссылка на файл обновления.");
            }
        }

        /// <summary>Разрядность запущенной программы: win-x64 или win-x86 (иначе null).</summary>
        private static string? CurrentRuntimeId =>
            RuntimeInformation.ProcessArchitecture switch
            {
                Architecture.X64 => "win-x64",
                Architecture.X86 => "win-x86",
                _ => null
            };

        /// <summary>"client-v1.0.1" → 1.0.1.0. Теги сервера и прочие не подходят.</summary>
        private static bool TryParseClientTag(string tag, out Version version)
        {
            version = new Version(0, 0, 0, 0);

            if (!tag.StartsWith(ClientTagPrefix, StringComparison.OrdinalIgnoreCase))
                return false;

            return TryParseVersion(tag.Substring(ClientTagPrefix.Length), out version);
        }

        private static bool TryParseVersion(string text, out Version version)
        {
            version = new Version(0, 0, 0, 0);

            var trimmed = text.Trim().TrimStart('v', 'V');
            if (!Version.TryParse(trimmed, out var parsed))
                return false;

            version = Normalize(parsed);
            return true;
        }

        // Version(1,0,1) меньше Version(1,0,1,0) — приводим к 4 числам.
        private static Version Normalize(Version v) =>
            new(v.Major, v.Minor, Math.Max(v.Build, 0), Math.Max(v.Revision, 0));

        private static void TryDeleteDirectory(string dir)
        {
            try
            {
                if (Directory.Exists(dir))
                    Directory.Delete(dir, recursive: true);
            }
            catch
            {
                // не критично
            }
        }
    }
}
