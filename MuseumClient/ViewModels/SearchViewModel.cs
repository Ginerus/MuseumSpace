using MuseumClient.Commands;
using MuseumClient.Models;
using MuseumClient.Services;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Threading;

namespace MuseumClient.ViewModels
{
    public class SearchViewModel : INotifyPropertyChanged
    {
        private readonly ApiService _apiService;
        private readonly ContentHubViewModel _hub;
        private readonly DispatcherTimer _debounceTimer;
        private string _query = string.Empty;
        private string? _typeFilter;
        private bool _isLoading;
        private string _statusText = "Введите название или часть названия для поиска.";
        private int _searchVersion;

        public ObservableCollection<SearchResultDto> Results { get; } = new();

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
                _debounceTimer.Stop();

                if (string.IsNullOrWhiteSpace(_query))
                {
                    IsLoading = false;
                    Results.Clear();
                    StatusText = "Введите название или часть названия для поиска.";
                    return;
                }

                _debounceTimer.Start();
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

            _debounceTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(450)
            };
            _debounceTimer.Tick += OnDebounceTick;

            SearchCommand = new RelayCommand(async _ =>
            {
                _debounceTimer.Stop();
                await SearchAsync();
            });
            OpenResultCommand = new RelayCommand(async parameter => OpenResult(parameter));
        }

        public void SetSearch(string query, string? type = null)
        {
            _typeFilter = type;
            Query = query;
            if (!string.IsNullOrWhiteSpace(query))
            {
                _debounceTimer.Stop();
                _ = SearchAsync();
            }
        }

        private async void OnDebounceTick(object? sender, EventArgs e)
        {
            _debounceTimer.Stop();
            await SearchAsync();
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
            _debounceTimer.Stop();
            _searchVersion++;
            IsLoading = false;
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        private void OnPropertyChanged(string name)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}