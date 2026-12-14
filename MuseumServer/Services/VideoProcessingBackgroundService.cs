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
        // восстанавливаем только задачи, отмеченные специальным маркером.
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

                var queuedCount = 0;

                foreach (var relativePath in videoPaths)
                {
                    var originalPath = Path.Combine(
                        _environment.WebRootPath,
                        relativePath.Replace('/', Path.DirectorySeparatorChar));

                    if (!File.Exists(originalPath))
                        continue;

                    var pendingMarker = VideoProcessingQueue.GetPendingMarkerPath(originalPath);

                    // Старые ролики без HLS не ставим на массовую перекодировку.
                    // Повторно запускаем только те задачи, которые были прерваны.
                    if (File.Exists(pendingMarker) &&
                        !File.Exists(VideoProcessingQueue.GetFailedMarkerPath(originalPath)))
                    {
                        await _queue.QueueAsync(originalPath, cancellationToken);
                        queuedCount++;
                    }
                }

                _logger.LogInformation(
                    "Проверка незавершённой обработки видео завершена. Восстановлено задач: {QueuedCount}",
                    queuedCount);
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
            {
                TryDeletePendingMarker(originalPath);
                return;
            }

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

            var hlsReady = false;

            // Повторяем неудачную подготовку HLS несколько раз, не оставляя
            // видео в вечном состоянии «обрабатывается».
            for (var attempt = 1; attempt <= 3 && !hlsReady; attempt++)
            {
                try
                {
                    hlsReady = await processor.CreateHlsAsync(originalPath, hlsDirectory);
                    if (!hlsReady)
                    {
                        _logger.LogWarning(
                            "HLS не подготовлен для видео {VideoPath}. Попытка {Attempt}/3.",
                            originalPath,
                            attempt);
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(
                        ex,
                        "Ошибка подготовки HLS для видео {VideoPath}. Попытка {Attempt}/3.",
                        originalPath,
                        attempt);
                }

                if (!hlsReady && attempt < 3 && !cancellationToken.IsCancellationRequested)
                    await Task.Delay(TimeSpan.FromSeconds(10 * attempt), cancellationToken);
            }

            // При окончательной ошибке сохраняем отдельный маркер, чтобы клиент
            // перестал считать ролик обрабатываемым даже если pending-маркер занят.
            if (hlsReady)
            {
                _logger.LogInformation("HLS успешно подготовлен: {VideoPath}", originalPath);
                TryDeleteFailedMarker(originalPath);
            }
            else
            {
                _logger.LogError("Не удалось подготовить HLS после трёх попыток. Для воспроизведения останется доступен исходный файл: {VideoPath}", originalPath);

                try
                {
                    await File.WriteAllTextAsync(
                        VideoProcessingQueue.GetFailedMarkerPath(originalPath),
                        "HLS processing failed",
                        cancellationToken);
                }
                catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
                {
                    _logger.LogWarning(ex, "Не удалось записать маркер ошибки обработки видео: {VideoPath}", originalPath);
                }
            }

            if (!cancellationToken.IsCancellationRequested)
                TryDeletePendingMarker(originalPath);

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

        private void TryDeletePendingMarker(string originalPath)
        {
            try
            {
                var marker = VideoProcessingQueue.GetPendingMarkerPath(originalPath);
                if (File.Exists(marker))
                    File.Delete(marker);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Не удалось удалить маркер обработки видео: {VideoPath}", originalPath);
            }
        }

        private void TryDeleteFailedMarker(string originalPath)
        {
            try
            {
                var marker = VideoProcessingQueue.GetFailedMarkerPath(originalPath);
                if (File.Exists(marker))
                    File.Delete(marker);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Не удалось удалить маркер ошибки обработки видео: {VideoPath}", originalPath);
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