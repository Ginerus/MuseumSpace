using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MuseumServer.Attributes;
using MuseumServer.DTOs;
using MuseumServer.Models;
using MuseumServer.Services;

namespace MuseumServer.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    [SessionAuthorize]
    public class MediaFileController : ControllerBase
    {
        private readonly MediaFileService _service;
        private readonly IWebHostEnvironment _env;
        private readonly IFileService _fileService;
        private readonly ImageProcessor _imageProcessor;
        private readonly VideoProcessingQueue _videoProcessingQueue;
        private readonly LoggingService _logging;

        // Конструктор
        public MediaFileController(
            MediaFileService service,
            IWebHostEnvironment env,
            IFileService fileService,
            ImageProcessor imageProcessor,
            VideoProcessingQueue videoProcessingQueue,
            LoggingService logging)
        {
            _service = service;
            _env = env;
            _fileService = fileService;
            _imageProcessor = imageProcessor;
            _videoProcessingQueue = videoProcessingQueue;
            _logging = logging;
        }

        // GET: api/MediaFiles
        [HttpGet]
        public async Task<IActionResult> GetAll(
            [FromHeader] string token,
            [FromQuery] int page = 1,
            [FromQuery] int pageSize = 30,
            [FromQuery] int? departmentId = null,
            [FromQuery] string? mediaType = null)
        {
            if (page < 1 || pageSize < 1 || pageSize > 100)
                return BadRequest(new { status = "error", message = "Invalid pagination parameters" });

            if (!string.IsNullOrWhiteSpace(mediaType) &&
                mediaType != "image" && mediaType != "video")
                return BadRequest(new { status = "error", message = "Invalid media type" });

            var totalCount = await _service.GetCountAsync(departmentId, mediaType);
            var mediaFiles = await _service.GetPageAsync(page, pageSize, departmentId, mediaType);

            foreach (var media in mediaFiles)
            {
                if (media.MediaType != "video")
                    continue;

                var originalPath = Path.Combine(
                    _env.WebRootPath,
                    media.FilePath.Replace('/', Path.DirectorySeparatorChar));
                var processingPending = System.IO.File.Exists(
                    VideoProcessingQueue.GetPendingMarkerPath(originalPath));
                var processingFailed = System.IO.File.Exists(
                    VideoProcessingQueue.GetFailedMarkerPath(originalPath));
                var hlsReady = System.IO.File.Exists(Path.Combine(
                    _env.WebRootPath,
                    "media", "videos", "hls",
                    Path.GetFileNameWithoutExtension(media.FilePath),
                    "master.m3u8"));

                media.IsProcessing = processingPending && !processingFailed && !hlsReady;
            }

            return Ok(new
            {
                status = "ok",
                data = mediaFiles,
                page,
                pageSize,
                totalCount,
                totalPages = (int)Math.Ceiling(totalCount / (double)pageSize)
            });
        }

        // GET: api/MediaFiles/{id}
        [HttpGet("{id}")]
        public async Task<IActionResult> Get([FromHeader] string token, int id)
        {
            var media = await _service.GetAsync(id);
            if (media == null)
                return NotFound(new { status = "error", message = "Media file not found" });

            return Ok(new { status = "ok", data = media });
        }

        // POST: api/MediaFiles
        [HttpPost]
        [SessionAuthorize(adminOnly: true)]
        public async Task<IActionResult> Create(
            [FromHeader] string token,
            [FromForm] CreateMediaFileRequest request)
        {
            if (request.File == null || request.File.Length == 0)
                return BadRequest(new { status = "error", message = "File is required" });

            var mediaType = GetMediaTypeFromPath(request.File.FileName);
            if (mediaType == null)
                return BadRequest(new { status = "error", message = "Unsupported media type" });

            var folder = mediaType switch
            {
                "image" => "media/images/original",
                "video" => "media/videos/original",
                _ => "media/other"
            };

            // Используем FileService
            var fileName = await _fileService.SaveFileAsync(request.File, folder);

            if (mediaType == "image")
            {
                var thumbnailFolder = "media/images/thumbnails";

                var thumbnailFullPath = Path.Combine(
                    _env.WebRootPath,
                    thumbnailFolder,
                    fileName
                );

                await _imageProcessor.SaveAsThumbnailAsync(
                    request.File,
                    thumbnailFullPath,
                    300,
                    300
                );
            }

            var media = new MediaFile
            {
                Title = request.Title,
                FilePath = $"{folder}/{fileName}",
                MediaType = mediaType,
                Description = request.Description,
                DepartmentId = request.DepartmentId
            };

            var created = await _service.CreateAsync(media);

            // Производные файлы видео (миниатюра, Fast Start, HLS и preview)
            // готовятся в фоне. Загрузка оригинала и запись в БД не ждут FFmpeg.
            if (mediaType == "video")
            {
                var originalPath = Path.Combine(
                    _env.WebRootPath,
                    folder,
                    fileName
                );

                await _videoProcessingQueue.QueueAsync(originalPath);
            }

            var entityType = mediaType == "image" ? "Image" : "Video";

            await _logging.LogAsync("admin", "Create", entityType, created.Title);

            return Ok(new { status = "ok", data = created });
        }

        // DELETE: api/MediaFiles/{id}
        [HttpDelete("{id}")]
        [SessionAuthorize(adminOnly: true)]
        public async Task<IActionResult> Delete([FromHeader] string token, int id)
        {
            var existing = await _service.GetEntityAsync(id);

            var deleted = await _service.DeleteAsync(id);
            if (!deleted)
                return NotFound(new { status = "error", message = "Media file not found" });

            var entityType = existing?.MediaType == "image" ? "Image" : "Video";

            await _logging.LogAsync("admin", "Delete", entityType, existing?.Title);

            return Ok(new { status = "ok" });
        }

        // GET: api/MediaFiles/count
        [HttpGet("count")]
        public async Task<IActionResult> GetCount([FromHeader] string token)
        {
            var count = await _service.GetCountAsync();
            return Ok(new { status = "ok", count });
        }

        // GET: api/MediaFile/hls/{id}/{fileName}
        // Каждый manifest и сегмент проходит обычную проверку сессии.
        [HttpGet("hls/{id:int}/{fileName}")]
        public async Task<IActionResult> StreamHls(
            int id,
            string fileName)
        {
            if (string.IsNullOrWhiteSpace(fileName) ||
                fileName != Path.GetFileName(fileName) ||
                fileName.Contains("..", StringComparison.Ordinal) ||
                fileName.Contains('/') || fileName.Contains('\\') ||
                !(fileName.EndsWith(".m3u8", StringComparison.OrdinalIgnoreCase) ||
                  fileName.EndsWith(".ts", StringComparison.OrdinalIgnoreCase)))
                return BadRequest(new { status = "error", message = "Invalid HLS file name" });

            var media = await _service.GetEntityAsync(id);
            if (media == null || media.MediaType != "video" ||
                string.IsNullOrWhiteSpace(media.FilePath))
                return NotFound(new { status = "error", message = "Video not found" });

            var hlsDirectory = Path.Combine(
                _env.WebRootPath,
                "media", "videos", "hls",
                Path.GetFileNameWithoutExtension(media.FilePath)
            );

            var path = Path.Combine(hlsDirectory, fileName);
            if (!System.IO.File.Exists(path))
                return NotFound(new { status = "error", message = "HLS stream is not prepared" });

            if (fileName.EndsWith(".m3u8", StringComparison.OrdinalIgnoreCase))
            {
                var playlist = await System.IO.File.ReadAllTextAsync(path);
                var lines = playlist.Split('\n');

                for (var i = 0; i < lines.Length; i++)
                {
                    var line = lines[i].Trim();
                    if (line.Length > 0 && !line.StartsWith("#", StringComparison.Ordinal))
                    {
                        lines[i] = $"{Request.PathBase}/api/MediaFile/hls/{id}/{Uri.EscapeDataString(line)}";
                    }
                }

                Response.Headers["Cache-Control"] = "private, no-store";
                return Content(string.Join("\n", lines), "application/vnd.apple.mpegurl", System.Text.Encoding.UTF8);
            }

            Response.Headers["Cache-Control"] = "private, no-store";
            return PhysicalFile(path, "video/mp2t", enableRangeProcessing: true);
        }

        // GET: api/MediaFile/stream/{id}
        [HttpGet("stream/{id}")]
        public async Task<IActionResult> Stream(
            int id,
            [FromQuery] string? size = null,
            [FromQuery] bool download = false)
        {
            var media = await _service.GetEntityAsync(id);

            if (media == null || string.IsNullOrEmpty(media.FilePath))
                return NotFound(new { status = "error", message = "Media file not found" });

            string relativePath = media.FilePath;

            // Если запрощен thumbnail
            // Image thumbnail
            if (media.MediaType == "image" && size == "thumb")
            {
                relativePath = media.FilePath
                    .Replace("original", "thumbnails");
            }

            // Video thumbnail
            if (media.MediaType == "video" && size == "thumb")
            {
                relativePath = media.FilePath
                    .Replace("original", "thumbnails");

                relativePath = Path.ChangeExtension(relativePath, ".jpg");
            }

            // Video preview
            if (media.MediaType == "video" && size == "preview")
            {
                relativePath = media.FilePath
                    .Replace("original", "previews");

                relativePath = Path.Combine(
                    Path.GetDirectoryName(relativePath)!,
                    Path.GetFileNameWithoutExtension(relativePath) + "_preview.mp4"
                );
            }

            // Для основного воспроизведения используем Fast Start-копию, если она
            // была успешно подготовлена при загрузке. Для старых файлов и других
            // форматов автоматически остаётся доступен оригинал.
            if (media.MediaType == "video" && size == "video" &&
                Path.GetExtension(media.FilePath).Equals(".mp4", StringComparison.OrdinalIgnoreCase))
            {
                var optimizedRelativePath = media.FilePath.Replace(
                    "media/videos/original",
                    "media/videos/optimized",
                    StringComparison.OrdinalIgnoreCase
                );

                var optimizedPath = Path.Combine(_env.WebRootPath, optimizedRelativePath);
                if (System.IO.File.Exists(optimizedPath))
                    relativePath = optimizedRelativePath;
            }

            var path = Path.IsPathRooted(relativePath)
                ? relativePath
                : Path.Combine(_env.WebRootPath, relativePath);
            path = Path.GetFullPath(path);

            if (!IsPathWithinDirectory(_env.WebRootPath, path))
                return BadRequest(new { status = "error", message = "Invalid file path" });

            if (!System.IO.File.Exists(path))
                return NotFound(new { status = "error", message = "File not found on disk" });

            var contentType = GetContentType(relativePath);

            // кеш отключаем
            Response.Headers["Cache-Control"] = "no-store, no-cache, must-revalidate";
            Response.Headers["Pragma"] = "no-cache";
            Response.Headers["Expires"] = "0";

            return download
                ? PhysicalFile(path, contentType, Path.GetFileName(path), enableRangeProcessing: true)
                : PhysicalFile(path, contentType, enableRangeProcessing: true);
        }

        private static bool IsPathWithinDirectory(string rootPath, string filePath)
        {
            var relativePath = Path.GetRelativePath(Path.GetFullPath(rootPath), Path.GetFullPath(filePath));
            var comparison = OperatingSystem.IsWindows()
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;

            return !Path.IsPathRooted(relativePath) &&
                   relativePath != "." &&
                   relativePath != ".." &&
                   !relativePath.StartsWith(".." + Path.DirectorySeparatorChar, comparison) &&
                   !relativePath.StartsWith(".." + Path.AltDirectorySeparatorChar, comparison);
        }

        // Вспомогательный метод для определения типа медиа
        private string? GetMediaTypeFromPath(string path)
        {
            var ext = Path.GetExtension(path)?.ToLowerInvariant().TrimStart('.');
            if (ext == null) return null;

            return ext switch
            {
                "jpg" => "image",
                "jpeg" => "image",
                "png" => "image",
                "gif" => "image",
                "mp4" => "video",
                "mov" => "video",
                "avi" => "video",
                _ => null
            };
        }

        // Определения MIME-типа (Content-Type) файла по его расширению.
        private string GetContentType(string path)
        {
            var ext = Path.GetExtension(path)?.ToLowerInvariant();

            return ext switch
            {
                ".jpg" or ".jpeg" => "image/jpeg",
                ".png" => "image/png",
                ".gif" => "image/gif",

                ".mp4" => "video/mp4",
                ".mov" => "video/quicktime",
                ".avi" => "video/x-msvideo",

                _ => "application/octet-stream"
            };
        }
    }
}