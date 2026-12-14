using Microsoft.Extensions.Hosting;

namespace MuseumServer.Services
{
    public class BackupSchedulerService : BackgroundService
    {
        private readonly BackupService _backupService;
        private readonly ILogger<BackupSchedulerService> _logger;

        public BackupSchedulerService(
            BackupService backupService,
            ILogger<BackupSchedulerService> logger)
        {
            _backupService = backupService;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await _backupService.RunScheduledTickAsync(stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Ошибка выполнения планового резервного копирования. Следующая проверка будет выполнена по расписанию.");
                }

                try
                {
                    await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
            }
        }
    }
}
