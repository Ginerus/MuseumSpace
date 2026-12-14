using System.Threading.Channels;

namespace MuseumServer.Services
{
    // Очередь производной обработки видео. Один фоновый worker читает задачи
    // последовательно, чтобы несколько загрузок не запускали FFmpeg одновременно.
    public sealed class VideoProcessingQueue
    {
        private readonly Channel<string> _queue = Channel.CreateUnbounded<string>(
            new UnboundedChannelOptions
            {
                SingleReader = true,
                SingleWriter = false
            });

        public async ValueTask QueueAsync(string originalPath, CancellationToken cancellationToken = default)
        {
            var failedMarker = GetFailedMarkerPath(originalPath);
            if (File.Exists(failedMarker))
                File.Delete(failedMarker);

            // Маркер позволяет восстановить только реально поставленные в очередь
            // загрузки, не запуская массовую обработку старой медиатеки при старте.
            await File.WriteAllTextAsync(
                GetPendingMarkerPath(originalPath),
                string.Empty,
                cancellationToken);

            await _queue.Writer.WriteAsync(originalPath, cancellationToken);
        }

        public static string GetPendingMarkerPath(string originalPath)
        {
            return originalPath + ".processing-pending";
        }

        public static string GetFailedMarkerPath(string originalPath)
        {
            return originalPath + ".processing-failed";
        }

        public IAsyncEnumerable<string> ReadAllAsync(CancellationToken cancellationToken)
        {
            return _queue.Reader.ReadAllAsync(cancellationToken);
        }
    }
}