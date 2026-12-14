using Microsoft.Win32;
using MuseumClient.Commands;
using MuseumClient.Models;
using MuseumClient.Services;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Text;
using System.Threading.Tasks;

namespace MuseumClient.ViewModels.Details
{
    public class DocumentViewerViewModel : INotifyPropertyChanged
    {
        // Document — обычная статья из БД (Document/{id})
        // Guide     — статический файл руководства (system/guide), без метаданных в БД
        // Report    — уже сгенерированный локальный PDF-отчёт, без сетевого запроса на загрузку файла
        private enum DocumentSource
        {
            Document,
            Guide,
            Report
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        private void OnPropertyChanged(string name)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

        private readonly ApiService _apiService;
        private readonly int _id;
        private readonly DocumentSource _source;

        private byte[]? _initialBytes;

        private string _fileType = "";
        public string FileType
        {
            get => _fileType;
            set
            {
                _fileType = value;
                OnPropertyChanged(nameof(FileType));
                OnPropertyChanged(nameof(IsPdf));
                OnPropertyChanged(nameof(IsText));
                OnPropertyChanged(nameof(IsHtml));
                OnPropertyChanged(nameof(IsPresentation));
                OnPropertyChanged(nameof(IsWebViewVisible));
            }
        }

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

        private string _status = "";
        public string Status
        {
            get => _status;
            set
            {
                _status = value;
                OnPropertyChanged(nameof(Status));
            }
        }

        private string? _localPdfPath;
        public string? LocalPdfPath
        {
            get => _localPdfPath;
            set
            {
                _localPdfPath = value;
                OnPropertyChanged(nameof(LocalPdfPath));
            }
        }

        private string? _text;
        public string? Text
        {
            get => _text;
            set { _text = value; OnPropertyChanged(nameof(Text)); }
        }

        private bool _isPdfReady;
        public bool IsPdfReady
        {
            get => _isPdfReady;
            set
            {
                _isPdfReady = value;
                OnPropertyChanged(nameof(IsPdfReady));
            }
        }

        private byte[]? _rawFile;

        private byte[]? _presentationBytes;
        public byte[]? PresentationBytes
        {
            get => _presentationBytes;
            private set
            {
                _presentationBytes = value;
                OnPropertyChanged(nameof(PresentationBytes));
            }
        }

        private bool _isPresentationMode;
        public bool ShowHeader => !_isPresentationMode;
        public bool IsPresentationMode => _isPresentationMode;

        public void SetPresentationMode(bool active)
        {
            if (_isPresentationMode == active)
                return;

            _isPresentationMode = active;
            OnPropertyChanged(nameof(ShowHeader));
            OnPropertyChanged(nameof(IsPresentationMode));
        }

        public bool IsPdf => FileType?.ToLower() == "pdf";
        public bool IsText => FileType?.ToLower() == "txt";
        public bool IsPresentation => FileType?.ToLower() is "ppt" or "pptx";
        public bool IsHtml => FileType?.ToLower() is "pdf" or "doc" or "docx" or "md";
        public bool IsWebViewVisible => IsHtml || IsPresentation;

        private string _title = "";
        public string Title
        {
            get => _title;
            set
            {
                _title = value;
                OnPropertyChanged(nameof(Title));
            }
        }

        public string Subtitle => "Статья музея";
        public bool ShowSubtitle => _source == DocumentSource.Document;

        private string? _htmlPath;
        public string? HtmlPath
        {
            get => _htmlPath;
            set
            {
                _htmlPath = value;
                OnPropertyChanged(nameof(HtmlPath));
            }
        }

        public RelayCommand DownloadCommand { get; }

        // Обычный режим — статья из БД
        public DocumentViewerViewModel(int id, string fileType)
            : this(id, fileType, DocumentSource.Document)
        {
        }

        private DocumentViewerViewModel(int id, string fileType, DocumentSource source)
        {
            _id = id;
            _source = source;
            FileType = fileType;

            _apiService = new ApiService(
                new ConfigService().Server,
                AuthService.Instance()
            );

            DownloadCommand = new RelayCommand(async _ => await DownloadAsync());

            if (_source != DocumentSource.Report)
            {
                _ = InitializeAsync();
            }
        }

        // Второй режим — руководство пользователя (system/guide), без Document/{id}
        public static DocumentViewerViewModel CreateForGuide()
        {
            var vm = new DocumentViewerViewModel(0, "pdf", DocumentSource.Guide)
            {
                Title = "Руководство пользователя"
            };

            return vm;
        }

        // Третий режим — уже сгенерированный локальный PDF-отчёт
        public static DocumentViewerViewModel CreateForReport(byte[] pdfBytes, string title)
        {
            var vm = new DocumentViewerViewModel(0, "pdf", DocumentSource.Report)
            {
                Title = title,
                _initialBytes = pdfBytes
            };

            _ = vm.InitializeAsync();

            return vm;
        }

        private async Task InitializeAsync()
        {
            try
            {
                IsLoading = true;
                Status = "Загрузка документа...";

                if (_source == DocumentSource.Document)
                {
                    await LoadMetadataAsync();
                }

                Status = "Загрузка содержимого...";
                await LoadAsync();

                Status = "";
            }
            catch (Exception ex)
            {
                LogLoadException(ex);
                Status = $"Ошибка загрузки документа: {ex.Message}";
            }
            finally
            {
                IsLoading = false;
            }
        }

        private async Task LoadMetadataAsync()
        {
            var response = await _apiService.GetAsync<DocumentResponse>($"Document/{_id}");

            if (response?.Data != null)
            {
                Title = response.Data.Title;
                FileType = response.Data.FileType;
            }
        }

        // Отдельные временные имена файлов для гайда, чтобы не пересекаться
        // с реальными Document Id (у гайда _id всегда 0)
        private string TempBaseName => _source == DocumentSource.Guide
            ? "user_guide"
            : _id.ToString();

        private async Task LoadAsync()
        {
            // Report: файл уже лежит локально (во временной папке), сеть не нужна
            byte[] bytes;

            if (_source == DocumentSource.Report)
            {
                bytes = _initialBytes!;
            }
            else
            {
                var streamEndpoint = _source == DocumentSource.Guide
                    ? "system/guide"
                    : $"Document/stream/{_id}";

                bytes = await _apiService.GetBytesAsync(streamEndpoint);
            }

            _rawFile = bytes;

            switch (FileType.ToLower())
            {
                case "txt":
                    Text = Encoding.UTF8.GetString(bytes);
                    break;
                case "md":
                    {
                        var markdown = Encoding.UTF8.GetString(bytes);
                        var html = MarkdownConverter.ConvertToHtml(markdown);

                        var htmlPath = Path.Combine(Path.GetTempPath(), $"{TempBaseName}_md.html");
                        File.WriteAllText(htmlPath, html, Encoding.UTF8);

                        HtmlPath = new Uri(htmlPath).AbsoluteUri;
                        break;
                    }
                case "pdf":
                    {
                        var path = Path.Combine(
                            Path.GetTempPath(),
                            $"{TempBaseName}.pdf");

                        File.WriteAllBytes(path, _rawFile);

                        LocalPdfPath = path;

                        break;
                    }
                case "doc":
                case "docx":
                    {
                        var extension = FileType.Equals("doc", StringComparison.OrdinalIgnoreCase)
                            ? ".doc"
                            : ".docx";

                        var uniqueName = $"{TempBaseName}_{Guid.NewGuid():N}";
                        var inputPath = Path.Combine(Path.GetTempPath(), $"{uniqueName}{extension}");
                        var previewPath = Path.Combine(Path.GetTempPath(), $"{uniqueName}_preview.pdf");

                        File.WriteAllBytes(inputPath, bytes);

                        try
                        {
                            Status = "Преобразование документа в PDF...";

                            await Task.Run(() =>
                                WordToPdfConverter.Convert(inputPath, previewPath));

                            if (!File.Exists(previewPath) || new FileInfo(previewPath).Length == 0)
                                throw new InvalidDataException("Конвертер не создал PDF-файл.");

                            LocalPdfPath = previewPath;
                        }
                        catch
                        {
                            if (File.Exists(previewPath))
                                File.Delete(previewPath);

                            throw;
                        }
                        finally
                        {
                            if (File.Exists(inputPath))
                                File.Delete(inputPath);
                        }

                        break;
                    }
                case "ppt":
                case "pptx":
                    PresentationBytes = bytes;
                    break;
                default:
                    Text = "Формат откроется через внешнее приложение";
                    break;
            }
        }

        private static void LogLoadException(Exception exception)
        {
            try
            {
                var logDirectory = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "MuseumSpace",
                    "Logs");

                Directory.CreateDirectory(logDirectory);

                var logPath = Path.Combine(logDirectory, "document-viewer.log");
                var entry =
                    $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}]{Environment.NewLine}" +
                    $"{exception}{Environment.NewLine}" +
                    $"{new string('-', 80)}{Environment.NewLine}";

                File.AppendAllText(logPath, entry, Encoding.UTF8);
            }
            catch
            {
                // Ошибка записи журнала не должна скрывать исходную ошибку загрузки.
            }
        }

        private async Task DownloadAsync()
        {
            string extension = FileType?.ToLower() switch
            {
                "pdf" => ".pdf",
                "txt" => ".txt",
                "md" => ".md",
                "doc" => ".doc",
                "docx" => ".docx",
                "ppt" => ".ppt",
                "pptx" => ".pptx",
                _ => ""
            };

            var dialog = new SaveFileDialog
            {
                FileName = string.IsNullOrWhiteSpace(Title)
                    ? $"document{extension}"
                    : $"{Title}{extension}",

                Filter = FileType?.ToLower() switch
                {
                    "txt" => "Текстовый документ (*.txt)|*.txt|Все файлы (*.*)|*.*",
                    "md" => "Markdown файл (*.md)|*.md|Все файлы (*.*)|*.*",
                    "pdf" => "PDF документ (*.pdf)|*.pdf|Все файлы (*.*)|*.*",
                    "doc" => "Документ Word 97-2003 (*.doc)|*.doc|Все файлы (*.*)|*.*",
                    "docx" => "Документ Word(*.docx)|*.docx|Все файлы (*.*)|*.*",
                    "ppt" => "Презентация PowerPoint 97–2003 (*.ppt)|*.ppt|Все файлы (*.*)|*.*",
                    "pptx" => "Презентация PowerPoint (*.pptx)|*.pptx|Все файлы (*.*)|*.*",
                    _ => "Все файлы (*.*)|*.*"
                }
            };

            if (dialog.ShowDialog() == true && _rawFile != null)
            {
                string path = dialog.FileName;

                if (!Path.HasExtension(path))
                    path += extension;

                await File.WriteAllBytesAsync(path, _rawFile);
            }
        }
    }
}