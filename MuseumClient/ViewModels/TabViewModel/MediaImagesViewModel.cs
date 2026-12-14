using MuseumClient.Services;
using MuseumClient.Commands;
using MuseumClient.Models;
using System.Collections.ObjectModel;
using System.Linq;
using System.ComponentModel;
using System.Windows.Data;
using System;
using System.IO;
using System.Threading.Tasks;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace MuseumClient.ViewModels
{
    public class MediaImagesViewModel : INotifyPropertyChanged
    {
        private readonly ApiService _apiService;

        public ObservableCollection<MediaFileDto> Images { get; } = new();
        public CatalogPagination Pagination { get; }

        private ICollectionView? _imagesView;
        public ICollectionView? ImagesView
        {
            get => _imagesView;
            private set
            {
                _imagesView = value;
                OnPropertyChanged(nameof(ImagesView));
            }
        }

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
        public RelayCommand LoadImagesCommand { get; }
        public RelayCommand OpenImageCommand { get; }
        public RelayCommand CreateImageCommand { get; }
        public RelayCommand DeleteImageCommand { get; }

        private readonly ContentHubViewModel _hub;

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

            var matches = Images
                .Select(item => item.Title)
                .Where(value => !string.IsNullOrWhiteSpace(value)
                    && value.Contains(SearchText.Trim(), StringComparison.OrdinalIgnoreCase))
                .Distinct()
                .Take(5);

            foreach (var match in matches)
                SearchSuggestions.Add(match);

            HasSearchSuggestions = SearchSuggestions.Count > 0;
        }



        public MediaImagesViewModel(ContentHubViewModel hub)
        {
            _hub = hub;
            SearchCatalogCommand = new RelayCommand(async _ =>
            {
                if (!string.IsNullOrWhiteSpace(SearchText))
                    _hub.ShowSearch(SearchText.Trim(), "image");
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

            _auth = AuthService.Instance();

            Pagination = new CatalogPagination(async page => await LoadImagesAsync(page));

            // Команды
            LoadImagesCommand = new RelayCommand(async _ => await LoadImagesAsync());
            OpenImageCommand = new RelayCommand(async p => await OpenImage(p));
            CreateImageCommand = new RelayCommand(async _ => await OpenCreateImage());
            DeleteImageCommand = new RelayCommand(async param => await DeleteImage(param));

            _auth.AuthChanged += OnAuthChanged;

            CanEdit = _auth.IsAdmin;
        }

        private void OnAuthChanged()
        {
            CanEdit = _auth.IsAdmin;
        }

        public async Task LoadImagesAsync(int page = 1)
        {
            var requestId = Interlocked.Increment(ref _loadRequestId);
            try
            {
                IsLoading = true;

                var response = await _apiService.GetAsync<MediaFilesResponse>($"MediaFile?page={page}&pageSize=30&mediaType=image");

                if (requestId != Volatile.Read(ref _loadRequestId))
                    return;

                if (response != null && response.TotalPages > 0 && page > response.TotalPages)
                {
                    await LoadImagesAsync(response.TotalPages);
                    return;
                }

                Images.Clear();

                if (response?.Data != null)
                {
                    foreach (var item in response.Data)
                        Images.Add(item);

                    Pagination.Update(response.TotalPages == 0 ? 1 : response.Page, response.TotalPages, response.TotalCount);
                    _ = LoadThumbnailsAsync();
                }

                SetupCollectionView();
            }
            catch (Exception ex)
            {
                if (requestId == Volatile.Read(ref _loadRequestId))
                    InfoService.Show($"Ошибка загрузки изображений: {ex.Message}");
            }
            finally
            {
                if (requestId == Volatile.Read(ref _loadRequestId))
                    IsLoading = false;
            }
        }

        private void SetupCollectionView()
        {
            ImagesView = CollectionViewSource.GetDefaultView(Images);

            if (ImagesView != null)
            {
                using (ImagesView.DeferRefresh())
                {
                    ImagesView.GroupDescriptions.Clear();
                    ImagesView.GroupDescriptions.Add(
                        new PropertyGroupDescription(nameof(MediaFileDto.DepartmentName))
                    );
                }
            }
        }

        private async Task OpenImage(object? parameter)
        {
            if (parameter is not MediaFileDto image)
                return;

            _hub.ShowIllustration(image.MediaFileId);
        }

        private async Task LoadThumbnailsAsync()
        {
            foreach (var imageItem in Images)
            {
                try
                {
                    var bytes = await _apiService.GetBytesAsync(
                        $"MediaFile/stream/{imageItem.MediaFileId}?size=thumb"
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

                    imageItem.ThumbnailImage = image;
                }
                catch
                {
                }
            }
        }

        private async Task OpenCreateImage()
        {
            _hub.ShowCreateImage();

            await Task.CompletedTask;
        }

        private async Task DeleteImage(object? parameter)
        {
            if (parameter is not MediaFileDto image)
                return;

            var confirmed = ConfirmService.ConfirmDelete(image.Title);

            if (!confirmed)
                return;

            var success = await _apiService.DeleteAsync($"MediaFile/{image.MediaFileId}");

            if (success)
            {
                await LoadImagesAsync(Pagination.Page);
            }
            else
            {
                InfoService.Show("Не удалось удалить изображение.");
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        private void OnPropertyChanged(string name)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}