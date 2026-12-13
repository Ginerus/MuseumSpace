using System.Diagnostics;
using System.Runtime.InteropServices;

namespace MuseumServer.Services
{
    public class VideoProcessor
    {
        private readonly string _rootPath;

        public VideoProcessor(IWebHostEnvironment env)
        {
            _rootPath = env.WebRootPath;
        }

        // Создание thumbnail (кадр из видео)
        public async Task CreateThumbnailAsync(
            string inputPath,
            string outputPath,
            int width = 300)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);

            var args =
                $"-y -ss 00:00:02 -i \"{inputPath}\" -vframes 1 " +
                $"-vf scale={width}:-1 \"{outputPath}\"";

            await RunFFmpegAsync(args);
        }

        // Создание MP4-копии с метаданными в начале файла (Fast Start).
        // Исходный файл не изменяется. Если оптимизация не удалась, вызывающий код
        // продолжит использовать оригинал.
        public async Task<bool> CreateFastStartCopyAsync(
            string inputPath,
            string outputPath)
        {
            var outputDirectory = Path.GetDirectoryName(outputPath)!;
            Directory.CreateDirectory(outputDirectory);

            var extension = Path.GetExtension(outputPath);
            var temporaryPath = Path.Combine(
                outputDirectory,
                $"{Path.GetFileNameWithoutExtension(outputPath)}.processing{extension}");

            try
            {
                var args =
                    $"-y -i \"{inputPath}\" -map 0:v:0 -map 0:a? " +
                    $"-c copy -movflags +faststart \"{temporaryPath}\"";

                await RunFFmpegAsync(args);

                if (!File.Exists(temporaryPath) || new FileInfo(temporaryPath).Length == 0)
                    return false;

                File.Move(temporaryPath, outputPath, true);
                return true;
            }
            catch
            {
                return false;
            }
            finally
            {
                if (File.Exists(temporaryPath))
                {
                    try { File.Delete(temporaryPath); }
                    catch { /* Временный файл будет очищен позднее. */ }
                }
            }
        }

        // Создание preview-видео
        public async Task CreatePreviewAsync(
            string inputPath,
            string outputPath,
            int width = 320,
            int durationSeconds = 4)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);

            var args =
                $"-y -ss 00:00:02 -i \"{inputPath}\" -t {durationSeconds} " +
                $"-vf scale={width}:-2 -an -c:v libx264 -preset veryfast " +
                $"-crf 28 \"{outputPath}\"";

            await RunFFmpegAsync(args);
        }

        private async Task RunFFmpegAsync(string arguments)
        {
            var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = GetFFmpegPath(), // Путь из метода для конкретной ОС (Linux || win)
                    Arguments = arguments,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                }
            };

            process.Start();

            var error = await process.StandardError.ReadToEndAsync();

            await process.WaitForExitAsync();

            if (process.ExitCode != 0)
            {
                throw new Exception($"FFmpeg error: {error}");
            }
        }

        // Определение пути хранения ffmpeg для конкретных ОС
        private string GetFFmpegPath()
        {
            var basePath = AppContext.BaseDirectory;

            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                return Path.Combine(basePath, "Tools", "ffmpeg", "win", "ffmpeg.exe");
            }

            return Path.Combine(basePath, "Tools", "ffmpeg", "linux", "ffmpeg");
        }
    }
}