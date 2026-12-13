using Microsoft.EntityFrameworkCore;
using MuseumServer.Data;

namespace MuseumServer.Services
{
    public sealed class VideoProcessingBackgroundService : BackgroundService
    {
        private readonly VideoProcessingQueue _queue;
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly IDbContextFactory<MuseumContext> _dbFactory;
        private readonly IWebHostEnvironment _environment;
        private readonly ILogger<VideoProcessingBackgroundService> _logger;

        public VideoProcessingBackgroundService(
            VideoProcessingQueue queue,
            IServiceScopeFactory scopeFactory,
            IDbContextFactory<MuseumContext> dbFactory,
            IWebHostEnvironment environment,
            ILogger<VideoProcessingBackgroundService> logger)
        {
            _queue = queue;
            _scopeFactory = scopeFactory;
            _dbFactory = dbFactory;
            _environment = environment;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            await QueueVideosMissingHlsAsync(stoppingToken);

            await foreach (var originalPath in _queue.ReadAllAsync(stoppingToken))
            {
                try
                {
                    await ProcessVideoAsync(originalPath, stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Ошибка фоновой обработки видео: {VideoPath}", originalPath);
                }
            }
        }

        // Если сервер перезапустился во время обработки, при следующем запуске
        // повторно ставим в очередь видео, для которого ещё нет master.m3u8.
        private async Task QueueVideosMissingHlsAsync(CancellationToken cancellationToken)
        {
            try
            {
                await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);

                var videoPaths = await db.MediaFiles
                    .AsNoTracking()
                    .Where(media => media.MediaType == "video")
                    .Select(media => media.FilePath)
                    .ToListAsync(cancellationToken);

                foreach (var relativePath in videoPaths)
                {
                    var originalPath = Path.Combine(
                        _environment.WebRootPath,
                        relativePath.Replace('/', Path.DirectorySeparatorChar));

                    if (!File.Exists(originalPath))
                        continue;

                    var hlsDirectory = GetHlsDirectory(originalPath);
                    var masterPlaylist = Path.Combine(hlsDirectory, "master.m3u8");

                    if (!File.Exists(masterPlaylist))
                        await _queue.QueueAsync(originalPath, cancellationToken);
                }

                _logger.LogInformation(
                    "Проверка незавершённой обработки видео завершена. Найдено файлов: {VideoCount}",
                    videoPaths.Count);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                // Ошибка восстановления очереди не должна останавливать запуск API.
                _logger.LogError(ex, "Не удалось восстановить очередь обработки видео");
            }
        }

        private async Task ProcessVideoAsync(string originalPath, CancellationToken cancellationToken)
        {
            if (!File.Exists(originalPath))
                return;

            using var scope = _scopeFactory.CreateScope();
            var processor = scope.ServiceProvider.GetRequiredService<VideoProcessor>();

            var fileName = Path.GetFileName(originalPath);
            var baseName = Path.GetFileNameWithoutExtension(fileName);

            var thumbnailPath = Path.Combine(
                _environment.WebRootPath,
                "media", "videos", "thumbnails",
                Path.ChangeExtension(fileName, ".jpg"));

            var optimizedPath = Path.Combine(
                _environment.WebRootPath,
                "media", "videos", "optimized",
                fileName);

            var hlsDirectory = GetHlsDirectory(originalPath);

            var previewPath = Path.Combine(
                _environment.WebRootPath,
                "media", "videos", "previews",
                baseName + "_preview.mp4");

            // Каждый этап изолирован: ошибка миниатюры не мешает подготовке HLS.
            await TryProcessAsync(
                "миниатюра",
                originalPath,
                () => processor.CreateThumbnailAsync(originalPath, thumbnailPath, 300));

            if (Path.GetExtension(fileName).Equals(".mp4", StringComparison.OrdinalIgnoreCase))
            {
                await TryProcessAsync(
                    "Fast Start",
                    originalPath,
                    async () => { await processor.CreateFastStartCopyAsync(originalPath, optimizedPath); });
            }

            if (cancellationToken.IsCancellationRequested)
                return;

            await TryProcessAsync(
                "HLS",
                originalPath,
                async () => { await processor.CreateHlsAsync(originalPath, hlsDirectory); });

            if (cancellationToken.IsCancellationRequested || !File.Exists(originalPath))
                return;

            await TryProcessAsync(
                "preview",
                originalPath,
                () => processor.CreatePreviewAsync(originalPath, previewPath, 320, 4));

            _logger.LogInformation("Фоновая обработка видео завершена: {VideoPath}", originalPath);
        }

        private async Task TryProcessAsync(string stage, string originalPath, Func<Task> action)
        {
            try
            {
                await action();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(
                    ex,
                    "Не удалось создать этап {Stage} для видео {VideoPath}",
                    stage,
                    originalPath);
            }
        }

        private string GetHlsDirectory(string originalPath)
        {
            return Path.Combine(
                _environment.WebRootPath,
                "media", "videos", "hls",
                Path.GetFileNameWithoutExtension(originalPath));
        }
    }
}