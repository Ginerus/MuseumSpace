using MuseumClient.Commands;
using MuseumClient.Models;
using MuseumClient.Services;
using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Threading;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace MuseumClient.ViewModels
{
    public class MediaVideosViewModel : INotifyPropertyChanged, IDisposable
    {
        private readonly ApiService _apiService;
        private readonly ContentHubViewModel _hub;
        private readonly DispatcherTimer _videoProcessingTimer;
        private bool _isRefreshingVideoStatus;

        // Коллекция видео
        public ObservableCollection<MediaFileDto> Videos { get; } = new();
        public CatalogPagination Pagination { get; }

        // View (если позже понадобится группировка/сортировка)
        private ICollectionView? _videosView;
        public ICollectionView? VideosView
        {
            get => _videosView;
            private set
            {
                _videosView = value;
                OnPropertyChanged(nameof(VideosView));
            }
        }

        // Загрузка
        private int _loadRequestId;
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

        // Команды
        public RelayCommand LoadCommand { get; }
        public RelayCommand OpenVideoCommand { get; }
        public RelayCommand DeleteVideoCommand { get; }
        public RelayCommand CreateVideoCommand { get; }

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

        private readonly AuthService _auth;
        private string _searchText = string.Empty;
        public string SearchText
        {
            get => _searchText;
            set
            {
                _searchText = value;
                OnPropertyChanged(nameof(SearchText));
                UpdateSearchSuggestions();
            }
        }

        public ObservableCollection<string> SearchSuggestions { get; } = new();
        private bool _hasSearchSuggestions;
        public bool HasSearchSuggestions
        {
            get => _hasSearchSuggestions;
            private set
            {
                _hasSearchSuggestions = value;
                OnPropertyChanged(nameof(HasSearchSuggestions));
            }
        }
        public RelayCommand SearchCatalogCommand { get; }
        public RelayCommand SelectSearchSuggestionCommand { get; }

        private void UpdateSearchSuggestions()
        {
            SearchSuggestions.Clear();

            if (string.IsNullOrWhiteSpace(SearchText) || SearchText.Trim().Length < 2)
            {
                HasSearchSuggestions = false;
                return;
            }

            var matches = Videos
                .Select(item => item.Title)
                .Where(value => !string.IsNullOrWhiteSpace(value)
                    && value.Contains(SearchText.Trim(), StringComparison.OrdinalIgnoreCase))
                .Distinct()
                .Take(5);

            foreach (var match in matches)
                SearchSuggestions.Add(match);

            HasSearchSuggestions = SearchSuggestions.Count > 0;
        }



        public MediaVideosViewModel(ContentHubViewModel hub)
        {
            _hub = hub;
            SearchCatalogCommand = new RelayCommand(async _ =>
            {
                if (!string.IsNullOrWhiteSpace(SearchText))
                    _hub.ShowSearch(SearchText.Trim(), "video");
                await Task.CompletedTask;
            });
            SelectSearchSuggestionCommand = new RelayCommand(async parameter =>
            {
                if (parameter is string suggestion)
                {
                    _searchText = suggestion;
                    OnPropertyChanged(nameof(SearchText));
                    SearchSuggestions.Clear();
                    HasSearchSuggestions = false;
                }
                await Task.CompletedTask;
            });
var config = new ConfigService().Server;
            _apiService = new ApiService(config, AuthService.Instance());
            _videoProcessingTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(3)
            };
            _auth = AuthService.Instance();

            Pagination = new CatalogPagination(async page => await LoadVideosListAsync(page));

            // Команды
            LoadCommand = new RelayCommand(async _ => await LoadVideosListAsync());
            OpenVideoCommand = new RelayCommand(async param => await OpenVideo(param));
            DeleteVideoCommand = new RelayCommand(async param => await DeleteVideo(param));
            CreateVideoCommand = new RelayCommand(async _ => await OpenCreateVideo());

            CanEdit = _auth.IsAdmin;
        }

        private void OnAuthChanged()
        {
            CanEdit = _auth.IsAdmin;
        }

        // Загрузка списка видео
        public async Task LoadVideosListAsync(int page = 1)
        {
            var requestId = Interlocked.Increment(ref _loadRequestId);
            try
            {
                IsLoading = true;

                var response = await _apiService.GetAsync<MediaFilesResponse>($"MediaFile?page={page}&pageSize=30&mediaType=video");

                if (requestId != Volatile.Read(ref _loadRequestId))
                    return;

                if (response != null && response.TotalPages > 0 && page > response.TotalPages)
                {
                    await LoadVideosListAsync(response.TotalPages);
                    return;
                }

                Videos.Clear();

                if (response?.Data != null)
                {
                    foreach (var item in response.Data)
                        Videos.Add(item);

                    Pagination.Update(response.TotalPages == 0 ? 1 : response.Page, response.TotalPages, response.TotalCount);
                    _ = LoadThumbnailsAsync();
                }

                UpdateVideoProcessingPolling();
                SetupCollectionView();
            }
            catch (Exception ex)
            {
                if (requestId == Volatile.Read(ref _loadRequestId))
                    InfoService.Show($"Ошибка загрузки видео: {ex.Message}");
            }
            finally
            {
                if (requestId == Volatile.Read(ref _loadRequestId))
                    IsLoading = false;
            }
        }

        private void SetupCollectionView()
        {
            VideosView = CollectionViewSource.GetDefaultView(Videos);

            if (VideosView != null)
            {
                using (VideosView.DeferRefresh())
                {
                    VideosView.GroupDescriptions.Clear();
                    VideosView.GroupDescriptions.Add(
                        new PropertyGroupDescription(nameof(MediaFileDto.DepartmentName))
                    );
                }
            }
        }

        private bool _isActive;

        public void Activate()
        {
            if (_isActive)
                return;

            _isActive = true;
            _videoProcessingTimer.Tick += OnVideoProcessingTimerTick;
            _auth.AuthChanged += OnAuthChanged;
            CanEdit = _auth.IsAdmin;
            UpdateVideoProcessingPolling();
        }

        private void UpdateVideoProcessingPolling()
        {
            if (!_isActive)
            {
                _videoProcessingTimer.Stop();
                return;
            }

            if (Videos.Any(video => video.IsProcessing))
                _videoProcessingTimer.Start();
            else
                _videoProcessingTimer.Stop();
        }

        private async void OnVideoProcessingTimerTick(object? sender, EventArgs e)
        {
            if (_isRefreshingVideoStatus)
                return;

            _isRefreshingVideoStatus = true;
            try
            {
                var response = await _apiService.GetAsync<MediaFilesResponse>(
                    $"MediaFile?page={Pagination.Page}&pageSize=30&mediaType=video");

                if (response?.Data == null)
                    return;

                var statuses = response.Data.ToDictionary(video => video.MediaFileId, video => video.IsProcessing);
                foreach (var video in Videos)
                {
                    if (statuses.TryGetValue(video.MediaFileId, out var isProcessing))
                        video.IsProcessing = isProcessing;
                }

                UpdateVideoProcessingPolling();
            }
            catch
            {
                // Повторим проверку при следующем тике.
            }
            finally
            {
                _isRefreshingVideoStatus = false;
            }
        }

        public void Dispose()
        {
            if (!_isActive)
                return;

            _isActive = false;
            _videoProcessingTimer.Stop();
            _videoProcessingTimer.Tick -= OnVideoProcessingTimerTick;
            _auth.AuthChanged -= OnAuthChanged;
        }

        // клик по видео
        private async Task OpenVideo(object? parameter)
        {
            if (parameter is not MediaFileDto video || video.IsProcessing)
                return;

            _hub.ShowVideo(video.MediaFileId);
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        private void OnPropertyChanged(string name)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

        private async Task LoadThumbnailsAsync()
        {
            foreach (var video in Videos)
            {
                try
                {
                    var bytes = await _apiService.GetBytesAsync(
                        $"MediaFile/stream/{video.MediaFileId}?size=thumb"
                    );

                    var image = new BitmapImage();

                    using (var ms = new MemoryStream(bytes))
                    {
                        image.BeginInit();
                        image.CacheOption = BitmapCacheOption.OnLoad;
                        image.StreamSource = ms;
                        image.EndInit();
                        image.Freeze();
                    }

                    video.ThumbnailImage = image;
                }
                catch
                {
                    // можно поставить дефолтную картинку
                }
            }
        }

        private async Task DeleteVideo(object? parameter)
        {
            if (parameter is not MediaFileDto video)
                return;

            var confirmed = ConfirmService.ConfirmDelete(video.Title);

            if (!confirmed)
                return;

            var success = await _apiService.DeleteAsync($"MediaFile/{video.MediaFileId}");

            if (success)
            {
                await LoadVideosListAsync(Pagination.Page);
            }
            else
            {
                InfoService.Show("Не удалось удалить видео.");
            }
        }

        private async Task OpenCreateVideo()
        {
            _hub.ShowCreateVideo();
            await Task.CompletedTask;
        }
    }
}