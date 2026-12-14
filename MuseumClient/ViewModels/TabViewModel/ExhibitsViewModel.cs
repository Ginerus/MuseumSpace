using MuseumClient.Services;
using MuseumClient.Commands;
using MuseumClient.Models;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Threading.Tasks;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using System.Windows.Data;
using System;
using System.IO;
using System.Linq;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace MuseumClient.ViewModels
{
    public class ExhibitsViewModel : INotifyPropertyChanged
    {
        private readonly ApiService _apiService;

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

        public ObservableCollection<ExhibitDto> Exhibits { get; } = new();
        public CatalogPagination Pagination { get; }

        // Плоский список строк для виртуализируемого ListBox:
        // строка = заголовок отдела или ряд карточек
        private System.Collections.Generic.IReadOnlyList<ExhibitRow> _rows = Array.Empty<ExhibitRow>();
        public System.Collections.Generic.IReadOnlyList<ExhibitRow> Rows
        {
            get => _rows;
            private set
            {
                _rows = value;
                OnPropertyChanged(nameof(Rows));
            }
        }

        private int _columns = 4;

        /// <summary>Вызывается при изменении ширины окна: сколько карточек в ряду.</summary>
        public void SetColumns(int columns)
        {
            columns = Math.Max(1, columns);

            if (columns == _columns && _rows.Count > 0)
                return;

            _columns = columns;
            RebuildRows();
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
        public RelayCommand LoadCommand { get; }
        public RelayCommand OpenExhibitCommand { get; }
        public RelayCommand CreateExhibitCommand { get; }
        public RelayCommand DeleteExhibitCommand { get; }
        public RelayCommand EditExhibitCommand { get; }

        private readonly ContentHubViewModel _hub;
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

            var matches = Exhibits
                .Select(item => item.Name)
                .Where(value => !string.IsNullOrWhiteSpace(value)
                    && value.Contains(SearchText.Trim(), StringComparison.OrdinalIgnoreCase))
                .Distinct()
                .Take(5);

            foreach (var match in matches)
                SearchSuggestions.Add(match);

            HasSearchSuggestions = SearchSuggestions.Count > 0;
        }



        public ExhibitsViewModel(ContentHubViewModel hub)
        {
            _hub = hub;
            SearchCatalogCommand = new RelayCommand(async _ =>
            {
                if (!string.IsNullOrWhiteSpace(SearchText))
                    _hub.ShowSearch(SearchText.Trim(), "exhibit");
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

            Pagination = new CatalogPagination(async page => await LoadExhibitsAsync(page));

            // Команды
            LoadCommand = new RelayCommand(async _ => await LoadExhibitsAsync());
            OpenExhibitCommand = new RelayCommand(async param => await OpenExhibit(param));
            CreateExhibitCommand = new RelayCommand(async param => await OpenCreateExhibit(param));
            DeleteExhibitCommand = new RelayCommand(async param => await DeleteExhibit(param));
            EditExhibitCommand = new RelayCommand(async param => await OpenEditExhibit(param));

            AuthService.Instance().AuthChanged += OnAuthChanged;

            CanEdit = AuthService.Instance().IsAdmin;
        }

        // Загрузка экспонатов
        public async Task LoadExhibitsAsync(int page = 1)
        {
            var requestId = Interlocked.Increment(ref _loadRequestId);
            try
            {
                IsLoading = true;

                var response = await _apiService.GetAsync<ExhibitsResponse>($"Exhibit?page={page}&pageSize=30");

                if (requestId != Volatile.Read(ref _loadRequestId))
                    return;

                if (response != null && response.TotalPages > 0 && page > response.TotalPages)
                {
                    await LoadExhibitsAsync(response.TotalPages);
                    return;
                }

                Exhibits.Clear();

                if (response?.Data != null)
                {
                    foreach (var item in response.Data)
                    {
                        Exhibits.Add(item);
                    }

                }

                _thumbRequested.Clear();
                if (response != null)
                    Pagination.Update(response.TotalPages == 0 ? 1 : response.Page, response.TotalPages, response.TotalCount);
                RebuildRows();
            }
            catch (Exception ex)
            {
                if (requestId == Volatile.Read(ref _loadRequestId))
                    InfoService.Show($"Ошибка загрузки экспонатов: {ex.Message}");
            }
            finally
            {
                if (requestId == Volatile.Read(ref _loadRequestId))
                    IsLoading = false;
            }
        }

        // Группировка по отделам и разбивка на ряды по числу колонок
        private void RebuildRows()
        {
            var rows = new System.Collections.Generic.List<ExhibitRow>();

            var groups = Exhibits
                .OrderBy(e => e.DepartmentName, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase)
                .GroupBy(e => e.DepartmentName);

            foreach (var group in groups)
            {
                rows.Add(new ExhibitRow(group.Key, Array.Empty<ExhibitDto>()));

                var items = group.ToList();

                for (int i = 0; i < items.Count; i += _columns)
                    rows.Add(new ExhibitRow(null, items.GetRange(i, Math.Min(_columns, items.Count - i))));
            }

            RowsRebuilding?.Invoke();
            Rows = rows;
            RowsRebuilt?.Invoke();
        }

        // Чтобы после удаления/изменения числа колонок список не прыгал в начало
        public event Action? RowsRebuilding;
        public event Action? RowsRebuilt;

        // Клик по экспонату
        private async Task OpenExhibit(object? parameter)
        {
            if (parameter is not ExhibitDto exhibit)
                return;

            _hub.ShowExhibit(exhibit.ExhibitId);

            await Task.CompletedTask;
        }

        private async Task OpenCreateExhibit(object? parameter)
        {
            _hub.ShowCreateExhibit();
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        private void OnPropertyChanged(string name)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

        // Миниатюры грузим лениво: только для карточек, которые попали на экран
        private readonly System.Collections.Generic.HashSet<int> _thumbRequested = new();
        private readonly System.Threading.SemaphoreSlim _thumbLimit = new(4);

        public void RequestThumbnail(ExhibitDto exhibit)
        {
            if (exhibit.ThumbnailImage != null || !_thumbRequested.Add(exhibit.ExhibitId))
                return;

            _ = LoadThumbnailAsync(exhibit);
        }

        private async Task LoadThumbnailAsync(ExhibitDto exhibit)
        {
            await _thumbLimit.WaitAsync();

            try
            {
                var bytes = await _apiService.GetBytesAsync($"Exhibit/thumbnail/{exhibit.ExhibitId}");

                // Декодируем не в UI-потоке; DecodePixelWidth — миниатюре не нужен полный размер
                var image = await Task.Run(() =>
                {
                    var bmp = new BitmapImage();
                    using var ms = new MemoryStream(bytes);
                    bmp.BeginInit();
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.StreamSource = ms;
                    bmp.DecodePixelWidth = 320;
                    bmp.EndInit();
                    bmp.Freeze();
                    return bmp;
                });

                exhibit.ThumbnailImage = image;
            }
            catch
            {
                // можно позже заменить на placeholder
            }
            finally
            {
                _thumbLimit.Release();
            }
        }

        private async Task DeleteExhibit(object? parameter)
        {
            if (parameter is not ExhibitDto exhibit)
                return;


            if (!ConfirmService.ConfirmDelete($"экспонат \"{exhibit.Name}\""))
                return;


            try
            {
                bool result = await _apiService.DeleteAsync(
                    $"Exhibit/{exhibit.ExhibitId}"
                );


                if (result)
                {
                    await LoadExhibitsAsync(Pagination.Page);
                }
                else
                {
                    InfoService.Show("Ошибка удаления экспоната");
                }
            }
            catch (Exception ex)
            {
                InfoService.Show($"Ошибка удаления: {ex.Message}");
            }
        }

        private async Task OpenEditExhibit(object? parameter)
        {
            if (parameter is not ExhibitDto exhibit)
                return;

            _hub.ShowEditExhibit(exhibit.ExhibitId);

            await Task.CompletedTask;
        }

        private void OnAuthChanged()
        {
            CanEdit = AuthService.Instance().IsAdmin;
        }

        public void RefreshPermissions()
        {
            OnPropertyChanged(nameof(CanEdit));
        }   
    }
}

namespace MuseumClient.ViewModels
{
    /// <summary>Строка списка экспонатов: заголовок отдела либо ряд карточек.</summary>
    public class ExhibitRow
    {
        public ExhibitRow(string? header, System.Collections.Generic.IReadOnlyList<MuseumClient.Models.ExhibitDto> items)
        {
            Header = header;
            Items = items;
        }

        public string? Header { get; }
        public bool IsHeader => Header != null;
        public System.Collections.Generic.IReadOnlyList<MuseumClient.Models.ExhibitDto> Items { get; }
    }
}
