using System.Text.Json.Serialization;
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

    public class SearchResultDto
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
                _thumbnailImage = value;
            }
        }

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