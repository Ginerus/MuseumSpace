using System.IO;
using System.Net;
using System.Net.Http;

namespace MuseumClient.Services
{
    // Передаёт файл непосредственно из FileStream, не загружая его целиком в память.
    public sealed class ProgressableStreamContent : HttpContent
    {
        private readonly Stream _source;
        private readonly long _length;
        private readonly IProgress<double>? _progress;
        private readonly int _bufferSize;

        public ProgressableStreamContent(
            Stream source,
            long length,
            IProgress<double>? progress = null,
            int bufferSize = 81920)
        {
            _source = source;
            _length = length;
            _progress = progress;
            _bufferSize = bufferSize;
        }

        protected override async Task SerializeToStreamAsync(
            Stream destination,
            TransportContext? context)
        {
            var buffer = new byte[_bufferSize];
            long uploaded = 0;
            int bytesRead;

            while ((bytesRead = await _source.ReadAsync(buffer, 0, buffer.Length)) > 0)
            {
                await destination.WriteAsync(buffer, 0, bytesRead);
                uploaded += bytesRead;

                if (_length > 0)
                    _progress?.Report((double)uploaded / _length * 100);
            }
        }

        protected override bool TryComputeLength(out long length)
        {
            length = _length;
            return true;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                _source.Dispose();

            base.Dispose(disposing);
        }
    }
}
