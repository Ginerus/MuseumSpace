using Microsoft.AspNetCore.Mvc;
using MuseumServer.DTOs;
using MuseumServer.Models;
using MuseumServer.Services;
using MuseumServer.Attributes;

namespace MuseumServer.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    [SessionAuthorize]

    public class ExhibitController : ControllerBase
    {
        private readonly ExhibitService _service;
        private readonly IFileService _fileService;
        private readonly ImageProcessor _imageProcessor;
        private readonly LoggingService _logging;
        private readonly ReportService _reportService;

        public ExhibitController(
            ExhibitService service,
            IFileService fileService,
            ImageProcessor imageProcessor,
            LoggingService logging,
            ReportService reportService)
        {
            _service = service;
            _fileService = fileService;
            _imageProcessor = imageProcessor;
            _logging = logging;
            _reportService = reportService;
        }


        // GET: api/exhibit
        [HttpGet]
        public async Task<IActionResult> GetAll(
            [FromHeader] string token,
            [FromQuery] int page = 1,
            [FromQuery] int pageSize = 30,
            [FromQuery] int? departmentId = null)
        {
            if (page < 1 || pageSize < 1 || pageSize > 100)
                return BadRequest(new { status = "error", message = "Invalid pagination parameters" });

            var totalCount = await _service.GetExhibitCountAsync(departmentId);
            var exhibits = await _service.GetExhibitsPageAsync(page, pageSize, departmentId);

            return Ok(new
            {
                status = "ok",
                data = exhibits,
                page,
                pageSize,
                totalCount,
                totalPages = (int)Math.Ceiling(totalCount / (double)pageSize)
            });
        }

        // GET: api/exhibit/{id}
        [HttpGet("{id}")]
        public async Task<IActionResult> Get([FromHeader] string token, int id)
        {
            var exhibit = await _service.GetExhibitAsync(id);
            if (exhibit == null)
                return NotFound(new { status = "error", message = "Exhibit not found" });

            return Ok(new { status = "ok", data = exhibit });
        }

        // GET: api/exhibit/count
        [HttpGet("count")]
        public async Task<IActionResult> GetCount([FromHeader] string token)
        {
            var count = await _service.GetExhibitCountAsync();
            return Ok(new { status = "ok", count });
        }

        // POST: api/exhibit
        [HttpPost]
        [SessionAuthorize(adminOnly: true)]
        public async Task<IActionResult> Create(
            [FromHeader] string token,
            [FromForm] CreateExhibitRequest request)
        {
            if (request.Image == null || request.Image.Length == 0)
                return BadRequest(new { status = "error", message = "Image is required" });

            var ext = Path.GetExtension(request.Image.FileName)?.ToLowerInvariant();
            var allowed = new[] { ".jpg", ".jpeg", ".png", ".webp", ".gif" };

            if (ext == null || !allowed.Contains(ext))
                return BadRequest(new { status = "error", message = "Unsupported image type" });

            // 📁 сохраняем оригинал
            var fileName = await _fileService.SaveFileAsync(request.Image, "exhibits/images");

            // 📁 путь до thumbnail
            var thumbFolder = Path.Combine("exhibits", "thumbnails");
            var thumbFullPath = Path.Combine(
                Directory.GetCurrentDirectory(),
                "wwwroot",
                thumbFolder,
                fileName
            );

            // Создаём thumbnail
            await _imageProcessor.SaveAsThumbnailAsync(
                request.Image,
                thumbFullPath,
                width: 300,
                height: 300
            );

            var exhibit = new Exhibit
            {
                Name = request.Name,
                Description = request.Description,
                Materials = request.Materials,
                IsPermanent = request.IsPermanent,
                DepartmentId = request.DepartmentId,
                ImagePath = fileName
            };

            var created = await _service.CreateExhibitAsync(exhibit);

            await _logging.LogAsync("admin", "Create", "Exhibit", created.Name);

            return Ok(new { status = "ok", data = created });
        }

        // PUT: api/exhibit/{id}
        [HttpPut("{id}")]
        [SessionAuthorize(adminOnly: true)]
        public async Task<IActionResult> Update(
            [FromHeader] string token,
            int id,
            [FromForm] UpdateExhibitRequest request)
        {
            var updated = await _service.UpdateExhibitAsync(id, request);

            if (updated == null)
                return NotFound(new { status = "error", message = "Exhibit not found" });

            await _logging.LogAsync("admin", "Update", "Exhibit", updated.Name);

            return Ok(new { status = "ok", data = updated });
        }

        // DELETE: api/exhibit/{id}
        [HttpDelete("{id}")]
        [SessionAuthorize(adminOnly: true)]
        public async Task<IActionResult> Delete([FromHeader] string token, int id)
        {
            var existing = await _service.GetExhibitEntityAsync(id);

            var deleted = await _service.DeleteExhibitAsync(id);
            if (!deleted)
                return NotFound(new { status = "error", message = "Exhibit not found" });

            await _logging.LogAsync("admin", "Delete", "Exhibit", existing?.Name);

            return Ok(new { status = "ok" });
        }

        // GET: api/exhibit/report/{id}
        [HttpGet("report/{id}")]
        public async Task<IActionResult> DownloadReport([FromHeader] string token, int id)
        {
            var pdfBytes = await _reportService.GenerateSingleExhibitReportAsync(id);

            if (pdfBytes == null)
                return NotFound(new { status = "error", message = "Exhibit not found" });

            await _logging.LogAsync("user", "DownloadReport", "Exhibit", id.ToString());

            return File(pdfBytes, "application/pdf", $"exhibit_{id}_report.pdf");
        }

        // GET: api/exhibit/image/{id}
        [HttpGet("image/{id}")]
        public async Task<IActionResult> GetImage([FromHeader] string token, int id)
        {
            var exhibit = await _service.GetExhibitEntityAsync(id);

            if (exhibit == null || string.IsNullOrEmpty(exhibit.ImagePath))
                return NotFound(new { status = "error", message = "Image not found" });

            var basePath = Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "wwwroot"));
            var imagesRoot = Path.GetFullPath(Path.Combine(basePath, "exhibits", "images"));

            var path = Path.IsPathRooted(exhibit.ImagePath)
                ? exhibit.ImagePath
                : Path.Combine(imagesRoot, exhibit.ImagePath);

            var fullPath = Path.GetFullPath(path);

            // защита от выхода за папку images
            if (!IsPathWithinDirectory(imagesRoot, fullPath))
                return BadRequest(new { status = "error", message = "Invalid file path" });

            if (!System.IO.File.Exists(fullPath))
                return NotFound(new { status = "error", message = "File not found on disk" });

            var contentType = GetImageContentType(fullPath);

            return PhysicalFile(fullPath, contentType, enableRangeProcessing: true);
        }

        // GET: api/exhibit/thumbnail/{id}
        [HttpGet("thumbnail/{id}")]
        public async Task<IActionResult> GetThumbnail([FromHeader] string token, int id)
        {
            var exhibit = await _service.GetExhibitEntityAsync(id);

            if (exhibit == null || string.IsNullOrEmpty(exhibit.ImagePath))
                return NotFound(new { status = "error", message = "Thumbnail not found" });

            var basePath = Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "wwwroot"));
            var thumbsRoot = Path.GetFullPath(Path.Combine(basePath, "exhibits", "thumbnails"));

            var path = Path.Combine(thumbsRoot, exhibit.ImagePath);
            var fullPath = Path.GetFullPath(path);

            // защита
            if (!IsPathWithinDirectory(thumbsRoot, fullPath))
                return BadRequest(new { status = "error", message = "Invalid file path" });

            if (!System.IO.File.Exists(fullPath))
                //return NotFound(new { status = "error", message = "Thumbnail file not found" });
                // fallback на оригинал
                return await GetImage(token, id);

            var contentType = GetImageContentType(fullPath);

            return PhysicalFile(fullPath, contentType, enableRangeProcessing: true);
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

        // Определение типа данных
        private string GetImageContentType(string path)
        {
            var ext = Path.GetExtension(path)?.ToLowerInvariant();

            return ext switch
            {
                ".jpg" or ".jpeg" => "image/jpeg",
                ".png" => "image/png",
                ".webp" => "image/webp",
                ".gif" => "image/gif",
                _ => "application/octet-stream"
            };
        }
    }
}