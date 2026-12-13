using MuseumClient.Commands;
using MuseumClient.Models;
using MuseumClient.Services;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Threading;

namespace MuseumClient.ViewModels
{
    public class SearchViewModel : INotifyPropertyChanged, IDisposable
    {
        private readonly ApiService _apiService;
        private readonly ContentHubViewModel _hub;
        private readonly DispatcherTimer _debounceTimer;
        private string _query = string.Empty;
        private string? _typeFilter;
        private bool _isLoading;
        private string _statusText = "Введите название или часть названия для поиска.";

        public ObservableCollection<SearchResultDto> Results { get; } = new();

        public string Query
        {
            get => _query;
            set
            {
                if (_query == value)
                    return;

                _query = value;
                OnPropertyChanged(nameof(Query));
                _debounceTimer.Stop();

                if (string.IsNullOrWhiteSpace(_query))
                {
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
            _debounceTimer.Tick += async (_, _) =>
            {
                _debounceTimer.Stop();
                await SearchAsync();
            };

            SearchCommand = new RelayCommand(async _ => await SearchAsync());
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

        private async Task SearchAsync()
        {
            var query = Query.Trim();
            if (query.Length < 2)
            {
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
                Results.Clear();
                StatusText = $"Не удалось выполнить поиск: {ex.Message}";
            }
            finally
            {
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

        public void Dispose()
        {
            _debounceTimer.Stop();
            _debounceTimer.Tick -= async (_, _) => await SearchAsync();
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        private void OnPropertyChanged(string name)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}