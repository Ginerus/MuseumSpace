using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Microsoft.Xaml.Behaviors;
using MuseumClient.Services;
using MuseumClient.ViewModels.Details;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;

namespace MuseumClient.Behaviors
{
    /// <summary>
    /// Запускает веб-плеер (Assets/Player/player.html) в WebView2 и связывает его с VideoViewerViewModel:
    ///  - отдаёт плееру ссылку на видео, обложку, заголовок и громкость;
    ///  - принимает от плеера сообщения (готовность, громкость, «открыть во внешнем плеере»);
    ///  - переводит окно в полный экран, когда плеер просит о нём;
    ///  - при закрытии страницы останавливает воспроизведение и освобождает WebView2.
    /// </summary>
    public class WebView2VideoBehavior : Behavior<WebView2>
    {
        private static readonly Lazy<string> PlayerHtml = new(LoadPlayerHtml);

        private VideoViewerViewModel? _vm;
        private bool _pageReady;
        private string? _sentUrl;
        private bool _disposed;

        // Состояние окна до входа в полный экран. Окно запоминаем сразу: при уходе со страницы
        // элемент уже отсоединён от дерева, и Window.GetWindow вернул бы null.
        private bool _inFullscreen;
        private Window? _fullscreenWindow;
        private WindowState _savedState;
        private WindowStyle _savedStyle;
        private ResizeMode _savedResize;
        private bool _savedTopmost;

        protected override async void OnAttached()
        {
            base.OnAttached();

            // Белый фон под цвет карточки: скруглённые углы плеера сливаются с ней
            AssociatedObject.DefaultBackgroundColor = System.Drawing.Color.White;
            AssociatedObject.Unloaded += OnUnloaded;

            try
            {
                var environment = await WebView2EnvironmentService.CreateAsync();
                await AssociatedObject.EnsureCoreWebView2Async(environment);

                if (_disposed)
                    return;

                _vm = AssociatedObject.DataContext as VideoViewerViewModel;
                if (_vm != null)
                    _vm.PropertyChanged += OnVmPropertyChanged;

                ConfigureWebView(AssociatedObject.CoreWebView2);

                AssociatedObject.CoreWebView2.NavigateToString(PlayerHtml.Value);
            }
            catch (Exception ex)
            {
                if (!_disposed)
                    (AssociatedObject.DataContext as VideoViewerViewModel)?.ReportPlayerFailure(
                        "Не удалось запустить встроенный плеер. Проверьте, что на компьютере установлен " +
                        "Microsoft Edge WebView2 Runtime (он нужен и для просмотра документов).\n\n" + ex.Message);
            }
        }

        private void ConfigureWebView(CoreWebView2 core)
        {
            // Плеер — не браузер: без меню, подсказок, масштабирования и горячих клавиш браузера
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.AreBrowserAcceleratorKeysEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
            core.Settings.IsSwipeNavigationEnabled = false;

            core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
            core.WebResourceRequested += OnWebResourceRequested;
            core.WebMessageReceived += OnWebMessageReceived;
            core.ContainsFullScreenElementChanged += OnFullScreenChanged;
            core.ProcessFailed += OnProcessFailed;
            core.NewWindowRequested += OnNewWindowRequested;
        }

        private void OnWebResourceRequested(object? sender, CoreWebView2WebResourceRequestedEventArgs e)
        {
            try
            {
                var requestUri = new Uri(e.Request.Uri);
                var serverUri = new Uri(AuthService.Instance().BaseUrl);

                if (!string.Equals(requestUri.Scheme, serverUri.Scheme, StringComparison.OrdinalIgnoreCase) ||
                    !string.Equals(requestUri.Host, serverUri.Host, StringComparison.OrdinalIgnoreCase) ||
                    requestUri.Port != serverUri.Port)
                {
                    return;
                }

                var token = AuthService.Instance().CurrentToken;
                if (!string.IsNullOrWhiteSpace(token))
                    e.Request.Headers.SetHeader("token", token);
            }
            catch (UriFormatException)
            {
                // Не относящиеся к API запросы не требуют заголовка сессии.
            }
        }

        // ---------- Сообщения от плеера ----------

        private void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
        {
            try
            {
                using var doc = JsonDocument.Parse(e.TryGetWebMessageAsString());
                var root = doc.RootElement;

                switch (root.GetProperty("type").GetString())
                {
                    case "ready":
                        _pageReady = true;
                        TrySendLoad();
                        break;

                    case "volume":
                        VideoViewerViewModel.LastVolume = root.GetProperty("volume").GetDouble();
                        VideoViewerViewModel.LastMuted = root.GetProperty("muted").GetBoolean();
                        break;

                    case "external":
                        _vm?.OpenExternalCommand.Execute(null);
                        break;
                }
            }
            catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or ArgumentException)
            {
                // Чужое или повреждённое сообщение — игнорируем
            }
        }

        private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(VideoViewerViewModel.StreamUrl))
                TrySendLoad();
        }

        /// <summary>Отправляет плееру видео, когда готовы и страница плеера, и ссылка (порядок событий любой).</summary>
        private void TrySendLoad()
        {
            var core = AssociatedObject.CoreWebView2;

            if (_disposed || !_pageReady || _vm == null || core == null)
                return;

            if (string.IsNullOrEmpty(_vm.StreamUrl) || _vm.StreamUrl == _sentUrl)
                return;

            _sentUrl = _vm.StreamUrl;

            var message = JsonSerializer.Serialize(new
            {
                type = "load",
                src = _vm.StreamUrl,
                hlsSrc = _vm.HlsUrl,
                hlsToken = _vm.HlsToken,
                poster = _vm.PosterUrl,
                title = _vm.Title,
                volume = VideoViewerViewModel.LastVolume,
                muted = VideoViewerViewModel.LastMuted
            });

            core.PostWebMessageAsJson(message);

            // Фокус в плеер, чтобы пробел и стрелки работали сразу, без предварительного клика
            AssociatedObject.Focus();
        }

        // ---------- Устойчивость ----------

        private void OnProcessFailed(object? sender, CoreWebView2ProcessFailedEventArgs e)
        {
            if (_disposed)
                return;

            switch (e.ProcessFailedKind)
            {
                case CoreWebView2ProcessFailedKind.BrowserProcessExited:
                    _vm?.ReportPlayerFailure(
                        "Компонент WebView2 неожиданно завершил работу. Закройте страницу и откройте видео снова.");
                    break;

                case CoreWebView2ProcessFailedKind.RenderProcessExited:
                case CoreWebView2ProcessFailedKind.RenderProcessUnresponsive:
                    // Страница плеера «упала» — загружаем её заново, видео начнётся сначала
                    LeaveFullscreen();
                    _pageReady = false;
                    _sentUrl = null;
                    AssociatedObject.CoreWebView2.NavigateToString(PlayerHtml.Value);
                    break;
            }
        }

        private static void OnNewWindowRequested(object? sender, CoreWebView2NewWindowRequestedEventArgs e)
        {
            e.Handled = true; // плееру не нужны всплывающие окна
        }

        // ---------- Полный экран ----------

        private void OnFullScreenChanged(object? sender, object e)
        {
            var window = Window.GetWindow(AssociatedObject);
            if (window == null || _disposed)
                return;

            if (AssociatedObject.CoreWebView2.ContainsFullScreenElement)
                EnterFullscreen(window);
            else
                LeaveFullscreen();
        }

        private void EnterFullscreen(Window window)
        {
            if (_inFullscreen)
                return;

            _inFullscreen = true;
            _fullscreenWindow = window;

            _savedState = window.WindowState;
            _savedStyle = window.WindowStyle;
            _savedResize = window.ResizeMode;
            _savedTopmost = window.Topmost;

            if (_vm != null)
                _vm.IsCinemaMode = true; // прячет заголовок, описание и боковое меню

            // Сначала в обычное состояние, иначе окно без рамки не закроет панель задач
            window.WindowState = WindowState.Normal;
            window.WindowStyle = WindowStyle.None;
            window.ResizeMode = ResizeMode.NoResize;
            window.Topmost = true;
            window.WindowState = WindowState.Maximized;
        }

        private void LeaveFullscreen()
        {
            if (!_inFullscreen)
                return;

            _inFullscreen = false;

            if (_vm != null)
                _vm.IsCinemaMode = false;

            var window = _fullscreenWindow;
            _fullscreenWindow = null;

            if (window == null)
                return;

            window.Topmost = _savedTopmost;
            window.WindowStyle = _savedStyle;
            window.ResizeMode = _savedResize;
            window.WindowState = _savedState;
        }

        // ---------- Закрытие страницы ----------

        private void OnUnloaded(object sender, RoutedEventArgs e) => Cleanup();

        protected override void OnDetaching()
        {
            Cleanup();
            base.OnDetaching();
        }

        private void Cleanup()
        {
            if (_disposed)
                return;

            _disposed = true;

            if (_vm != null)
                _vm.PropertyChanged -= OnVmPropertyChanged;

            AssociatedObject.Unloaded -= OnUnloaded;

            // Из полноэкранного режима выходим до уничтожения окна плеера
            LeaveFullscreen();

            try
            {
                var core = AssociatedObject.CoreWebView2;
                if (core != null)
                {
                    core.WebResourceRequested -= OnWebResourceRequested;
                    core.WebMessageReceived -= OnWebMessageReceived;
                    core.ContainsFullScreenElementChanged -= OnFullScreenChanged;
                    core.ProcessFailed -= OnProcessFailed;
                    core.NewWindowRequested -= OnNewWindowRequested;

                    // Пустая страница останавливает звук и видео сразу, не дожидаясь сборщика мусора
                    core.Navigate("about:blank");
                }

                AssociatedObject.Dispose();
            }
            catch
            {
                // WebView2 уже уничтожен вместе с окном — это нормально
            }
        }

        private static string LoadPlayerHtml()
        {
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("player.html")
                ?? throw new InvalidOperationException("В программе нет ресурса плеера (player.html).");

            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
    }
}
