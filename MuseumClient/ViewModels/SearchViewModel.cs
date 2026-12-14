using MuseumClient.Commands;
using MuseumClient.Models;
using MuseumClient.Services;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Windows.Media.Imaging;
using System.ComponentModel;

namespace MuseumClient.ViewModels
{
    public class SearchViewModel : INotifyPropertyChanged
    {
        private readonly ApiService _apiService;
        private readonly ContentHubViewModel _hub;
        private string _query = string.Empty;
        private string? _typeFilter;
        private bool _isLoading;
        private string _statusText = "Введите название или часть названия для поиска.";
        private int _searchVersion;
        private List<string> _searchSuggestionTitles = new();
        private bool _suggestionsLoaded;
        private bool _isSuggestionsLoading;

        public ObservableCollection<SearchResultDto> Results { get; } = new();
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

        public RelayCommand SelectSearchSuggestionCommand { get; }

        private void UpdateSearchSuggestions()
        {
            SearchSuggestions.Clear();

            if (string.IsNullOrWhiteSpace(Query) || Query.Trim().Length < 2)
            {
                HasSearchSuggestions = false;
                return;
            }

            var term = Query.Trim();
            var matches = _searchSuggestionTitles
                .Concat(_hub.ArticlesVM.Documents.Select(item => item.Title))
                .Concat(_hub.ExhibitsVM.Exhibits.Select(item => item.Name))
                .Concat(_hub.DepartmentsVM.Departments.Select(item => item.Name))
                .Concat(_hub.MediaImagesVM.Images.Select(item => item.Title))
                .Concat(_hub.MediaVideosVM.Videos.Select(item => item.Title))
                .Concat(Results.Select(item => item.Title))
                .Where(value => !string.IsNullOrWhiteSpace(value)
                    && value.Contains(term, StringComparison.OrdinalIgnoreCase))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(value => value, StringComparer.OrdinalIgnoreCase)
                .Take(6);

            foreach (var match in matches)
                SearchSuggestions.Add(match);

            HasSearchSuggestions = SearchSuggestions.Count > 0;
        }

        public string Query
        {
            get => _query;
            set
            {
                if (_query == value)
                    return;

                _query = value;
                _searchVersion++;
                OnPropertyChanged(nameof(Query));
                UpdateSearchSuggestions();

                if (string.IsNullOrWhiteSpace(_query))
                {
                    IsLoading = false;
                    Results.Clear();
                    StatusText = "Введите название или часть названия для поиска.";
                    return;
                }

                // Поиск запускается только кнопкой или клавишей Enter.
            }
        }

        public bool IsLoading
        {
            get => _isLoading;
            private set
            {
                _isLoading = value;
                OnPropertyChanged(nameof(IsLoading));
            }
        }

        public string StatusText
        {
            get => _statusText;
            private set
            {
                _statusText = value;
                OnPropertyChanged(nameof(StatusText));
            }
        }

        public RelayCommand SearchCommand { get; }
        public RelayCommand OpenResultCommand { get; }

        public SearchViewModel(ContentHubViewModel hub)
        {
            _hub = hub;
            var config = new ConfigService().Server;
            _apiService = new ApiService(config, AuthService.Instance());

            SearchCommand = new RelayCommand(async _ =>
            {
                HasSearchSuggestions = false;
                await SearchAsync();
            });
            OpenResultCommand = new RelayCommand(async parameter => OpenResult(parameter));
            SelectSearchSuggestionCommand = new RelayCommand(async parameter =>
            {
                if (parameter is string suggestion)
                {
                    Query = suggestion;
                    HasSearchSuggestions = false;
                }
                await Task.CompletedTask;
            });
        }

        public async Task LoadSuggestionsAsync()
        {
            if (_suggestionsLoaded || _isSuggestionsLoading)
                return;

            _isSuggestionsLoading = true;

            try
            {
                var response = await _apiService.GetAsync<SearchSuggestionsResponse>("Search/suggestions");
                if (response?.Data == null)
                    return;

                _searchSuggestionTitles = response.Data;
                _suggestionsLoaded = true;
                UpdateSearchSuggestions();
            }
            catch
            {
                // При ошибке загрузки остаются доступными подсказки из уже открытых каталогов.
                // Следующее открытие поиска повторит попытку.
            }
            finally
            {
                _isSuggestionsLoading = false;
            }
        }

        public void SetSearch(string query, string? type = null)
        {
            _typeFilter = type;
            Query = query;
            if (!string.IsNullOrWhiteSpace(query))
            {
                HasSearchSuggestions = false;
                _ = SearchAsync();
            }
        }

        private async Task SearchAsync()
        {
            var version = ++_searchVersion;
            var query = Query.Trim();
            if (query.Length < 2)
            {
                IsLoading = false;
                Results.Clear();
                StatusText = query.Length == 0
                    ? "Введите название или часть названия для поиска."
                    : "Введите не менее двух символов.";
                return;
            }

            try
            {
                IsLoading = true;
                StatusText = "Ищем…";

                var endpoint = $"Search?q={Uri.EscapeDataString(query)}";
                if (!string.IsNullOrEmpty(_typeFilter))
                    endpoint += $"&type={Uri.EscapeDataString(_typeFilter)}";

                var response = await _apiService.GetAsync<SearchResponse>(endpoint);
                if (version != _searchVersion)
                    return;

                Results.Clear();
                if (response?.Data != null)
                {
                    foreach (var item in response.Data)
                        Results.Add(item);
                }

                StatusText = Results.Count == 0
                    ? "Ничего не найдено."
                    : $"Найдено результатов: {Results.Count}";

                if (Results.Count > 0)
                    _ = LoadThumbnailsAsync(Results.ToList(), version);
            }
            catch (Exception ex)
            {
                if (version != _searchVersion)
                    return;

                Results.Clear();
                StatusText = $"Не удалось выполнить поиск: {ex.Message}";
            }
            finally
            {
                if (version == _searchVersion)
                    IsLoading = false;
            }
        }

        private async Task LoadThumbnailsAsync(List<SearchResultDto> results, int version)
        {
            using var semaphore = new SemaphoreSlim(4);

            var tasks = results.Select(async result =>
            {
                var endpoint = result.Type switch
                {
                    "exhibit" => $"Exhibit/thumbnail/{result.Id}",
                    "department" => $"Department/image/{result.Id}",
                    "image" or "video" => $"MediaFile/stream/{result.Id}?size=thumb",
                    _ => null
                };

                if (endpoint == null)
                    return;

                await semaphore.WaitAsync();
                try
                {
                    var bytes = await _apiService.GetBytesAsync(endpoint);
                    var image = await Task.Run(() =>
                    {
                        var bitmap = new BitmapImage();
                        using var stream = new MemoryStream(bytes);
                        bitmap.BeginInit();
                        bitmap.CacheOption = BitmapCacheOption.OnLoad;
                        bitmap.StreamSource = stream;
                        bitmap.DecodePixelWidth = 320;
                        bitmap.EndInit();
                        bitmap.Freeze();
                        return bitmap;
                    });

                    if (version == _searchVersion)
                        result.ThumbnailImage = image;
                }
                catch
                {
                    // Если миниатюра недоступна, карточка останется с фоном-заглушкой.
                }
                finally
                {
                    semaphore.Release();
                }
            });

            await Task.WhenAll(tasks);
        }

        private void OpenResult(object? parameter)
        {
            if (parameter is not SearchResultDto result)
                return;

            switch (result.Type)
            {
                case "article":
                    _hub.ShowDocument(result.Id, result.FileType ?? string.Empty);
                    break;
                case "exhibit":
                    _hub.ShowExhibit(result.Id);
                    break;
                case "department":
                    _hub.ShowDepartmentCatalog(result.Id, result.Title);
                    break;
                case "image":
                    _hub.ShowIllustration(result.Id);
                    break;
                case "video":
                    _hub.ShowVideo(result.Id);
                    break;
            }
        }

        public void CancelPendingSearch()
        {
            _searchVersion++;
            HasSearchSuggestions = false;
            IsLoading = false;
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        private void OnPropertyChanged(string name)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}