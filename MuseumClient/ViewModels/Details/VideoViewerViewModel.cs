using Microsoft.Win32;
using MuseumClient.Commands;
using MuseumClient.Models;
using MuseumClient.Services;
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace MuseumClient.ViewModels.Details
{
    /// <summary>
    /// Страница просмотра видео. Само воспроизведение происходит в веб-плеере
    /// (Assets/Player/player.html внутри WebView2), а здесь только данные о ролике,
    /// ссылка на поток, скачивание и открытие во внешнем проигрывателе.
    /// Связь с плеером — в WebView2VideoBehavior.
    /// </summary>
    public class VideoViewerViewModel : INotifyPropertyChanged, IDisposable
    {
        // Громкость помним до закрытия программы, чтобы не выставлять её заново в каждом видео.
        public static double LastVolume { get; set; } = 1.0;
        public static bool LastMuted { get; set; }

        private readonly ApiService _apiService;
        private readonly int _id;
        private readonly CancellationTokenSource _cts = new();
        private bool _disposed;

        // ---------- Данные о видео ----------

        private string _title = "";
        public string Title
        {
            get => _title;
            set { _title = value; OnPropertyChanged(nameof(Title)); }
        }

        private string _description = "";
        public string Description
        {
            get => _description;
            set { _description = value; OnPropertyChanged(nameof(Description)); }
        }

        private string _departmentName = "";
        public string DepartmentName
        {
            get => _departmentName;
            set { _departmentName = value; OnPropertyChanged(nameof(DepartmentName)); }
        }

        // ---------- Поток и обложка (передаются плееру) ----------

        private string _streamUrl = "";
        public string StreamUrl
        {
            get => _streamUrl;
            private set { _streamUrl = value; OnPropertyChanged(nameof(StreamUrl)); }
        }

        private string _posterUrl = "";
        public string PosterUrl
        {
            get => _posterUrl;
            private set { _posterUrl = value; OnPropertyChanged(nameof(PosterUrl)); }
        }

        private string _hlsUrl = "";
        public string HlsUrl
        {
            get => _hlsUrl;
            private set { _hlsUrl = value; OnPropertyChanged(nameof(HlsUrl)); }
        }

        public string HlsToken { get; private set; } = "";

        // ---------- Состояние страницы ----------

        private bool _isCinemaMode;

        /// <summary>
        /// Полноэкранный режим: прячутся заголовок, описание и боковое меню,
        /// плеер занимает всё окно. Включается самим плеером (кнопка, F, двойной клик).
        /// </summary>
        public bool IsCinemaMode
        {
            get => _isCinemaMode;
            set
            {
                if (_isCinemaMode == value)
                    return;

                _isCinemaMode = value;
                OnPropertyChanged(nameof(IsCinemaMode));
            }
        }

        private string _playerError = "";

        /// <summary>Текст, если плеер вообще не удалось запустить (нет WebView2, сервер недоступен).</summary>
        public string PlayerError
        {
            get => _playerError;
            private set
            {
                _playerError = value;
                OnPropertyChanged(nameof(PlayerError));
                OnPropertyChanged(nameof(HasPlayerError));
            }
        }

        public bool HasPlayerError => !string.IsNullOrEmpty(_playerError);

        public void ReportPlayerFailure(string message) => PlayerError = message;

        // ---------- Скачивание и внешний плеер ----------

        private bool _isDownloading;
        public bool IsDownloading
        {
            get => _isDownloading;
            private set
            {
                _isDownloading = value;
                OnPropertyChanged(nameof(IsDownloading));
                DownloadCommand.RaiseCanExecuteChanged();
                OpenExternalCommand.RaiseCanExecuteChanged();
            }
        }

        private string _downloadText = "Скачать";
        public string DownloadText
        {
            get => _downloadText;
            private set { _downloadText = value; OnPropertyChanged(nameof(DownloadText)); }
        }

        public RelayCommand DownloadCommand { get; }
        public RelayCommand OpenExternalCommand { get; }

        public VideoViewerViewModel(int id)
        {
            _id = id;

            var config = new ConfigService().Server;
            _apiService = new ApiService(config, AuthService.Instance());

            DownloadCommand = new RelayCommand(
                async _ => await DownloadAsync(),
                _ => !IsDownloading);

            OpenExternalCommand = new RelayCommand(
                async _ => await OpenExternalAsync(),
                _ => !IsDownloading);

            _ = LoadAsync();
        }

        private async Task LoadAsync()
        {
            try
            {
                var response = await _apiService
                    .GetAsync<MediaFileSingleResponse>($"MediaFile/{_id}");

                if (_disposed)
                    return;

                if (response?.Data != null)
                {
                    Title = response.Data.Title;
                    Description = response.Data.Description;
                    DepartmentName = response.Data.Department?.Name ?? "";
                }

                var auth = AuthService.Instance();
                var token = Uri.EscapeDataString(auth.CurrentToken ?? "");
                var baseUrl = $"{auth.BaseUrl}/api/MediaFile/stream/{_id}";

                // Ссылка на поток отдаётся последней: к этому моменту заголовок уже известен,
                // и плеер получает всё одним сообщением.
                PosterUrl = $"{baseUrl}?size=thumb&token={token}";
                HlsToken = auth.CurrentToken ?? "";
                HlsUrl = $"{auth.BaseUrl}/api/MediaFile/hls/{_id}/master.m3u8";
                StreamUrl = $"{baseUrl}?size=video&token={token}";
            }
            catch (Exception ex)
            {
                if (!_disposed)
                    PlayerError = $"Не удалось получить данные о видео: {ex.Message}";
            }
        }

        // ---------- Скачивание ----------

        private async Task DownloadAsync()
        {
            if (IsDownloading)
                return;

            string? path = null;

            try
            {
                IsDownloading = true;
                DownloadText = "Подготовка…";

                using var response = await _apiService
                    .GetStreamResponseAsync($"MediaFile/stream/{_id}?size=video", _cts.Token);

                response.EnsureSuccessStatusCode();

                // Расширение берём из ответа сервера: видео бывает mp4, mov и avi,
                // а не только mp4, как считалось раньше.
                var extension = ExtensionFor(response.Content.Headers.ContentType?.MediaType);

                var dialog = new SaveFileDialog
                {
                    FileName = SafeFileName(Title) + extension,
                    DefaultExt = extension,
                    Filter = $"Видео (*{extension})|*{extension}|Все файлы (*.*)|*.*"
                };

                if (dialog.ShowDialog() != true)
                    return;

                path = dialog.FileName;
                await CopyToFileAsync(response, path, "Скачивание");
                path = null; // успех — файл оставляем

                InfoService.Show("Видео сохранено.");
            }
            catch (OperationCanceledException)
            {
                // страницу закрыли — тихо выходим
            }
            catch (Exception ex)
            {
                InfoService.Show($"Не удалось скачать видео:\n{ex.Message}");
            }
            finally
            {
                TryDelete(path); // недокачанный файл не оставляем
                DownloadText = "Скачать";
                IsDownloading = false;
            }
        }

        /// <summary>
        /// Скачивает видео во временную папку и открывает программой по умолчанию.
        /// Нужно для форматов, которые встроенный плеер не воспроизводит (например AVI).
        /// </summary>
        private async Task OpenExternalAsync()
        {
            if (IsDownloading)
                return;

            string? path = null;

            try
            {
                IsDownloading = true;
                DownloadText = "Подготовка…";

                using var response = await _apiService
                    .GetStreamResponseAsync($"MediaFile/stream/{_id}?size=video", _cts.Token);

                response.EnsureSuccessStatusCode();

                var extension = ExtensionFor(response.Content.Headers.ContentType?.MediaType);

                var folder = Path.Combine(Path.GetTempPath(), "MuseumSpace", "video");
                Directory.CreateDirectory(folder);
                CleanOldFiles(folder);

                // Уникальное имя: прошлая копия может быть ещё открыта во внешнем плеере и заблокирована.
                path = Path.Combine(folder, $"video-{_id}-{DateTime.Now:HHmmss}{extension}");
                await CopyToFileAsync(response, path, "Загрузка");

                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
                path = null; // файл открыт — не удаляем
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                InfoService.Show($"Не удалось открыть видео:\n{ex.Message}");
            }
            finally
            {
                TryDelete(path);
                DownloadText = "Скачать";
                IsDownloading = false;
            }
        }

        /// <summary>Пишет ответ на диск потоком, без загрузки всего файла в память.</summary>
        private async Task CopyToFileAsync(HttpResponseMessage response, string path, string verb)
        {
            var total = response.Content.Headers.ContentLength ?? 0;

            await using var source = await response.Content.ReadAsStreamAsync(_cts.Token);
            await using var target = new FileStream(
                path, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);

            var buffer = new byte[81920];
            long done = 0;
            var lastPercent = -1;
            int read;

            while ((read = await source.ReadAsync(buffer, _cts.Token)) > 0)
            {
                await target.WriteAsync(buffer.AsMemory(0, read), _cts.Token);
                done += read;

                if (total > 0)
                {
                    var percent = (int)(done * 100 / total);
                    if (percent != lastPercent)
                    {
                        lastPercent = percent;
                        DownloadText = $"{verb} {percent}%";
                    }
                }
            }
        }

        private static string ExtensionFor(string? mediaType) =>
            mediaType?.ToLowerInvariant() switch
            {
                "video/quicktime" => ".mov",
                "video/x-msvideo" => ".avi",
                "video/webm" => ".webm",
                _ => ".mp4"
            };

        private static string SafeFileName(string name)
        {
            var invalid = Path.GetInvalidFileNameChars();
            var clean = new string((name ?? "").Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim();
            return clean.Length == 0 ? "video" : clean;
        }

        private static void CleanOldFiles(string folder)
        {
            try
            {
                foreach (var file in Directory.GetFiles(folder))
                {
                    if (File.GetLastWriteTimeUtc(file) < DateTime.UtcNow.AddDays(-1))
                        File.Delete(file);
                }
            }
            catch
            {
                // чистка не критична (файл может быть открыт во внешнем плеере)
            }
        }

        private static void TryDelete(string? path)
        {
            if (string.IsNullOrEmpty(path))
                return;

            try
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
            catch
            {
            }
        }

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;

            try
            {
                _cts.Cancel();
                _cts.Dispose();
            }
            catch
            {
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        private void OnPropertyChanged(string name)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }
}
