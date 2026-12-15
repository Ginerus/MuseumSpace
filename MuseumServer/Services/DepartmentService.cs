using Microsoft.EntityFrameworkCore;
using MuseumServer.Data;
using MuseumServer.DTOs;
using MuseumServer.Models;

namespace MuseumServer.Services
{
    public class DepartmentService
    {
        private readonly MuseumContext _context;
        private readonly IFileService _fileService;
        private readonly ImageProcessor _imageProcessor;

        public DepartmentService(MuseumContext context, IFileService fileService, ImageProcessor imageProcessor)
        {
            _context = context;
            _fileService = fileService;
            _imageProcessor = imageProcessor;
        }

        public async Task<int> GetCountAsync()
            => await _context.Departments.CountAsync();

        public async Task<List<DepartmentInfo>> GetAllAsync()
        {
            return await _context.Departments
                .Select(d => new DepartmentInfo
                {
                    DepartmentId = d.DepartmentId,
                    Name = d.Name
                })
                .ToListAsync();
        }

        public async Task<List<DepartmentInfo>> GetPageAsync(int page, int pageSize)
        {
            return await _context.Departments
                .OrderBy(d => d.DepartmentId)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .Select(d => new DepartmentInfo
                {
                    DepartmentId = d.DepartmentId,
                    Name = d.Name
                })
                .ToListAsync();
        }

        public async Task<(int Exhibits, int Documents, int Images, int Videos)> GetContentCountsAsync(int departmentId)
        {
            var exhibits = await _context.Exhibits.CountAsync(x => x.DepartmentId == departmentId);
            var documents = await _context.Documents.CountAsync(x => x.DepartmentId == departmentId);
            var images = await _context.MediaFiles.CountAsync(x => x.DepartmentId == departmentId && x.MediaType == "image");
            var videos = await _context.MediaFiles.CountAsync(x => x.DepartmentId == departmentId && x.MediaType == "video");
            return (exhibits, documents, images, videos);
        }

        public async Task<DepartmentContentResponse?> GetContentAsync(int departmentId)
        {
            var department = await _context.Departments
                .FirstOrDefaultAsync(d => d.DepartmentId == departmentId);

            if (department == null)
                return null;

            return new DepartmentContentResponse
            {
                Department = new DepartmentResponse
                {
                    DepartmentId = department.DepartmentId,
                    Name = department.Name,
                    Description = department.Description
                },

                Exhibits = await _context.Exhibits
                    .Where(e => e.DepartmentId == departmentId)
                    .Select(e => new ExhibitResponse
                    {
                        ExhibitId = e.ExhibitId,
                        Name = e.Name,
                    })
                    .ToListAsync(),

                MediaFiles = await _context.MediaFiles
                    .Where(m => m.DepartmentId == departmentId)
                    .Select(m => new MediaFileResponse
                    {
                        MediaFileId = m.MediaFileId,
                        Title = m.Title,
                        MediaType = m.MediaType,
                    })
                    .ToListAsync(),

                Documents = await _context.Documents
                    .Where(d => d.DepartmentId == departmentId)
                    .Select(d => new DocumentResponse
                    {
                        DocumentId = d.DocumentId,
                        Title = d.Title,
                        FileType = d.FileType,
                    })
                    .ToListAsync()
            };
        }
        public async Task<Department> CreateAsync(CreateDepartmentRequest request, string? imageName)
        {
            var dept = new Department
            {
                Name = request.Name,
                Description = request.Description,
                ImagePath = imageName
            };

            _context.Departments.Add(dept);
            await _context.SaveChangesAsync();

            return dept;
        }

        public async Task<bool> DeleteAsync(int id)
        {
            var dept = await _context.Departments.FindAsync(id);

            if (dept == null)
                return false;

            // Удаление отдела с материалами приведёт к каскадному удалению
            // записей экспонатов и медиа, а документы запрещают удаление FK.
            // Не удаляем отдел, пока у него есть связанные материалы.
            var hasDocuments = await _context.Documents.AnyAsync(d => d.DepartmentId == id);
            var hasExhibits = await _context.Exhibits.AnyAsync(e => e.DepartmentId == id);
            var hasMedia = await _context.MediaFiles.AnyAsync(m => m.DepartmentId == id);

            if (hasDocuments || hasExhibits || hasMedia)
                throw new InvalidOperationException("DEPARTMENT_CONTAINS_CONTENT");

            _context.Departments.Remove(dept);
            await _context.SaveChangesAsync();

            if (!string.IsNullOrEmpty(dept.ImagePath))
            {
                await _fileService.DeleteFileAsync("departments/images", dept.ImagePath);
            }

            return true;
        }

        public async Task<bool> UpdateAsync(int id, UpdateDepartmentRequest request)
        {
            var dept = await _context.Departments.FindAsync(id);
            if (dept == null) return false;

            // обновление текста
            if (!string.IsNullOrWhiteSpace(request.Name))
                dept.Name = request.Name;

            if (request.Description != null)
                dept.Description = request.Description;

            string? oldImagePath = null;
            string? newImagePath = null;

            if (request.Image != null)
            {
                oldImagePath = dept.ImagePath;
                newImagePath = await _fileService.SaveFileAsync(
                    request.Image,
                    "departments/images");

                try
                {
                    var fullPath = Path.Combine(
                        Directory.GetCurrentDirectory(),
                        "wwwroot",
                        "departments",
                        "images",
                        newImagePath);

                    await _imageProcessor.SaveAsThumbnailAsync(
                        request.Image,
                        fullPath,
                        200,
                        200);
                }
                catch
                {
                    await _fileService.DeleteFileAsync("departments/images", newImagePath);
                    throw;
                }

                dept.ImagePath = newImagePath;
            }

            try
            {
                await _context.SaveChangesAsync();
            }
            catch
            {
                if (newImagePath != null)
                    await _fileService.DeleteFileAsync("departments/images", newImagePath);
                throw;
            }

            if (oldImagePath != null)
                await _fileService.DeleteFileAsync("departments/images", oldImagePath);

            return true;
        }

        public async Task<Department?> GetByIdAsync(int id)
        {
            return await _context.Departments.FindAsync(id);
        }
    }
}