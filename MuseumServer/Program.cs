using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.FileProviders;
using Microsoft.EntityFrameworkCore;
using MuseumServer.Data;
using MuseumServer.Services;
using MuseumServer.Components;
using MuseumServer.Web;


namespace MuseumServer
{
    public class Program
    {
        public static async Task Main(string[] args)
        {
            QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
            QuestPDF.Settings.UseEnvironmentFonts = true;

            var builder = WebApplication.CreateBuilder(args);

            var syncfusionLicenseKey = builder.Configuration["Syncfusion:LicenseKey"]
                ?? Environment.GetEnvironmentVariable("SYNCFUSION_LICENSE_KEY");
            if (!string.IsNullOrWhiteSpace(syncfusionLicenseKey))
                Syncfusion.Licensing.SyncfusionLicenseProvider.RegisterLicense(syncfusionLicenseKey);

            builder.WebHost.ConfigureKestrel(options =>
            {
                options.Limits.MaxRequestBodySize = 500 * 1024 * 1024;
            });

            // DbContext
            builder.Services.AddDbContextFactory<MuseumContext>(options =>
                options.UseSqlServer(builder.Configuration.GetConnectionString("MuseumDb")));

            // Add services
            builder.Services.AddSingleton<SessionService>();
            builder.Services.AddHostedService<SessionCleanupService>();
            builder.Services.AddSingleton<BackupService>();
            builder.Services.AddHostedService<BackupSchedulerService>();

            builder.Services.AddScoped<ExhibitService>();
            builder.Services.AddScoped<DocumentService>();
            builder.Services.AddScoped<MediaFileService>();
            builder.Services.AddScoped<DepartmentService>();
            builder.Services.AddScoped<MuseumInfoService>();
            builder.Services.AddScoped<IFileService, FileService>();
            builder.Services.AddScoped<ImageProcessor>();
            builder.Services.AddScoped<VideoProcessor>();
            builder.Services.AddSingleton<VideoProcessingQueue>();
            builder.Services.AddHostedService<VideoProcessingBackgroundService>();
            builder.Services.AddSingleton<LoggingService>();
            builder.Services.AddScoped<ReportService>();

            builder.Services.Configure<FormOptions>(options =>
            {
                options.MultipartBodyLengthLimit = 500 * 1024 * 1024;
            });

            builder.Services.AddControllers();

            // Встроенный веб-клиент Blazor Server
            builder.Services.AddRazorComponents()
                .AddInteractiveServerComponents();
            builder.Services.AddHttpContextAccessor();
            builder.Services.AddScoped<WebSession>();
            builder.Services.AddHttpClient<WebApiClient>();
            builder.Services.AddEndpointsApiExplorer();
            builder.Services.AddSwaggerGen();

            builder.Services.AddCors(options =>
            {
                options.AddPolicy("AllowAll", policy =>
                {
                    policy.AllowAnyOrigin()
                          .AllowAnyHeader()
                          .AllowAnyMethod();
                });
            });

            var app = builder.Build();

            // Ожидаем БД до запуска API. Ожидание прерывается при штатной остановке сервера.
            var dbFactory = app.Services.GetRequiredService<IDbContextFactory<MuseumContext>>();
            var startupLogger = app.Services.GetRequiredService<ILogger<Program>>();
            using var startupCancellation = CancellationTokenSource.CreateLinkedTokenSource(app.Lifetime.ApplicationStopping);
            ConsoleCancelEventHandler cancelHandler = (_, eventArgs) =>
            {
                eventArgs.Cancel = true;
                startupCancellation.Cancel();
            };
            Console.CancelKeyPress += cancelHandler;
            AppDomain.CurrentDomain.ProcessExit += (_, _) => startupCancellation.Cancel();

            var stoppingToken = startupCancellation.Token;

            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await using var db = await dbFactory.CreateDbContextAsync(stoppingToken);

                    if (await db.Database.CanConnectAsync(stoppingToken))
                    {
                        startupLogger.LogInformation("Подключение к базе данных успешно.");
                        break;
                    }

                    startupLogger.LogWarning("База данных пока недоступна. Повторная проверка через 30 секунд.");
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception ex)
                {
                    startupLogger.LogWarning(ex, "Не удалось подключиться к базе данных. Повторная попытка через 30 секунд.");
                }

                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    return;
                }
            }

            if (stoppingToken.IsCancellationRequested)
                return;

            // Ищем wwwroot рядом с опубликованным exe и в ContentRoot.
            // При запуске из Visual Studio эти каталоги могут различаться.
            var webRootCandidates = new[]
            {
                Path.Combine(AppContext.BaseDirectory, "wwwroot"),
                Path.Combine(app.Environment.ContentRootPath, "wwwroot"),
                app.Environment.WebRootPath
            }
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Select(Path.GetFullPath)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

            var webRootPath = webRootCandidates.FirstOrDefault(path =>
                File.Exists(Path.Combine(path, "webclient.js")) &&
                File.Exists(Path.Combine(path, "webclient.css")));

            if (webRootPath is not null)
            {
                startupLogger.LogInformation("Статические файлы сервера загружаются из: {WebRootPath}", webRootPath);
                app.UseStaticFiles(new StaticFileOptions
                {
                    // Сохраняем стандартный провайдер ASP.NET Core: он также
                    // содержит статические ресурсы SDK, включая модуль Blazor Hot Reload.
                    FileProvider = new CompositeFileProvider(
                        new PhysicalFileProvider(webRootPath),
                        app.Environment.WebRootFileProvider)
                });
            }
            else
            {
                startupLogger.LogCritical(
                    "Не найдены обязательные статические файлы webclient.js и webclient.css. Проверены каталоги: {WebRootCandidates}",
                    string.Join("; ", webRootCandidates));
            }

            app.UseSwagger();
            app.UseSwaggerUI();

            app.UseCors("AllowAll");

            app.MapControllers();
            app.UseAntiforgery();
            app.MapRazorComponents<App>()
                .AddInteractiveServerRenderMode();

            await app.RunAsync();
        }
    }
}
