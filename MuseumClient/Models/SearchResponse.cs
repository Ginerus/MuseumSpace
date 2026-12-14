using System.Text.Json.Serialization;
using System.ComponentModel;
using System.Windows.Media;

namespace MuseumClient.Models
{
    public class SearchResponse
    {
        [JsonPropertyName("status")]
        public string Status { get; set; } = string.Empty;

        [JsonPropertyName("data")]
        public List<SearchResultDto> Data { get; set; } = new();
    }

    public class SearchSuggestionsResponse
    {
        [JsonPropertyName("status")]
        public string Status { get; set; } = string.Empty;

        [JsonPropertyName("data")]
        public List<string> Data { get; set; } = new();
    }

    public class SearchResultDto : INotifyPropertyChanged
    {
        [JsonPropertyName("type")]
        public string Type { get; set; } = string.Empty;

        [JsonPropertyName("id")]
        public int Id { get; set; }

        [JsonPropertyName("title")]
        public string Title { get; set; } = string.Empty;

        [JsonPropertyName("subtitle")]
        public string? Subtitle { get; set; }

        [JsonPropertyName("fileType")]
        public string? FileType { get; set; }

        private ImageSource? _thumbnailImage;

        public ImageSource? ThumbnailImage
        {
            get => _thumbnailImage;
            set
            {
                if (_thumbnailImage == value)
                    return;

                _thumbnailImage = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ThumbnailImage)));
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        public string TypeDisplay => Type switch
        {
            "article" => "Статья",
            "exhibit" => "Экспонат",
            "department" => "Отдел",
            "image" => "Изображение",
            "video" => "Видео",
            _ => "Результат"
        };
    }
}