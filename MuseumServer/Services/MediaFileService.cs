using Microsoft.EntityFrameworkCore;
using MuseumServer.Data;
using MuseumServer.Models;
using MuseumServer.DTOs;

namespace MuseumServer.Services
{
    public class MediaFileService
    {
        private readonly MuseumContext _context;
        private readonly IWebHostEnvironment _environment;
        private readonly ILogger<MediaFileService> _logger;

        public MediaFileService(
            MuseumContext context,
            IWebHostEnvironment environment,
            ILogger<MediaFileService> logger)
        {
            _context = context;
            _environment = environment;
            _logger = logger;
        }

        // Получить страницу медиафайлов
        public async Task<List<MediaFileResponse>> GetPageAsync(
            int page, int pageSize, int? departmentId = null, string? mediaType = null)
        {
            var query = _context.MediaFiles.AsNoTracking();

            if (departmentId.HasValue)
                query = query.Where(m => m.DepartmentId == departmentId.Value);

            if (!string.IsNullOrWhiteSpace(mediaType))
                query = query.Where(m => m.MediaType == mediaType);

            return await query
                .OrderBy(m => m.Title)
                .ThenBy(m => m.MediaFileId)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .Select(m => new MediaFileResponse
                {
                    MediaFileId = m.MediaFileId,
                    FilePath = m.FilePath,
                    Title = m.Title,
                    MediaType = m.MediaType,
                    Department = m.Department != null
                        ? new DepartmentInfo
                        {
                            DepartmentId = m.Department.DepartmentId,
                            Name = m.Department.Name
                        }
                        : null
                })
                .ToListAsync();
        }

        public async Task<int> GetCountAsync(int? departmentId = null, string? mediaType = null)
        {
            var query = _context.MediaFiles.AsNoTracking();

            if (departmentId.HasValue)
                query = query.Where(m => m.DepartmentId == departmentId.Value);

            if (!string.IsNullOrWhiteSpace(mediaType))
                query = query.Where(m => m.MediaType == mediaType);

            return await query.CountAsync();
        }

        // Получить один медиафайл по id
        public async Task<MediaFileFullResponse?> GetAsync(int id)
        {
            return await _context.MediaFiles
                .Where(m => m.MediaFileId == id)
                .Select(m => new MediaFileFullResponse
                {
                    MediaFileId = m.MediaFileId,
                    Title = m.Title,
                    MediaType = m.MediaType,
                    Description = m.Description,

                    Department = m.Department != null
                        ? new DepartmentInfo
                        {
                            DepartmentId = m.Department.DepartmentId,
                            Name = m.Department.Name
                        }
                        : null
                })
                .FirstOrDefaultAsync();
        }

        // Создать медиафайл
        public async Task<MediaFile> CreateAsync(MediaFile media)
        {
            _context.MediaFiles.Add(media);
            await _context.SaveChangesAsync();
            return media;
        }

        // Удалить медиафайл
        public async Task<bool> DeleteAsync(int id)
        {
            var media = await _context.MediaFiles.FindAsync(id);
            if (media == null) return false;

            var webRoot = Path.GetFullPath(_environment.WebRootPath);
            var filesToDelete = new List<string>();
            var directoriesToDelete = new List<string>();

            if (media.MediaType == "image")
            {
                filesToDelete.Add(Path.Combine(webRoot, media.FilePath));
                filesToDelete.Add(Path.Combine(
                    webRoot,
                    media.FilePath.Replace("original", "thumbnails", StringComparison.OrdinalIgnoreCase)));
            }
            else if (media.MediaType == "video")
            {
                filesToDelete.Add(Path.Combine(webRoot, media.FilePath));

                var optimizedPath = media.FilePath.Replace(
                    "media/videos/original",
                    "media/videos/optimized",
                    StringComparison.OrdinalIgnoreCase);
                filesToDelete.Add(Path.Combine(webRoot, optimizedPath));

                directoriesToDelete.Add(Path.Combine(
                    webRoot,
                    "media", "videos", "hls",
                    Path.GetFileNameWithoutExtension(media.FilePath)));

                var thumbPath = media.FilePath
                    .Replace("original", "thumbnails", StringComparison.OrdinalIgnoreCase);
                thumbPath = Path.ChangeExtension(thumbPath, ".jpg");
                filesToDelete.Add(Path.Combine(webRoot, thumbPath));

                var previewPath = media.FilePath
                    .Replace("original", "previews", StringComparison.OrdinalIgnoreCase);
                previewPath = Path.Combine(
                    Path.GetDirectoryName(previewPath)!,
                    Path.GetFileNameWithoutExtension(previewPath) + "_preview.mp4");
                filesToDelete.Add(Path.Combine(webRoot, previewPath));
            }

            // Сначала удаляем запись. При ошибке БД исходные медиафайлы сохраняются.
            _context.MediaFiles.Remove(media);
            await _context.SaveChangesAsync();

            foreach (var filePath in filesToDelete)
                DeleteFileSafe(filePath);

            foreach (var directoryPath in directoriesToDelete)
                DeleteDirectorySafe(directoryPath);

            return true;
        }

        // Получение MediaFiles по id
        public async Task<MediaFile?> GetEntityAsync(int id)
        {
            return await _context.MediaFiles
                .FirstOrDefaultAsync(m => m.MediaFileId == id);
        }

        private void DeleteDirectorySafe(string path)
        {
            try
            {
                if (!IsPathWithinDirectory(_environment.WebRootPath, path))
                    throw new InvalidOperationException("Invalid media directory path");

                if (Directory.Exists(path))
                    Directory.Delete(path, recursive: true);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Не удалось удалить каталог производных медиафайлов: {Path}", path);
            }
        }

        private void DeleteFileSafe(string path)
        {
            try
            {
                if (!IsPathWithinDirectory(_environment.WebRootPath, path))
                    throw new InvalidOperationException("Invalid media file path");

                if (File.Exists(path))
                    File.Delete(path);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Не удалось удалить медиафайл: {Path}", path);
            }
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
    }
}