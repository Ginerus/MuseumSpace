using MuseumClient.Commands;
using MuseumClient.Models;
using MuseumClient.Services;
using MuseumClient.ViewModels;
using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Threading;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace MuseumClient.ViewModels.Details
{
    public class DepartmentCatalogViewModel : INotifyPropertyChanged, IDisposable
    {
        private readonly ApiService _apiService;
        private readonly ContentHubViewModel _hub;
        private readonly DispatcherTimer _videoProcessingTimer;
        private bool _isRefreshingVideoStatus;

        public int DepartmentId { get; }
        public string DepartmentName { get; }

        // Отфильтрованные коллекции по отделу
        public ObservableCollection<ExhibitDto> Exhibits { get; } = new();
        public ObservableCollection<DocumentDto> Articles { get; } = new();

        public ObservableCollection<MediaFileDto> Images { get; } = new();
        public ObservableCollection<MediaFileDto> Videos { get; } = new();

        public CatalogPagination ExhibitsPagination { get; }
        public CatalogPagination ArticlesPagination { get; }
        public CatalogPagination ImagesPagination { get; }
        public CatalogPagination VideosPagination { get; }

        private int _loadAllRequestId;
        private int _exhibitsRequestId;
        private int _articlesRequestId;
        private int _imagesRequestId;
        private int _videosRequestId;
        private bool _isLoading;
        public bool IsLoading
        {
            get => _isLoading;
            set { _isLoading = value; OnPropertyChanged(nameof(IsLoading)); }
        }

        private string _selectedSection = "All";
        public string SelectedSection
        {
            get => _selectedSection;
            set { _selectedSection = value; OnPropertyChanged(nameof(SelectedSection)); }
        }

        public RelayCommand LoadCommand { get; }
        public RelayCommand SelectSectionCommand { get; }
        public RelayCommand OpenExhibitCommand { get; }
        public RelayCommand OpenArticleCommand { get; }
        public RelayCommand OpenImageCommand { get; }
        public RelayCommand OpenVideoCommand { get; }

        public DepartmentCatalogViewModel(ContentHubViewModel hub, int departmentId, string departmentName)
        {
            _hub = hub;
            DepartmentId = departmentId;
            DepartmentName = departmentName;

            var config = new ConfigService().Server;
            _apiService = new ApiService(config, AuthService.Instance());

            _videoProcessingTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(3)
            };
            _videoProcessingTimer.Tick += OnVideoProcessingTimerTick;

            ExhibitsPagination = new CatalogPagination(async page => await LoadExhibitsAsync(page));
            ArticlesPagination = new CatalogPagination(async page => await LoadArticlesAsync(page));
            ImagesPagination = new CatalogPagination(async page => await LoadMediaAsync(page, "image"));
            VideosPagination = new CatalogPagination(async page => await LoadMediaAsync(page, "video"));

            LoadCommand = new RelayCommand(async _ => await LoadAllAsync());

            SelectSectionCommand = new RelayCommand(param =>
            {
                if (param is string section)
                    SelectedSection = section;

                return Task.CompletedTask;
            });

            OpenExhibitCommand = new RelayCommand(param =>
            {
                if (param is ExhibitDto exhibit)
                    _hub.ShowExhibit(exhibit.ExhibitId);

                return Task.CompletedTask;
            });

            OpenArticleCommand = new RelayCommand(param =>
            {
                if (param is DocumentDto doc)
                    _hub.ShowDocument(doc.DocumentId, doc.FileType);

                return Task.CompletedTask;
            });

            OpenImageCommand = new RelayCommand(param =>
            {
                if (param is MediaFileDto media)
                    _hub.ShowIllustration(media.MediaFileId);

                return Task.CompletedTask;
            });

            OpenVideoCommand = new RelayCommand(param =>
            {
                if (param is MediaFileDto media && !media.IsProcessing)
                    _hub.ShowVideo(media.MediaFileId);

                return Task.CompletedTask;
            });
        }

        public async Task LoadAllAsync()
        {
            var requestId = Interlocked.Increment(ref _loadAllRequestId);
            try
            {
                IsLoading = true;

                await Task.WhenAll(
                    LoadExhibitsAsync(),
                    LoadArticlesAsync(),
                    LoadMediaAsync(1, "image"),
                    LoadMediaAsync(1, "video")
                );
            }
            catch (Exception ex)
            {
                if (requestId == Volatile.Read(ref _loadAllRequestId))
                    InfoService.Show($"Ошибка загрузки каталога отдела: {ex.Message}");
            }
            finally
            {
                if (requestId == Volatile.Read(ref _loadAllRequestId))
                    IsLoading = false;
            }
        }

        private async Task LoadExhibitsAsync(int page = 1)
        {
            var requestId = Interlocked.Increment(ref _exhibitsRequestId);
            var response = await _apiService.GetAsync<ExhibitsResponse>(
                $"Exhibit?page={page}&pageSize=30&departmentId={DepartmentId}");

            if (requestId != Volatile.Read(ref _exhibitsRequestId))
                return;

            if (response != null && response.TotalPages > 0 && page > response.TotalPages)
            {
                await LoadExhibitsAsync(response.TotalPages);
                return;
            }

            Exhibits.Clear();
            if (response?.Data != null)
            {
                foreach (var exhibit in response.Data)
                    Exhibits.Add(exhibit);
                ExhibitsPagination.Update(response.TotalPages == 0 ? 1 : response.Page, response.TotalPages, response.TotalCount);
            }

            _ = LoadThumbnailsAsync(Exhibits, e => e.ExhibitId, (e, img) => e.ThumbnailImage = img,
                id => $"Exhibit/thumbnail/{id}");
        }

        private async Task LoadArticlesAsync(int page = 1)
        {
            var requestId = Interlocked.Increment(ref _articlesRequestId);
            var response = await _apiService.GetAsync<DocumentsResponse>(
                $"Document?page={page}&pageSize=30&departmentId={DepartmentId}");

            if (requestId != Volatile.Read(ref _articlesRequestId))
                return;

            if (response != null && response.TotalPages > 0 && page > response.TotalPages)
            {
                await LoadArticlesAsync(response.TotalPages);
                return;
            }

            Articles.Clear();
            if (response?.Data != null)
            {
                foreach (var doc in response.Data)
                    Articles.Add(doc);
                ArticlesPagination.Update(response.TotalPages == 0 ? 1 : response.Page, response.TotalPages, response.TotalCount);
            }
        }

        private async Task LoadMediaAsync(int page = 1, string mediaType = "image")
        {
            var requestId = mediaType == "image"
                ? Interlocked.Increment(ref _imagesRequestId)
                : Interlocked.Increment(ref _videosRequestId);

            var response = await _apiService.GetAsync<MediaFilesResponse>(
                $"MediaFile?page={page}&pageSize=30&departmentId={DepartmentId}&mediaType={mediaType}");

            var latestRequestId = mediaType == "image"
                ? Volatile.Read(ref _imagesRequestId)
                : Volatile.Read(ref _videosRequestId);

            if (requestId != latestRequestId)
                return;

            if (response != null && response.TotalPages > 0 && page > response.TotalPages)
            {
                await LoadMediaAsync(response.TotalPages, mediaType);
                return;
            }

            var items = mediaType == "image" ? Images : Videos;
            items.Clear();

            if (response?.Data != null)
            {
                foreach (var item in response.Data)
                    items.Add(item);

                var pagination = mediaType == "image" ? ImagesPagination : VideosPagination;
                pagination.Update(response.TotalPages == 0 ? 1 : response.Page, response.TotalPages, response.TotalCount);
            }

            _ = LoadThumbnailsAsync(items, m => m.MediaFileId, (m, img) => m.ThumbnailImage = img,
                id => $"MediaFile/stream/{id}?size=thumb");

            if (mediaType == "video")
                UpdateVideoProcessingPolling();
        }

        private void UpdateVideoProcessingPolling()
        {
            if (Videos.Any(video => video.IsProcessing))
                _videoProcessingTimer.Start();
            else
                _videoProcessingTimer.Stop();
        }

        private async void OnVideoProcessingTimerTick(object? sender, EventArgs e)
            => await RefreshVideoProcessingStatusAsync();

        private async Task RefreshVideoProcessingStatusAsync()
        {
            if (_isRefreshingVideoStatus)
                return;

            _isRefreshingVideoStatus = true;
            try
            {
                var response = await _apiService.GetAsync<MediaFilesResponse>(
                    $"MediaFile?page={VideosPagination.Page}&pageSize=30&departmentId={DepartmentId}&mediaType=video");

                if (response?.Data == null)
                    return;

                var statuses = response.Data.ToDictionary(item => item.MediaFileId, item => item.IsProcessing);
                foreach (var video in Videos)
                {
                    if (statuses.TryGetValue(video.MediaFileId, out var isProcessing))
                        video.IsProcessing = isProcessing;
                }

                UpdateVideoProcessingPolling();
            }
            catch
            {
                // При временной сетевой ошибке повторим проверку на следующем тике.
            }
            finally
            {
                _isRefreshingVideoStatus = false;
            }
        }

        public void Dispose()
        {
            _videoProcessingTimer.Stop();
            _videoProcessingTimer.Tick -= OnVideoProcessingTimerTick;
        }

        private async Task LoadThumbnailsAsync<T>(
            ObservableCollection<T> items,
            Func<T, int> getId,
            Action<T, BitmapImage> setImage,
            Func<int, string> buildUrl)
        {
            foreach (var item in items)
            {
                try
                {
                    var bytes = await _apiService.GetBytesAsync(buildUrl(getId(item)));
                    setImage(item, ToBitmapImage(bytes));
                }
                catch
                {
                    // можно поставить placeholder позже
                }
            }
        }

        private static BitmapImage ToBitmapImage(byte[] bytes)
        {
            var image = new BitmapImage();

            using (var ms = new MemoryStream(bytes))
            {
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.StreamSource = ms;
                image.EndInit();
                image.Freeze();
            }

            return image;
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        private void OnPropertyChanged(string name)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}