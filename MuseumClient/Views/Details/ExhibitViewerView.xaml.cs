using MuseumClient.ViewModels.Details;
using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace MuseumClient.Views.Details
{
    /// <summary>
    /// Просмотр изображения экспоната с масштабированием и полноэкранным режимом.
    /// </summary>
    public partial class ExhibitViewerView : UserControl
    {
        private ExhibitViewerViewModel? _viewModel;
        private Window? _fullscreenWindow;
        private WindowState _savedState;
        private WindowStyle _savedStyle;
        private ResizeMode _savedResize;
        private bool _savedTopmost;
        private double _scale = 1.0;

        public ExhibitViewerView()
        {
            InitializeComponent();

            DataContextChanged += OnDataContextChanged;
            Loaded += (_, _) => Focus();
            Unloaded += (_, _) => LeaveFullscreen();
        }

        private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (_viewModel != null)
                _viewModel.PropertyChanged -= OnViewModelPropertyChanged;

            _viewModel = e.NewValue as ExhibitViewerViewModel;

            if (_viewModel != null)
                _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        }

        private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName != nameof(ExhibitViewerViewModel.IsCinemaMode))
                return;

            if (_viewModel?.IsCinemaMode == true)
                EnterFullscreen();
            else
                LeaveFullscreen();
        }

        private void EnterFullscreen()
        {
            if (_fullscreenWindow != null)
                return;

            var window = Window.GetWindow(this);
            if (window == null)
                return;

            _fullscreenWindow = window;
            _savedState = window.WindowState;
            _savedStyle = window.WindowStyle;
            _savedResize = window.ResizeMode;
            _savedTopmost = window.Topmost;

            window.WindowState = WindowState.Normal;
            window.WindowStyle = WindowStyle.None;
            window.ResizeMode = ResizeMode.NoResize;
            window.Topmost = true;
            window.WindowState = WindowState.Maximized;

            Focus();
        }

        private void LeaveFullscreen()
        {
            var window = _fullscreenWindow;
            _fullscreenWindow = null;

            if (_viewModel?.IsCinemaMode == true)
                _viewModel.IsCinemaMode = false;

            if (window == null)
                return;

            window.Topmost = _savedTopmost;
            window.WindowStyle = _savedStyle;
            window.ResizeMode = _savedResize;
            window.WindowState = _savedState;
        }

        private void ExhibitImage_MouseWheel(object sender, MouseWheelEventArgs e)
        {
            SetScale(_scale * (e.Delta > 0 ? 1.2 : 1 / 1.2));
            e.Handled = true;
        }

        private void SetScale(double value)
        {
            _scale = Math.Clamp(value, 0.25, 10.0);
            ImageScale.ScaleX = _scale;
            ImageScale.ScaleY = _scale;
            ZoomText.Text = $"{Math.Round(_scale * 100)}%";
        }

        private void ZoomIn_Click(object sender, RoutedEventArgs e) => SetScale(_scale * 1.25);
        private void ZoomOut_Click(object sender, RoutedEventArgs e) => SetScale(_scale / 1.25);
        private void Fit_Click(object sender, RoutedEventArgs e) => SetScale(1.0);
        private void ActualSize_Click(object sender, RoutedEventArgs e) => SetScale(1.0);

        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            base.OnPreviewKeyDown(e);

            if (_viewModel == null)
                return;

            if (e.Key == Key.Escape && _viewModel.IsCinemaMode)
            {
                _viewModel.IsCinemaMode = false;
                e.Handled = true;
            }
            else if (e.Key == Key.F || e.Key == Key.F11)
            {
                _viewModel.IsCinemaMode = !_viewModel.IsCinemaMode;
                e.Handled = true;
            }
        }
    }
}
