using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MuseumServer.Attributes;
using MuseumServer.Data;

namespace MuseumServer.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    [SessionAuthorize]
    public class SearchController : ControllerBase
    {
        private readonly MuseumContext _context;

        public SearchController(MuseumContext context)
        {
            _context = context;
        }

        // GET: api/search/suggestions
        [HttpGet("suggestions")]
        public async Task<IActionResult> GetSuggestions([FromHeader] string token)
        {
            var articlesTask = _context.Documents.AsNoTracking()
                .Select(d => d.Title)
                .ToListAsync();

            var exhibitsTask = _context.Exhibits.AsNoTracking()
                .Select(e => e.Name)
                .ToListAsync();

            var departmentsTask = _context.Departments.AsNoTracking()
                .Select(d => d.Name)
                .ToListAsync();

            var mediaTask = _context.MediaFiles.AsNoTracking()
                .Select(m => m.Title)
                .ToListAsync();

            await Task.WhenAll(articlesTask, exhibitsTask, departmentsTask, mediaTask);

            var titles = articlesTask.Result
                .Concat(exhibitsTask.Result)
                .Concat(departmentsTask.Result)
                .Concat(mediaTask.Result)
                .Where(title => !string.IsNullOrWhiteSpace(title))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(title => title, StringComparer.OrdinalIgnoreCase)
                .ToList();

            return Ok(new { status = "ok", data = titles });
        }

        // GET: api/search?q=...
        [HttpGet]
        public async Task<IActionResult> Search(
            [FromHeader] string token,
            [FromQuery] string q,
            [FromQuery] string? type = null)
        {
            if (string.IsNullOrWhiteSpace(q))
                return Ok(new { status = "ok", data = Array.Empty<object>() });

            q = q.Trim();

            if (q.Length > 100)
                return BadRequest(new { status = "error", message = "Search query is too long" });

            var normalizedType = type?.Trim().ToLowerInvariant();
            var validTypes = new[] { "article", "exhibit", "department", "image", "video" };

            if (!string.IsNullOrEmpty(normalizedType) && !validTypes.Contains(normalizedType))
                return BadRequest(new { status = "error", message = "Invalid search type" });

            var results = new List<SearchResult>();

            if (normalizedType == null || normalizedType == "article")
            {
                var articles = await _context.Documents.AsNoTracking()
                    .Where(d => d.Title.Contains(q) ||
                                (d.Department != null && d.Department.Name.Contains(q)))
                    .OrderBy(d => d.Title)
                    .ThenBy(d => d.DocumentId)
                    .Take(20)
                    .Select(d => new SearchResult
                    {
                        Type = "article",
                        Id = d.DocumentId,
                        Title = d.Title,
                        Subtitle = d.Department != null ? d.Department.Name : "Без отдела",
                        FileType = d.FileType
                    })
                    .ToListAsync();
                results.AddRange(articles);
            }

            if (normalizedType == null || normalizedType == "exhibit")
            {
                var exhibits = await _context.Exhibits.AsNoTracking()
                    .Where(e => e.Name.Contains(q) ||
                                (e.Description != null && e.Description.Contains(q)) ||
                                (e.Materials != null && e.Materials.Contains(q)))
                    .OrderBy(e => e.Name)
                    .ThenBy(e => e.ExhibitId)
                    .Take(20)
                    .Select(e => new SearchResult
                    {
                        Type = "exhibit",
                        Id = e.ExhibitId,
                        Title = e.Name,
                        Subtitle = e.Department != null ? e.Department.Name : "Без отдела"
                    })
                    .ToListAsync();
                results.AddRange(exhibits);
            }

            if (normalizedType == null || normalizedType == "department")
            {
                var departments = await _context.Departments.AsNoTracking()
                    .Where(d => d.Name.Contains(q) ||
                                (d.Description != null && d.Description.Contains(q)))
                    .OrderBy(d => d.Name)
                    .ThenBy(d => d.DepartmentId)
                    .Take(20)
                    .Select(d => new SearchResult
                    {
                        Type = "department",
                        Id = d.DepartmentId,
                        Title = d.Name,
                        Subtitle = "Отдел музея"
                    })
                    .ToListAsync();
                results.AddRange(departments);
            }

            if (normalizedType == null || normalizedType == "image" || normalizedType == "video")
            {
                var mediaType = normalizedType == "image" ? "image" :
                    normalizedType == "video" ? "video" : null;

                var media = await _context.MediaFiles.AsNoTracking()
                    .Where(m => (mediaType == null || m.MediaType == mediaType) &&
                                (m.Title.Contains(q) ||
                                 (m.Description != null && m.Description.Contains(q))))
                    .OrderBy(m => m.Title)
                    .ThenBy(m => m.MediaFileId)
                    .Take(40)
                    .Select(m => new SearchResult
                    {
                        Type = m.MediaType,
                        Id = m.MediaFileId,
                        Title = m.Title,
                        Subtitle = m.Department != null ? m.Department.Name : "Без отдела"
                    })
                    .ToListAsync();
                results.AddRange(media);
            }

            return Ok(new { status = "ok", data = results });
        }

        private sealed class SearchResult
        {
            public string Type { get; set; } = string.Empty;
            public int Id { get; set; }
            public string Title { get; set; } = string.Empty;
            public string? Subtitle { get; set; }
            public string? FileType { get; set; }
        }
    }
}