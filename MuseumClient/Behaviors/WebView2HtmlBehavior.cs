using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Microsoft.Xaml.Behaviors;
using MuseumClient.Services;
using MuseumClient.ViewModels.Details;
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;

namespace MuseumClient.Behaviors
{
    public class WebView2HtmlBehavior : Behavior<WebView2>
    {
        public static readonly DependencyProperty HtmlPathProperty =
            DependencyProperty.Register(
                nameof(HtmlPath),
                typeof(string),
                typeof(WebView2HtmlBehavior),
                new PropertyMetadata(null, OnHtmlPathChanged));

        private DocumentViewerViewModel? _viewModel;
        private bool _presentationPageReady;
        private byte[]? _lastSentBytes;
        private string? _presentationFolder;
        private Window? _window;
        private WindowStyle _oldWindowStyle;
        private WindowState _oldWindowState;
        private ResizeMode _oldResizeMode;
        private bool _oldTopmost;
        private double _oldLeft;
        private double _oldTop;
        private double _oldWidth;
        private double _oldHeight;

        private const uint MonitorDefaultToNearest = 2;
        private const uint SwpShowWindow = 0x0040;
        private const uint SwpFrameChanged = 0x0020;
        private static readonly IntPtr HwndTopmost = new(-1);

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRect
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MonitorInfo
        {
            public int Size;
            public NativeRect Monitor;
            public NativeRect Work;
            public uint Flags;
        }

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetWindowPos(
            IntPtr hwnd, IntPtr insertAfter, int x, int y, int width, int height, uint flags);

        public string HtmlPath
        {
            get => (string)GetValue(HtmlPathProperty);
            set => SetValue(HtmlPathProperty, value);
        }

        protected override async void OnAttached()
        {
            base.OnAttached();

            try
            {
                var environment = await WebView2EnvironmentService.CreateAsync();
                await AssociatedObject.EnsureCoreWebView2Async(environment);

                _viewModel = AssociatedObject.DataContext as DocumentViewerViewModel;
                if (_viewModel != null)
                {
                    _viewModel.PropertyChanged += ViewModel_PropertyChanged;
                    if (_viewModel.IsPresentation)
                        await NavigatePresentationAsync();
                    else
                        Navigate();
                }
                else
                {
                    Navigate();
                }

                AssociatedObject.CoreWebView2.WebMessageReceived += CoreWebView2_WebMessageReceived;
                AssociatedObject.CoreWebView2.NavigationCompleted += CoreWebView2_NavigationCompleted;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"WebView2 initialization failed: {ex}");
            }
        }

        private static void OnHtmlPathChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            ((WebView2HtmlBehavior)d).Navigate();
        }

        private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (_viewModel == null)
                return;

            if (e.PropertyName == nameof(DocumentViewerViewModel.IsPresentation) && _viewModel.IsPresentation)
            {
                _ = NavigatePresentationAsync();
            }
            else if (e.PropertyName == nameof(DocumentViewerViewModel.PresentationBytes))
            {
                SendPresentation();
            }
        }

        private async Task NavigatePresentationAsync()
        {
            if (AssociatedObject?.CoreWebView2 == null || _presentationFolder != null)
                return;

            _presentationFolder = Path.Combine(Path.GetTempPath(), "MuseumSpace", "PresentationViewer");
            Directory.CreateDirectory(_presentationFolder);

            using var resource = Assembly.GetExecutingAssembly().GetManifestResourceStream("presentation.html")
                ?? throw new InvalidOperationException("Presentation viewer resource was not found.");

            var pagePath = Path.Combine(_presentationFolder, "presentation.html");
            using (var file = File.Create(pagePath))
                await resource.CopyToAsync(file);

            AssociatedObject.CoreWebView2.SetVirtualHostNameToFolderMapping(
                "museumspace.local",
                _presentationFolder,
                CoreWebView2HostResourceAccessKind.Allow);

            AssociatedObject.CoreWebView2.Navigate("https://museumspace.local/presentation.html");
        }

        private void CoreWebView2_NavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
        {
            if (AssociatedObject.Source?.Host == "museumspace.local")
            {
                _presentationPageReady = e.IsSuccess;
                if (e.IsSuccess)
                    SendPresentation();
            }
        }

        private void SendPresentation()
        {
            if (!_presentationPageReady || _viewModel?.PresentationBytes == null ||
                ReferenceEquals(_lastSentBytes, _viewModel.PresentationBytes))
                return;

            _lastSentBytes = _viewModel.PresentationBytes;
            var message = JsonSerializer.Serialize(new
            {
                type = "load",
                base64 = Convert.ToBase64String(_lastSentBytes)
            });

            AssociatedObject.CoreWebView2.PostWebMessageAsJson(message);
        }

        private void CoreWebView2_WebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
        {
            var message = e.TryGetWebMessageAsString();
            if (message == "presentation:active")
                EnterPresentationMode();
            else if (message == "presentation:inactive")
                ExitPresentationMode();
            else if (message.StartsWith("presentation:link:", StringComparison.Ordinal))
                OpenPresentationLink(message.Substring("presentation:link:".Length));
        }

        private static void OpenPresentationLink(string target)
        {
            if (!Uri.TryCreate(target, UriKind.Absolute, out var uri) ||
                (uri.Scheme != Uri.UriSchemeHttp &&
                 uri.Scheme != Uri.UriSchemeHttps &&
                 uri.Scheme != Uri.UriSchemeMailto))
                return;

            try
            {
                Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Could not open presentation link: {ex}");
            }
        }

        private void EnterPresentationMode()
        {
            if (_viewModel == null)
                return;

            _viewModel.SetPresentationMode(true);
            _window = Window.GetWindow(AssociatedObject);
            if (_window == null || _window.WindowStyle == WindowStyle.None)
                return;

            _oldWindowStyle = _window.WindowStyle;
            _oldWindowState = _window.WindowState;
            _oldResizeMode = _window.ResizeMode;
            _oldTopmost = _window.Topmost;
            _oldLeft = _window.Left;
            _oldTop = _window.Top;
            _oldWidth = _window.Width;
            _oldHeight = _window.Height;

            _window.WindowStyle = WindowStyle.None;
            _window.ResizeMode = ResizeMode.NoResize;
            _window.WindowState = WindowState.Normal;
            _window.Topmost = true;

            _window.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_window == null)
                    return;

                var handle = new WindowInteropHelper(_window).Handle;
                var monitor = MonitorFromWindow(handle, MonitorDefaultToNearest);
                var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };

                if (monitor != IntPtr.Zero && GetMonitorInfo(monitor, ref info))
                {
                    SetWindowPos(
                        handle,
                        HwndTopmost,
                        info.Monitor.Left,
                        info.Monitor.Top,
                        info.Monitor.Right - info.Monitor.Left,
                        info.Monitor.Bottom - info.Monitor.Top,
                        SwpFrameChanged | SwpShowWindow);
                }
            }));
        }

        private void ExitPresentationMode()
        {
            _viewModel?.SetPresentationMode(false);
            if (_window == null)
                return;

            _window.Topmost = _oldTopmost;
            _window.WindowState = WindowState.Normal;
            _window.WindowStyle = _oldWindowStyle;
            _window.ResizeMode = _oldResizeMode;
            _window.Left = _oldLeft;
            _window.Top = _oldTop;
            _window.Width = _oldWidth;
            _window.Height = _oldHeight;
            _window.WindowState = _oldWindowState;
            _window = null;
        }

        private void Navigate()
        {
            if (AssociatedObject?.CoreWebView2 == null || _viewModel?.IsPresentation == true)
                return;

            if (!string.IsNullOrWhiteSpace(HtmlPath))
                AssociatedObject.CoreWebView2.Navigate(new Uri(HtmlPath).AbsoluteUri);
        }

        protected override void OnDetaching()
        {
            if (_viewModel != null)
            {
                _viewModel.PropertyChanged -= ViewModel_PropertyChanged;
                _viewModel.SetPresentationMode(false);
            }

            if (AssociatedObject?.CoreWebView2 != null)
            {
                AssociatedObject.CoreWebView2.WebMessageReceived -= CoreWebView2_WebMessageReceived;
                AssociatedObject.CoreWebView2.NavigationCompleted -= CoreWebView2_NavigationCompleted;
                AssociatedObject.CoreWebView2.ClearVirtualHostNameToFolderMapping("museumspace.local");
            }

            ExitPresentationMode();
            base.OnDetaching();
        }
    }
}