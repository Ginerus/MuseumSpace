using MuseumClient.Commands;
using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;

namespace MuseumClient.ViewModels
{
    public class PaginationItem
    {
        public string Label { get; set; } = string.Empty;
        public int? Page { get; set; }
        public bool IsCurrent { get; set; }
    }

    public class CatalogPagination : INotifyPropertyChanged
    {
        private readonly Func<int, Task> _loadPage;
        private int _page = 1;
        private int _totalPages;
        private int _totalCount;

        public ObservableCollection<PaginationItem> PageItems { get; } = new();
        public RelayCommand SelectPageCommand { get; }
        public RelayCommand PreviousCommand { get; }
        public RelayCommand NextCommand { get; }

        public int Page { get => _page; private set { _page = value; OnPropertyChanged(nameof(Page)); OnPropertyChanged(nameof(CanGoPrevious)); OnPropertyChanged(nameof(CanGoNext)); } }
        public int TotalPages { get => _totalPages; private set { _totalPages = value; OnPropertyChanged(nameof(TotalPages)); OnPropertyChanged(nameof(CanGoPrevious)); OnPropertyChanged(nameof(CanGoNext)); } }
        public int TotalCount { get => _totalCount; private set { _totalCount = value; OnPropertyChanged(nameof(TotalCount)); } }
        public bool CanGoPrevious => Page > 1;
        public bool CanGoNext => Page < TotalPages;

        public CatalogPagination(Func<int, Task> loadPage)
        {
            _loadPage = loadPage;
            SelectPageCommand = new RelayCommand(async p =>
            {
                if (p is PaginationItem item && item.Page.HasValue && item.Page.Value != Page)
                    await _loadPage(item.Page.Value);
            });
            PreviousCommand = new RelayCommand(async _ => { if (CanGoPrevious) await _loadPage(Page - 1); });
            NextCommand = new RelayCommand(async _ => { if (CanGoNext) await _loadPage(Page + 1); });
        }

        public void Update(int page, int totalPages, int totalCount)
        {
            Page = page;
            TotalPages = totalPages;
            TotalCount = totalCount;
            PageItems.Clear();

            if (totalPages <= 7)
            {
                for (int i = 1; i <= totalPages; i++) AddPage(i);
                return;
            }

            AddPage(1);

            if (page <= 4)
            {
                for (int i = 2; i <= 4; i++) AddPage(i);
                AddEllipsis();
            }
            else if (page >= totalPages - 3)
            {
                AddEllipsis();
                for (int i = totalPages - 3; i < totalPages; i++) AddPage(i);
            }
            else
            {
                AddEllipsis();
                for (int i = page - 1; i <= page + 1; i++) AddPage(i);
                AddEllipsis();
            }

            AddPage(totalPages);
        }

        private void AddPage(int page) => PageItems.Add(new PaginationItem
        {
            Label = page.ToString(),
            Page = page,
            IsCurrent = page == Page
        });

        private void AddEllipsis() => PageItems.Add(new PaginationItem { Label = "…" });

        public event PropertyChangedEventHandler? PropertyChanged;
        private void OnPropertyChanged(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
