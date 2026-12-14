using SkiaSharp;

namespace MuseumServer.Services
{
    public class ImageProcessor
    {
        public ImageProcessor(IWebHostEnvironment env)
        {
        }

        public async Task SaveAsThumbnailAsync(
            IFormFile file,
            string fullPath,
            int width,
            int height)
        {
            if (file == null || file.Length == 0)
                throw new ArgumentException("File is empty");

            Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);

            await using var input = file.OpenReadStream();
            using var source = SKBitmap.Decode(input);

            if (source == null || source.Width <= 0 || source.Height <= 0)
                throw new InvalidDataException("Unsupported or invalid image file.");

            var scale = Math.Min(
                (double)width / source.Width,
                (double)height / source.Height);

            var resizedWidth = Math.Max(1, (int)Math.Round(source.Width * scale));
            var resizedHeight = Math.Max(1, (int)Math.Round(source.Height * scale));

            using var resized = source.Resize(
                new SKImageInfo(resizedWidth, resizedHeight),
                SKFilterQuality.High);

            if (resized == null)
                throw new InvalidOperationException("Failed to resize image.");

            using var image = SKImage.FromBitmap(resized);

            var format = Path.GetExtension(fullPath).Equals(".png", StringComparison.OrdinalIgnoreCase)
                ? SKEncodedImageFormat.Png
                : SKEncodedImageFormat.Jpeg;

            using var encoded = image.Encode(format, 90);
            if (encoded == null)
                throw new InvalidOperationException("Failed to encode thumbnail.");

            await using var output = File.Create(fullPath);
            encoded.SaveTo(output);
            await output.FlushAsync();
        }
    }
}
