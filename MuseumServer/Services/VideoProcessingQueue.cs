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

        public ValueTask QueueAsync(string originalPath, CancellationToken cancellationToken = default)
        {
            return _queue.Writer.WriteAsync(originalPath, cancellationToken);
        }

        public IAsyncEnumerable<string> ReadAllAsync(CancellationToken cancellationToken)
        {
            return _queue.Reader.ReadAllAsync(cancellationToken);
        }
    }
}