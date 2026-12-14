using MuseumClient.Services;
using MuseumClient.Commands;
using MuseumClient.Models;
using System.Collections.ObjectModel;
using System.Linq;
using System.ComponentModel;
using System.Threading.Tasks;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using System.Windows.Data;
using System;

namespace MuseumClient.ViewModels
{
    public class ArticlesViewModel : INotifyPropertyChanged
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

        // Коллекция документов (readonly — чтобы не заменили извне)
        public ObservableCollection<DocumentDto> Documents { get; } = new();
        public CatalogPagination Pagination { get; }

        // View для группировки
        private ICollectionView? _documentsView;
        public ICollectionView? DocumentsView
        {
            get => _documentsView;
            private set
            {
                _documentsView = value;
                OnPropertyChanged(nameof(DocumentsView));
            }
        }

        // Состояние загрузки (для UI)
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

        // Поле команд
        public RelayCommand LoadCommand { get; }
        public RelayCommand OpenDocumentCommand { get; }
        public RelayCommand CreateArticleCommand { get; }
        public RelayCommand DeleteDocumentCommand { get; }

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

            var matches = Documents
                .Select(item => item.Title)
                .Where(value => !string.IsNullOrWhiteSpace(value)
                    && value.Contains(SearchText.Trim(), StringComparison.OrdinalIgnoreCase))
                .Distinct()
                .Take(5);

            foreach (var match in matches)
                SearchSuggestions.Add(match);

            HasSearchSuggestions = SearchSuggestions.Count > 0;
        }



        public ArticlesViewModel(ContentHubViewModel hub)
        {
            _hub = hub;
            SearchCatalogCommand = new RelayCommand(async _ =>
            {
                if (!string.IsNullOrWhiteSpace(SearchText))
                    _hub.ShowSearch(SearchText.Trim(), "article");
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

            Pagination = new CatalogPagination(async page => await LoadArticlesListAsync(page));

            // Команды
            LoadCommand = new RelayCommand(async _ => await LoadArticlesListAsync());
            OpenDocumentCommand = new RelayCommand(async p => await OpenDocument(p));
            CreateArticleCommand = new RelayCommand(async _ => _hub.ShowCreateArticle());
            DeleteDocumentCommand = new RelayCommand(async p => await DeleteDocument(p));

            AuthService.Instance().AuthChanged += OnAuthChanged;

            CanEdit = AuthService.Instance().IsAdmin; // важно: начальное значение
        }

        private void OnAuthChanged()
        {
            CanEdit = AuthService.Instance().IsAdmin;
        }

        public void RefreshPermissions()
        {
            OnPropertyChanged(nameof(CanEdit));
        }

        // Загрузка списка документов
        public async Task LoadArticlesListAsync(int page = 1)
        {
            var requestId = Interlocked.Increment(ref _loadRequestId);
            try
            {
                IsLoading = true;

                var response = await _apiService.GetAsync<DocumentsResponse>($"Document?page={page}&pageSize=30");

                if (requestId != Volatile.Read(ref _loadRequestId))
                    return;

                if (response != null && response.TotalPages > 0 && page > response.TotalPages)
                {
                    await LoadArticlesListAsync(response.TotalPages);
                    return;
                }

                Documents.Clear();

                if (response?.Data != null)
                {
                    foreach (var doc in response.Data)
                    {
                        Documents.Add(doc);
                    }
                }

                if (response != null)
                    Pagination.Update(response.TotalPages == 0 ? 1 : response.Page, response.TotalPages, response.TotalCount);

                SetupCollectionView();
            }
            catch (Exception ex)
            {
                if (requestId == Volatile.Read(ref _loadRequestId))
                    InfoService.Show($"Ошибка загрузки статей: {ex.Message}");
            }
            finally
            {
                if (requestId == Volatile.Read(ref _loadRequestId))
                    IsLoading = false;
            }
        }

        // Вынесли настройку View отдельно (чистота + переиспользование)
        private void SetupCollectionView()
        {
            DocumentsView = CollectionViewSource.GetDefaultView(Documents);

            if (DocumentsView != null)
            {
                using (DocumentsView.DeferRefresh())
                {
                    DocumentsView.GroupDescriptions.Clear();
                    DocumentsView.GroupDescriptions.Add(
                        new PropertyGroupDescription(nameof(DocumentDto.DepartmentName))
                    );
                }
            }
        }

        // Клик по плитке
        private async Task OpenDocument(object? parameter)
        {
            if (parameter is not DocumentDto doc)
                return;

            _hub.ShowDocument(doc.DocumentId, doc.FileType);
        }

        // Метод удаления статьи
        private async Task DeleteDocument(object? parameter)
        {
            if (parameter is not DocumentDto doc)
                return;


            if (!ConfirmService.ConfirmDelete($"статью \"{doc.Title}\""))
                return;


            try
            {
                bool result = await _apiService.DeleteAsync(
                    $"Document/{doc.DocumentId}"
                );


                if (result)
                {
                    await LoadArticlesListAsync(Pagination.Page);
                }
                else
                {
                    InfoService.Show("Ошибка удаления статьи");
                }
            }
            catch (Exception ex)
            {
                InfoService.Show($"Ошибка удаления: {ex.Message}");
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        private void OnPropertyChanged(string name)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}