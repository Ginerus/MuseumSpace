namespace MuseumClient.Models
{
    public class MediaFilesResponse
    {
        public string Status { get; set; } = string.Empty;
        public List<MediaFileDto> Data { get; set; } = new();
        [System.Text.Json.Serialization.JsonPropertyName("page")]
        public int Page { get; set; }

        [System.Text.Json.Serialization.JsonPropertyName("pageSize")]
        public int PageSize { get; set; }

        [System.Text.Json.Serialization.JsonPropertyName("totalCount")]
        public int TotalCount { get; set; }

        [System.Text.Json.Serialization.JsonPropertyName("totalPages")]
        public int TotalPages { get; set; }
    }
}