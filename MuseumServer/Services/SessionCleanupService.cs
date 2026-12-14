using Microsoft.Extensions.Hosting;

namespace MuseumServer.Services
{
    public class SessionCleanupService : BackgroundService
    {
        private readonly SessionService _sessionService;
        private readonly ILogger<SessionCleanupService> _logger;

        public SessionCleanupService(
            SessionService sessionService,
            ILogger<SessionCleanupService> logger)
        {
            _sessionService = sessionService;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    _sessionService.CleanupOldSessions();
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Не удалось очистить просроченные сессии. Следующая попытка будет выполнена по расписанию.");
                }

                try
                {
                    await Task.Delay(TimeSpan.FromMinutes(24), stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
            }
        }
    }
}
