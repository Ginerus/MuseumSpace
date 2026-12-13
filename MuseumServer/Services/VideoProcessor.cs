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

        // Создание адаптивного HLS-потока. Оригинал не изменяется.
        // Временная папка публикуется только после успешной подготовки всех вариантов.
        public async Task<bool> CreateHlsAsync(string inputPath, string outputDirectory)
        {
            var temporaryDirectory = outputDirectory + ".processing";

            try
            {
                if (Directory.Exists(temporaryDirectory))
                    Directory.Delete(temporaryDirectory, true);

                Directory.CreateDirectory(temporaryDirectory);

                var probeOutput = await RunProcessAsync(
                    GetFFprobePath(),
                    new[]
                    {
                        "-v", "error",
                        "-select_streams", "v:0",
                        "-show_entries", "stream=width,height",
                        "-of", "csv=s=x:p=0",
                        inputPath
                    });

                var dimensions = probeOutput.Trim().Split('x');
                if (dimensions.Length != 2 ||
                    !int.TryParse(dimensions[0], out var sourceWidth) ||
                    !int.TryParse(dimensions[1], out var sourceHeight) ||
                    sourceWidth <= 0 || sourceHeight <= 0)
                    throw new InvalidOperationException("Не удалось определить разрешение видео.");

                // Для обычного сервера достаточно двух уровней:
                // низкий для медленного соединения и высокий для нормального.
                // Не создаём несколько почти одинаковых вариантов.
                var heights = new[] { 360, 720 }
                    .Where(height => height <= sourceHeight)
                    .ToList();

                // Если исходник между 360p и 720p, сохраняем его исходную высоту
                // как верхний вариант, чтобы не ухудшать качество без необходимости.
                if (sourceHeight > 360 && sourceHeight < 720)
                    heights.Add(sourceHeight);

                if (heights.Count == 0)
                    heights.Add(Math.Max(144, sourceHeight / 2 * 2));

                heights = heights.Distinct().OrderBy(height => height).ToList();

                var master = new System.Text.StringBuilder();
                master.AppendLine("#EXTM3U");
                master.AppendLine("#EXT-X-VERSION:3");
                master.AppendLine("#EXT-X-INDEPENDENT-SEGMENTS");

                foreach (var height in heights)
                {
                    var bitrate = height switch
                    {
                        <= 240 => 400_000,
                        <= 360 => 1_200_000,
                        <= 480 => 1_000_000,
                        <= 720 => 5_000_000,
                        _ => 4_500_000
                    };

                    var width = Math.Max(2, (int)Math.Round(
                        sourceWidth * (double)height / sourceHeight / 2) * 2);

                    var playlistFileName = $"variant_{height}.m3u8";
                    var segmentFileName = $"segment_{height}_%05d.ts";
                    var playlistPath = Path.Combine(temporaryDirectory, playlistFileName);

                    var arguments = new[]
                    {
                        "-y", "-i", inputPath,
                        "-map", "0:v:0",
                        "-map", "0:a:0?",
                        "-vf", $"scale=-2:{height}",
                        "-c:v", "libx264",
                        "-preset", "veryfast",
                        "-pix_fmt", "yuv420p",
                        // Ограничиваем число потоков, чтобы обработка не занимала
                        // все ресурсы слабого сервера.
                        "-threads", "2",
                        "-b:v", bitrate.ToString(),
                        "-maxrate", ((int)(bitrate * 1.1)).ToString(),
                        "-bufsize", (bitrate * 2).ToString(),
                        "-g", "120",
                        "-keyint_min", "120",
                        "-sc_threshold", "0",
                        "-force_key_frames", "expr:gte(t,n_forced*4)",
                        "-c:a", "aac",
                        "-b:a", "128k",
                        "-ac", "2",
                        "-f", "hls",
                        "-hls_time", "4",
                        "-hls_playlist_type", "vod",
                        "-hls_flags", "independent_segments",
                        "-hls_segment_filename", segmentFileName,
                        playlistFileName
                    };

                    await RunProcessAsync(GetFFmpegPath(), arguments, temporaryDirectory);

                    if (!File.Exists(playlistPath))
                        throw new InvalidOperationException(
                            $"FFmpeg не создал HLS-вариант {height}p.");

                    var bandwidth = (int)(bitrate * 1.1) + 128_000;
                    master.AppendLine($"#EXT-X-STREAM-INF:BANDWIDTH={bandwidth},RESOLUTION={width}x{height}");
                    master.AppendLine($"variant_{height}.m3u8");
                }

                await File.WriteAllTextAsync(
                    Path.Combine(temporaryDirectory, "master.m3u8"),
                    master.ToString(),
                    new System.Text.UTF8Encoding(false));

                if (Directory.Exists(outputDirectory))
                    Directory.Delete(outputDirectory, true);

                Directory.Move(temporaryDirectory, outputDirectory);
                return true;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Не удалось подготовить HLS: {ex.Message}");
                return false;
            }
            finally
            {
                if (Directory.Exists(temporaryDirectory))
                {
                    try { Directory.Delete(temporaryDirectory, true); }
                    catch { /* Временные файлы можно удалить позднее. */ }
                }
            }
        }

        private async Task<string> RunProcessAsync(
            string executable,
            IEnumerable<string> arguments,
            string? workingDirectory = null)
        {
            using var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = executable,
                    WorkingDirectory = workingDirectory ?? "",
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                }
            };

            foreach (var argument in arguments)
                process.StartInfo.ArgumentList.Add(argument);

            process.Start();

            var outputTask = process.StandardOutput.ReadToEndAsync();
            var errorTask = process.StandardError.ReadToEndAsync();

            await process.WaitForExitAsync();

            var output = await outputTask;
            var error = await errorTask;

            if (process.ExitCode != 0)
                throw new Exception($"FFmpeg/FFprobe error: {error}");

            return output;
        }

        private string GetFFprobePath()
        {
            var basePath = AppContext.BaseDirectory;

            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                return Path.Combine(basePath, "Tools", "ffmpeg", "win", "ffprobe.exe");

            return Path.Combine(basePath, "Tools", "ffmpeg", "linux", "ffprobe");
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