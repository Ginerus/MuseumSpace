using MuseumServer.Data;
using MuseumServer.Models;
using Microsoft.EntityFrameworkCore;
using MuseumServer.DTOs;

namespace MuseumServer.Services
{
    public class ExhibitService
    {
        private readonly MuseumContext _context;
        private readonly IFileService _fileService;
        private readonly ImageProcessor _imageProcessor;

        public ExhibitService(
            MuseumContext context,
            IFileService fileService,
            ImageProcessor imageProcessor)
        {
            _context = context;
            _fileService = fileService;
            _imageProcessor = imageProcessor;
        }

        public async Task<List<ExhibitWithDepartmentResponse>> GetExhibitsPageAsync(
            int page, int pageSize, int? departmentId = null)
        {
            var query = _context.Exhibits.AsNoTracking();

            if (departmentId.HasValue)
                query = query.Where(e => e.DepartmentId == departmentId.Value);

            return await query
                .OrderBy(e => e.Name)
                .ThenBy(e => e.ExhibitId)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .Select(e => new ExhibitWithDepartmentResponse
                {
                    ExhibitId = e.ExhibitId,
                    Name = e.Name,
                    Department = e.Department != null
                        ? new DepartmentInfo
                        {
                            DepartmentId = e.Department.DepartmentId,
                            Name = e.Department.Name
                        }
                        : null
                })
                .ToListAsync();
        }

        public async Task<int> GetExhibitCountAsync(int? departmentId = null)
        {
            var query = _context.Exhibits.AsNoTracking();

            if (departmentId.HasValue)
                query = query.Where(e => e.DepartmentId == departmentId.Value);

            return await query.CountAsync();
        }

        public async Task<ExhibitFullResponse?> GetExhibitAsync(int id)
        {
            return await _context.Exhibits
                .Where(e => e.ExhibitId == id)
                .Select(e => new ExhibitFullResponse
                {
                    ExhibitId = e.ExhibitId,
                    Name = e.Name,
                    Description = e.Description,
                    Materials = e.Materials,
                    IsPermanent = e.IsPermanent,

                    Department = e.Department != null
                        ? new DepartmentInfo
                        {
                            DepartmentId = e.Department.DepartmentId,
                            Name = e.Department.Name
                        }
                        : null
                })
                .FirstOrDefaultAsync();
        }

        public async Task<Exhibit> CreateExhibitAsync(Exhibit exhibit)
        {
            _context.Exhibits.Add(exhibit);
            await _context.SaveChangesAsync();
            return exhibit;
        }

        public async Task<Exhibit?> UpdateExhibitAsync(int id, UpdateExhibitRequest request)
        {
            var existing = await _context.Exhibits.FindAsync(id);
            if (existing == null) return null;

            string? oldImagePath = null;
            string? newImagePath = null;

            if (request.Image != null && request.Image.Length > 0)
            {
                oldImagePath = existing.ImagePath;
                newImagePath = await _fileService.SaveFileAsync(request.Image, "exhibits/images");

                try
                {
                    var thumbFullPath = Path.Combine(
                        Directory.GetCurrentDirectory(),
                        "wwwroot",
                        "exhibits",
                        "thumbnails",
                        newImagePath);

                    await _imageProcessor.SaveAsThumbnailAsync(
                        request.Image,
                        thumbFullPath,
                        width: 300,
                        height: 300);
                }
                catch
                {
                    await _fileService.DeleteFileAsync("exhibits/images", newImagePath);
                    await _fileService.DeleteFileAsync("exhibits/thumbnails", newImagePath);
                    throw;
                }

                existing.ImagePath = newImagePath;
            }

            // обновление остальных полей
            existing.Name = request.Name;
            existing.Description = request.Description;
            existing.Materials = request.Materials;
            existing.IsPermanent = request.IsPermanent;
            existing.DepartmentId = request.DepartmentId;

            try
            {
                await _context.SaveChangesAsync();
            }
            catch
            {
                if (newImagePath != null)
                {
                    await _fileService.DeleteFileAsync("exhibits/images", newImagePath);
                    await _fileService.DeleteFileAsync("exhibits/thumbnails", newImagePath);
                }
                throw;
            }

            if (oldImagePath != null)
            {
                await _fileService.DeleteFileAsync("exhibits/images", oldImagePath);
                await _fileService.DeleteFileAsync("exhibits/thumbnails", oldImagePath);
            }

            return existing;
        }

        public async Task<bool> DeleteExhibitAsync(int id)
        {
            var exhibit = await _context.Exhibits.FindAsync(id);
            if (exhibit == null) return false;

            // Сначала удаляем запись. При ошибке БД файлы остаются нетронутыми.
            _context.Exhibits.Remove(exhibit);
            await _context.SaveChangesAsync();

            if (!string.IsNullOrEmpty(exhibit.ImagePath))
            {
                await _fileService.DeleteFileAsync("exhibits/images", exhibit.ImagePath);
                await _fileService.DeleteFileAsync("exhibits/thumbnails", exhibit.ImagePath);
            }

            return true;
        }

        public async Task<Exhibit?> GetExhibitEntityAsync(int id)
        {
            return await _context.Exhibits
                .FirstOrDefaultAsync(e => e.ExhibitId == id);
        }
    }
}