using Syncfusion.DocIO;
using Syncfusion.DocIO.DLS;
using Syncfusion.DocToPDFConverter;
using Syncfusion.Pdf;
using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;

namespace MuseumClient.Services
{
    public static class WordToPdfConverter
    {
        public static void Convert(string inputPath, string outputPath)
        {
            var extension = Path.GetExtension(inputPath);

            var formatType = extension.Equals(".doc", StringComparison.OrdinalIgnoreCase)
                ? FormatType.Doc
                : FormatType.Docx;

            var sourceSize = new FileInfo(inputPath).Length;
            var totalTimer = Stopwatch.StartNew();

            TimeSpan? loadDuration = null;
            TimeSpan? convertDuration = null;
            TimeSpan? saveDuration = null;
            long? outputSize = null;
            var stage = "загрузка Word-документа";

            WordDocument? wordDocument = null;
            PdfDocument? pdfDocument = null;

            try
            {
                var stageTimer = Stopwatch.StartNew();
                wordDocument = new WordDocument(inputPath, formatType);
                loadDuration = stageTimer.Elapsed;

                stage = "преобразование в PDF";
                stageTimer.Restart();

                using var converter = new DocToPDFConverter();

                // Используем прямой рендеринг Word в PDF.
                // Для WPF это рекомендуемый режим Syncfusion.
                converter.Settings.EnableFastRendering = true;

                // Повторно используемые изображения не создаются в PDF заново.
                // Это прежде всего снижает потребление памяти на больших документах.
                converter.Settings.OptimizeIdenticalImages = true;

                pdfDocument = converter.ConvertToPDF(wordDocument);
                convertDuration = stageTimer.Elapsed;

                stage = "сохранение PDF";
                stageTimer.Restart();
                pdfDocument.Save(outputPath);
                saveDuration = stageTimer.Elapsed;

                outputSize = new FileInfo(outputPath).Length;
                stage = "завершение";
            }
            finally
            {
                pdfDocument?.Close(true);
                wordDocument?.Close();

                totalTimer.Stop();
                WritePerformanceLog(
                    extension,
                    sourceSize,
                    loadDuration,
                    convertDuration,
                    saveDuration,
                    totalTimer.Elapsed,
                    outputSize,
                    stage);
            }
        }

        private static void WritePerformanceLog(
            string extension,
            long sourceSize,
            TimeSpan? loadDuration,
            TimeSpan? convertDuration,
            TimeSpan? saveDuration,
            TimeSpan totalDuration,
            long? outputSize,
            string stage)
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
                    $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] Конвертация {extension}{Environment.NewLine}" +
                    $"Размер исходного файла: {sourceSize.ToString("N0", CultureInfo.InvariantCulture)} байт{Environment.NewLine}" +
                    $"Загрузка документа: {FormatDuration(loadDuration)}{Environment.NewLine}" +
                    $"Преобразование в PDF: {FormatDuration(convertDuration)}{Environment.NewLine}" +
                    $"Сохранение PDF: {FormatDuration(saveDuration)}{Environment.NewLine}" +
                    $"Размер PDF: {(outputSize.HasValue ? outputSize.Value.ToString("N0", CultureInfo.InvariantCulture) + " байт" : "не создан")}{Environment.NewLine}" +
                    $"Общее время: {FormatDuration(totalDuration)}{Environment.NewLine}" +
                    $"Последний этап: {stage}{Environment.NewLine}" +
                    $"{new string('-', 80)}{Environment.NewLine}";

                File.AppendAllText(logPath, entry, Encoding.UTF8);
            }
            catch
            {
                // Ошибка записи журнала не должна влиять на открытие документа.
            }
        }

        private static string FormatDuration(TimeSpan? duration)
        {
            return duration.HasValue
                ? duration.Value.TotalSeconds.ToString("F3", CultureInfo.InvariantCulture) + " сек."
                : "не завершено";
        }
    }
}