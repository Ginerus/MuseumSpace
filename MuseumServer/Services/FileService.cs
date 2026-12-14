using Microsoft.AspNetCore.Http;
using MuseumServer.Services.Base;

namespace MuseumServer.Services
{
    public class FileService : FileServiceBase, IFileService
    {
        private readonly string _rootPath;

        public FileService(IWebHostEnvironment env)
        {
            _rootPath = Path.GetFullPath(env.WebRootPath);
        }

        public async Task<string> SaveFileAsync(IFormFile file, string folder)
        {
            if (file == null || file.Length == 0)
                throw new ArgumentException("File is empty");

            var folderPath = GetSafePath(folder);
            Directory.CreateDirectory(folderPath);

            var ext = Path.GetExtension(file.FileName).ToLowerInvariant();

            var fileName = GenerateFileName(ext);
            fileName = EnsureUniqueFileName(folderPath, fileName);

            var fullPath = Path.GetFullPath(Path.Combine(folderPath, fileName));

            if (!IsWithinRoot(fullPath))
                throw new InvalidOperationException("Invalid file path");

            await SaveToDiskAsync(fullPath, file);

            return fileName;
        }

        private string GetSafePath(string relativePath)
        {
            var fullPath = Path.GetFullPath(Path.Combine(_rootPath, relativePath));
            if (!IsWithinRoot(fullPath) && !string.Equals(fullPath, _rootPath, GetPathComparison()))
                throw new InvalidOperationException("Invalid file path");

            return fullPath;
        }

        private bool IsWithinRoot(string fullPath)
        {
            var relativePath = Path.GetRelativePath(_rootPath, fullPath);
            return !Path.IsPathRooted(relativePath) &&
                   relativePath != ".." &&
                   !relativePath.StartsWith(".." + Path.DirectorySeparatorChar, GetPathComparison()) &&
                   !relativePath.StartsWith(".." + Path.AltDirectorySeparatorChar, GetPathComparison());
        }

        private static StringComparison GetPathComparison()
            => OperatingSystem.IsWindows()
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;

        public Task<bool> DeleteFileAsync(string folder, string fileName)
        {
            if (string.IsNullOrWhiteSpace(fileName) || fileName != Path.GetFileName(fileName))
                return Task.FromResult(false);

            var folderPath = GetSafePath(folder);
            var fullPath = Path.GetFullPath(Path.Combine(folderPath, fileName));

            if (!IsWithinRoot(fullPath))
                return Task.FromResult(false);

            if (!File.Exists(fullPath))
                return Task.FromResult(false);

            File.Delete(fullPath);
            return Task.FromResult(true);
        }
    }
}