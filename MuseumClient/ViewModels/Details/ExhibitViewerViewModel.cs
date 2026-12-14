using Microsoft.Win32;
using MuseumClient.Models;
using MuseumClient.Commands;
using MuseumClient.Services;
using System;
using System.ComponentModel;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;

namespace MuseumClient.ViewModels.Details
{
    public class ExhibitViewerViewModel : INotifyPropertyChanged, IDisposable
    {
        private readonly ApiService _apiService;
        private readonly AuthService _auth;
        private readonly int _id;

        public ExhibitViewerViewModel(int exhibitId)
        {
            _id = exhibitId;
            ToggleCinemaCommand = new RelayCommand(_ =>
            {
                IsCinemaMode = !IsCinemaMode;
                return Task.CompletedTask;
            });

            _apiService = new ApiService(
                new ConfigService().Server,
                AuthService.Instance());

            DownloadReportCommand = new RelayCommand(async _ => await DownloadReportAsync());

            _auth = AuthService.Instance();
            CanEdit = _auth.IsAdmin;

            _auth.AuthChanged += OnAuthChanged;

            _ = InitializeAsync();
        }

        private void OnAuthChanged()
        {
            CanEdit = AuthService.Instance().IsAdmin;
        }

        private bool _canEdit;
        public bool CanEdit
        {
            get => _canEdit;
            set
            {
                _canEdit = value;
                OnPropertyChanged(nameof(CanEdit));
            }
        }

        private bool _isCinemaMode;
        public bool IsCinemaMode
        {
            get => _isCinemaMode;
            set
            {
                if (_isCinemaMode == value)
                    return;

                _isCinemaMode = value;
                OnPropertyChanged(nameof(IsCinemaMode));
            }
        }

        public RelayCommand ToggleCinemaCommand { get; }
        public RelayCommand DownloadReportCommand { get; }

        private bool _isDownloadingReport;
        public bool IsDownloadingReport
        {
            get => _isDownloadingReport;
            set
            {
                _isDownloadingReport = value;
                OnPropertyChanged(nameof(IsDownloadingReport));
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        private void OnPropertyChanged(string propertyName)
            => PropertyChanged?.Invoke(this,
                new PropertyChangedEventArgs(propertyName));

        private bool _isLoading;
        public bool IsLoading
        {
            get => _isLoading;
            set
            {
                _isLoading = value;
                OnPropertyChanged(nameof(IsLoading));
            }
        }

        private string _name = "";
        public string Name
        {
            get => _name;
            set
            {
                _name = value;
                OnPropertyChanged(nameof(Name));
            }
        }

        private string _description = "";
        public string Description
        {
            get => _description;
            set
            {
                _description = value;
                OnPropertyChanged(nameof(Description));
            }
        }

        private string _materials = "";
        public string Materials
        {
            get => _materials;
            set
            {
                _materials = value;
                OnPropertyChanged(nameof(Materials));
            }
        }

        private string _departmentName = "";
        public string DepartmentName
        {
            get => _departmentName;
            set
            {
                _departmentName = value;
                OnPropertyChanged(nameof(DepartmentName));
            }
        }

        private bool _isPermanent;
        public bool IsPermanent
        {
            get => _isPermanent;
            set
            {
                _isPermanent = value;
                OnPropertyChanged(nameof(IsPermanent));
                OnPropertyChanged(nameof(StorageType));
            }
        }

        public string StorageType =>
            IsPermanent
                ? "Постоянное"
                : "Временное";

        private BitmapImage? _image;
        public BitmapImage? Image
        {
            get => _image;
            set
            {
                _image = value;
                OnPropertyChanged(nameof(Image));
            }
        }

        private async Task InitializeAsync()
        {
            try
            {
                IsLoading = true;

                await LoadMetadataAsync();
                await LoadImageAsync();
            }
            catch (Exception ex)
            {
                InfoService.Show($"Ошибка загрузки экспоната:\n{ex.Message}");
            }
            finally
            {
                IsLoading = false;
            }
        }

        public void Dispose()
        {
            _auth.AuthChanged -= OnAuthChanged;
        }

        private async Task DownloadReportAsync()
        {
            if (IsDownloadingReport)
                return;

            var safeName = string.IsNullOrWhiteSpace(Name) ? $"exhibit_{_id}" : Name;
            foreach (var invalidChar in Path.GetInvalidFileNameChars())
                safeName = safeName.Replace(invalidChar, '_');

            var dialog = new SaveFileDialog
            {
                FileName = $"{safeName}_отчёт.pdf",
                Filter = "PDF документ (*.pdf)|*.pdf|Все файлы (*.*)|*.*",
                DefaultExt = ".pdf",
                AddExtension = true
            };

            if (dialog.ShowDialog() != true)
                return;

            try
            {
                IsDownloadingReport = true;

                var bytes = await _apiService.GetBytesAsync($"Exhibit/report/{_id}");
                await File.WriteAllBytesAsync(dialog.FileName, bytes);

                InfoService.Show("PDF-отчёт успешно сохранён.");
            }
            catch (Exception ex)
            {
                InfoService.Show($"Ошибка скачивания отчёта:\n{ex.Message}");
            }
            finally
            {
                IsDownloadingReport = false;
            }
        }

        private async Task LoadMetadataAsync()
        {
            var response =
                await _apiService.GetAsync<ExhibitResponse>(
                    $"Exhibit/{_id}");

            if (response?.Data == null)
                return;

            Name = response.Data.Name;
            Description = response.Data.Description;
            Materials = response.Data.Materials;
            DepartmentName = response.Data.DepartmentName;
            IsPermanent = response.Data.IsPermanent;
        }

        private async Task LoadImageAsync()
        {
            try
            {
                var bytes =
                    await _apiService.GetBytesAsync(
                        $"Exhibit/image/{_id}");

                var image = new BitmapImage();

                using var ms = new MemoryStream(bytes);

                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.StreamSource = ms;
                image.EndInit();
                image.Freeze();

                Image = image;
            }
            catch
            {
                // позже можно поставить placeholder
            }
        }
    }
}