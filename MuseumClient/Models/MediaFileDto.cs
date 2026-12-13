using System.ComponentModel;
using System.Text.Json.Serialization;
using System.Windows.Media;
namespace MuseumClient.Models
{
    public class MediaFileDto : INotifyPropertyChanged
    {
        [JsonPropertyName("mediaFileId")]
        public int MediaFileId { get; set; }
        [JsonPropertyName("title")]
        public string Title { get; set; } = string.Empty;
        [JsonPropertyName("mediaType")]
        public string MediaType { get; set; } = string.Empty;
        private bool _isProcessing;
        [JsonPropertyName("isProcessing")]
        public bool IsProcessing
        {
            get => _isProcessing;
            set
            {
                if (_isProcessing == value)
                    return;

                _isProcessing = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsProcessing)));
            }
        }
        [JsonPropertyName("department")]
        public DepartmentDto? Department { get; set; }
        public int? DepartmentId => Department?.DepartmentId;
        public string DepartmentName => Department?.Name ?? "Без отдела";
        private ImageSource? _thumbnailImage;
        public ImageSource? ThumbnailImage
        {
            get => _thumbnailImage;
            set
            {
                _thumbnailImage = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ThumbnailImage)));
            }
        }
        private string? _previewTempPath;
        public string? PreviewTempPath
        {
            get => _previewTempPath;
            set
            {
                _previewTempPath = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(PreviewTempPath)));
            }
        }
        public event PropertyChangedEventHandler? PropertyChanged;
        public class ApiResponse<T>
        {
            public string status { get; set; }
            public T data { get; set; }
        }
    }
}