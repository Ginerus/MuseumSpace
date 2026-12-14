using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace MuseumClient.Views.Details
{
    /// <summary>
    /// Логика взаимодействия для ExhibitViewerView.xaml
    /// </summary>
    public partial class ExhibitViewerView : UserControl
    {
        public ExhibitViewerView()
        {
            InitializeComponent();
        }

        private void ExhibitImage_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (ExhibitImage.Source is not BitmapSource image)
                return;

            var fullScreenWindow = new Window
            {
                Title = "Изображение экспоната",
                WindowStyle = WindowStyle.None,
                WindowState = WindowState.Maximized,
                ResizeMode = ResizeMode.NoResize,
                Background = Brushes.Black,
                ShowInTaskbar = false,
                Owner = Window.GetWindow(this),
                Content = CreateFullScreenContent(image)
            };

            fullScreenWindow.KeyDown += (_, args) =>
            {
                if (args.Key == Key.Escape)
                    fullScreenWindow.Close();
            };

            fullScreenWindow.ShowDialog();
            e.Handled = true;
        }

        private static UIElement CreateFullScreenContent(ImageSource image)
        {
            var grid = new Grid();

            grid.Children.Add(new Image
            {
                Source = image,
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch
            });

            var closeButton = new Button
            {
                Content = "✕",
                Width = 42,
                Height = 42,
                FontSize = 20,
                Foreground = Brushes.White,
                Background = new SolidColorBrush(Color.FromArgb(150, 45, 45, 45)),
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(20)
            };

            closeButton.Click += (sender, args) =>
                Window.GetWindow(grid)?.Close();

            grid.Children.Add(closeButton);

            return grid;
        }
    }
}
