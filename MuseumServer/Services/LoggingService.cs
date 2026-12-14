using Microsoft.EntityFrameworkCore;
using MuseumServer.Data;
using MuseumServer.Models;

namespace MuseumServer.Services
{
    public class LoggingService
    {
        private readonly IDbContextFactory<MuseumContext> _dbFactory;
        private readonly ILogger<LoggingService> _logger;

        public LoggingService(
            IDbContextFactory<MuseumContext> dbFactory,
            ILogger<LoggingService> logger)
        {
            _dbFactory = dbFactory;
            _logger = logger;
        }

        public async Task LogAsync(
            string userType,
            string action,
            string? entityType = null,
            string? entityName = null)
        {
            try
            {
                using var db = _dbFactory.CreateDbContext();

                db.Logs.Add(new LogEntry
                {
                    UserType = userType,
                    Action = action,
                    EntityType = entityType,
                    EntityName = entityName,
                    Timestamp = DateTime.UtcNow
                });

                await db.SaveChangesAsync();
            }
            catch (Exception ex)
            {
                // Сбой журнала не должен отменять основную операцию, но должен быть виден оператору.
                _logger.LogError(ex, "Не удалось записать действие в журнал. Action: {Action}, EntityType: {EntityType}", action, entityType);
            }
        }

        public async Task<List<LogEntry>> GetAllAsync()
        {
            using var db = _dbFactory.CreateDbContext();

            return await db.Logs
                .OrderByDescending(l => l.Timestamp)
                .ToListAsync();
        }
    }
}