namespace MuseumServer.DTOs
{
    public class MediaFileResponse
    {
        [System.Text.Json.Serialization.JsonIgnore]
        public string FilePath { get; set; } = string.Empty;
        public bool IsProcessing { get; set; }
        public int MediaFileId { get; set; } // Автоинкремент
        public string Title { get; set; } = string.Empty;
        public string MediaType { get; set; } = string.Empty;
        public DepartmentInfo? Department { get; set; }
    }
}