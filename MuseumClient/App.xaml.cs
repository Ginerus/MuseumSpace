using MuseumClient.Services;
using System;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

namespace MuseumClient
{
    public partial class App : Application
    {
        private static readonly object CrashLogLock = new();

        protected override void OnStartup(StartupEventArgs e)
        {
            var syncfusionLicenseKey = Environment.GetEnvironmentVariable(
                "MUSEUMSPACE_SYNCFUSION_LICENSE_KEY");

            if (!string.IsNullOrWhiteSpace(syncfusionLicenseKey))
            {
                Syncfusion.Licensing.SyncfusionLicenseProvider.RegisterLicense(syncfusionLicenseKey);
            }

            RegisterCrashHandlers();

            // Режим сохранения настроек от администратора
            if (e.Args.Length > 0 && e.Args[0] == "--save-settings")
            {
                SaveSettingsAsAdministrator(e.Args);
                Shutdown();
                return;
            }

            base.OnStartup(e);
        }

        private void RegisterCrashHandlers()
        {
            DispatcherUnhandledException += (_, e) =>
            {
                WriteCrashLog("DispatcherUnhandledException", e.Exception);
                // Не помечаем исключение обработанным: сохраняем исходное поведение приложения.
            };

            AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            {
                WriteCrashLog(
                    $"AppDomain.UnhandledException (IsTerminating: {e.IsTerminating})",
                    e.ExceptionObject);
            };

            TaskScheduler.UnobservedTaskException += (_, e) =>
            {
                WriteCrashLog("TaskScheduler.UnobservedTaskException", e.Exception);
                // Не вызываем SetObserved(), чтобы не менять поведение обработки ошибок.
            };
        }

        private static void WriteCrashLog(string source, object? exception)
        {
            try
            {
                string logDirectory = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "MuseumSpace",
                    "Logs");

                Directory.CreateDirectory(logDirectory);

                string logPath = Path.Combine(logDirectory, "crash.log");
                string details = exception is Exception ex
                    ? ex.ToString()
                    : exception?.ToString() ?? "Неизвестный объект исключения.";

                string entry =
                    $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] {source}{Environment.NewLine}" +
                    $"{details}{Environment.NewLine}" +
                    $"{new string('-', 80)}{Environment.NewLine}";

                lock (CrashLogLock)
                {
                    File.AppendAllText(logPath, entry, Encoding.UTF8);
                }
            }
            catch
            {
                // Ошибка записи диагностического журнала не должна вызывать новый сбой.
            }
        }

        private void SaveSettingsAsAdministrator(string[] args)
        {
            try
            {
                if (args.Length < 3)
                    return;

                string localUrl = Encoding.UTF8.GetString(
                    Convert.FromBase64String(args[1]));

                string remoteUrl = Encoding.UTF8.GetString(
                    Convert.FromBase64String(args[2]));

                var root = new JsonObject
                {
                    ["Server"] = new JsonObject
                    {
                        ["LocalUrl"] = localUrl,
                        ["RemoteUrl"] = remoteUrl
                    }
                };

                string path = Path.Combine(
                    AppContext.BaseDirectory,
                    "AppSettings.json");

                File.WriteAllText(
                    path,
                    root.ToJsonString(new JsonSerializerOptions
                    {
                        WriteIndented = true
                    }));
            }
            catch
            {
                // При необходимости здесь можно добавить логирование.
            }
        }
    }
}