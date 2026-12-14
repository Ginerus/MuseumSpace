using Microsoft.AspNetCore.Mvc;
using MuseumServer.Models;
using MuseumServer.Services;
using MuseumServer.DTOs;
using MuseumServer.Attributes;
using Syncfusion.DocIO;
using Syncfusion.DocIO.DLS;
using Syncfusion.DocIORenderer;
using Syncfusion.Pdf;

namespace MuseumServer.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    [SessionAuthorize]
    public class DocumentController : ControllerBase
    {
        private readonly DocumentService _service;
        private readonly IFileService _fileService;
        private readonly LoggingService _logging;
        private readonly IWebHostEnvironment _environment;
        private readonly bool _syncfusionLicenseConfigured;

        public DocumentController(
            DocumentService service,
            IFileService fileService,
            LoggingService logging,
            IWebHostEnvironment environment,
            IConfiguration configuration)
        {
            _service = service;
            _fileService = fileService;
            _logging = logging;
            _environment = environment;
            _syncfusionLicenseConfigured = !string.IsNullOrWhiteSpace(
                configuration["Syncfusion:LicenseKey"] ?? Environment.GetEnvironmentVariable("SYNCFUSION_LICENSE_KEY"));
        }

        // GET: api/document
        [HttpGet]
        public async Task<IActionResult> GetAll(
            [FromHeader] string token,
            [FromQuery] int page = 1,
            [FromQuery] int pageSize = 30,
            [FromQuery] int? departmentId = null)
        {
            if (page < 1 || pageSize < 1 || pageSize > 100)
                return BadRequest(new { status = "error", message = "Invalid pagination parameters" });

            var totalCount = await _service.GetDocumentCountAsync(departmentId);
            var documents = await _service.GetDocumentsPageAsync(page, pageSize, departmentId);

            return Ok(new
            {
                status = "ok",
                data = documents,
                page,
                pageSize,
                totalCount,
                totalPages = (int)Math.Ceiling(totalCount / (double)pageSize)
            });
        }

        // GET: api/document/{id}
        [HttpGet("{id}")]
        public async Task<IActionResult> Get([FromHeader] string token, int id)
        {
            var document = await _service.GetDocumentAsync(id);
            if (document == null)
                return NotFound(new { status = "error", message = "Document not found" });

            return Ok(new { status = "ok", data = document });
        }

        // GET: api/document/count
        [HttpGet("count")]
        public async Task<IActionResult> GetCount([FromHeader] string token)
        {
            var count = await _service.GetDocumentCountAsync();
            return Ok(new { status = "ok", count });
        }

        // POST: api/document
        [HttpPost]
        [SessionAuthorize(adminOnly: true)]
        public async Task<IActionResult> Create([FromHeader] string token, [FromForm] CreateDocumentRequest request)
        {
            try
            {
                var document = await _service.CreateDocumentAsync(request);

                await _logging.LogAsync("admin", "Create", "Document", document.Title);

                return Ok(new { status = "ok", data = document });
            }
            catch (ArgumentException ex)
            {
                return BadRequest(new { status = "error", message = ex.Message });
            }
        }

        // DELETE: api/document/{id}
        [HttpDelete("{id}")]
        [SessionAuthorize(adminOnly: true)]
        public async Task<IActionResult> Delete([FromHeader] string token, int id)
        {
            var existing = await _service.GetDocumentEntityAsync(id);

            var deleted = await _service.DeleteDocumentWithFileAsync(id);

            if (!deleted)
                return NotFound(new { status = "error", message = "Document not found" });

            await _logging.LogAsync("admin", "Delete", "Document", existing?.Title);

            return Ok(new { status = "ok" });
        }

        // GET: api/document/stream/{id}
        [HttpGet("stream/{id}")]
        public async Task<IActionResult> Stream(
            [FromHeader] string token,
            int id,
            [FromQuery] bool download = false)
        {
            var document = await _service.GetDocumentEntityAsync(id);

            if (document == null || string.IsNullOrEmpty(document.FilePath))
                return NotFound(new { status = "error", message = "Document not found" });

            var basePath = Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "wwwroot"));

            var path = Path.IsPathRooted(document.FilePath)
                ? document.FilePath
                : Path.Combine(basePath, document.FilePath);

            var fullPath = Path.GetFullPath(path);

            if (!IsPathWithinDirectory(basePath, fullPath))
                return BadRequest(new { status = "error", message = "Invalid file path" });

            if (!System.IO.File.Exists(fullPath))
                return NotFound(new { status = "error", message = "File not found on disk" });

            var contentType = GetContentType(fullPath);

            return download
                ? PhysicalFile(fullPath, contentType, Path.GetFileName(fullPath), enableRangeProcessing: true)
                : PhysicalFile(fullPath, contentType, enableRangeProcessing: true);
        }

        // GET: api/document/preview/{id}
        // DOC/DOCX преобразуются на сервере в PDF для просмотра в браузере.
        [HttpGet("preview/{id}")]
        public async Task<IActionResult> Preview([FromHeader] string token, int id, CancellationToken cancellationToken)
        {
            var document = await _service.GetDocumentEntityAsync(id);
            if (document == null || string.IsNullOrWhiteSpace(document.FilePath))
                return NotFound(new { status = "error", message = "Document not found" });

            if (!_syncfusionLicenseConfigured)
                return StatusCode(StatusCodes.Status503ServiceUnavailable, new
                {
                    status = "error",
                    message = "DOC/DOCX preview requires a Syncfusion license key. Configure SYNCFUSION_LICENSE_KEY on the server."
                });

            var fileType = document.FileType.Trim().TrimStart('.').ToLowerInvariant();
            if (fileType is not ("doc" or "docx"))
                return BadRequest(new { status = "error", message = "Preview is available only for DOC and DOCX files" });

            var webRoot = Path.GetFullPath(_environment.WebRootPath);
            var path = Path.IsPathRooted(document.FilePath)
                ? Path.GetFullPath(document.FilePath)
                : Path.GetFullPath(Path.Combine(webRoot, document.FilePath));

            if (!IsPathWithinDirectory(webRoot, path))
                return BadRequest(new { status = "error", message = "Invalid file path" });

            if (!System.IO.File.Exists(path))
                return NotFound(new { status = "error", message = "Document file not found on disk" });

            var fileInfo = new FileInfo(path);
            if (fileInfo.Length > 100L * 1024 * 1024)
                return StatusCode(StatusCodes.Status413PayloadTooLarge,
                    new { status = "error", message = "Document is too large to preview (maximum 100 MB)" });

            cancellationToken.ThrowIfCancellationRequested();

            await using var fileStream = new FileStream(
                path, FileMode.Open, FileAccess.Read, FileShare.Read,
                bufferSize: 81920, useAsync: true);

            using var wordDocument = new WordDocument(
                fileStream,
                fileType == "doc" ? FormatType.Doc : FormatType.Docx);
            using var renderer = new DocIORenderer();
            using var pdfDocument = renderer.ConvertToPDF(wordDocument);

            var output = new MemoryStream();
            pdfDocument.Save(output);
            output.Position = 0;

            Response.Headers["Cache-Control"] = "private, no-store";
            var safeTitle = string.Join("_", document.Title.Split(Path.GetInvalidFileNameChars(), StringSplitOptions.RemoveEmptyEntries));
            return File(output, "application/pdf", $"{(string.IsNullOrWhiteSpace(safeTitle) ? $"document_{id}" : safeTitle)}.pdf");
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

        // ===== Helpers =====

        private string GetContentType(string path)
        {
            var ext = Path.GetExtension(path)?.ToLowerInvariant();

            return ext switch
            {
                ".pdf" => "application/pdf",

                ".doc" => "application/msword",
                ".docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
                ".ppt" => "application/vnd.ms-powerpoint",
                ".pptx" => "application/vnd.openxmlformats-officedocument.presentationml.presentation",

                ".txt" => "text/plain",
                ".md" => "text/markdown",

                _ => "application/octet-stream"
            };
        }
    }
}