using System;
using System.IO;
using System.Text;

namespace MuseumClient.Services
{
    public static class DocxToHtmlConverter
    {
        public static string Convert(string filePath)
        {
            return ConvertDocxToHtml(filePath);
        }

        public static string ConvertLegacyDoc(string filePath)
        {
            var convertedDocxPath = Path.Combine(
                Path.GetTempPath(),
                $"MuseumSpace_{Guid.NewGuid():N}.docx");

            try
            {
                using (var reader = new DocSharp.Binary.StructuredStorage.Reader.StructuredStorageReader(filePath))
                {
                    var document = new DocSharp.Binary.DocFileFormat.WordDocument(reader);

                    using (var docx = DocSharp.Binary.OpenXmlLib.WordprocessingML.WordprocessingDocument.Create(
                        convertedDocxPath,
                        DocSharp.Binary.OpenXmlLib.WordprocessingDocumentType.Document))
                    {
                        DocSharp.Binary.WordprocessingMLMapping.Converter.Convert(document, docx);
                    }
                }

                return ConvertDocxToHtml(convertedDocxPath);
            }
            finally
            {
                if (File.Exists(convertedDocxPath))
                    File.Delete(convertedDocxPath);
            }
        }

        private static string ConvertDocxToHtml(string filePath)
        {
            var htmlPath = Path.Combine(
                Path.GetTempPath(),
                $"MuseumSpace_{Guid.NewGuid():N}.html");

            try
            {
                var converter = new DocSharp.Docx.DocxToHtmlConverter
                {
                    HeaderFooterExportOptions = DocSharp.Docx.HeaderFooterExportOptions.FirstHeaderLastFooterPerSection,
                    FootnoteEndnoteExportOptions = DocSharp.Docx.FootnoteEndnoteExportOptions.EndOfDocument,
                    OriginalFolderPath = Path.GetDirectoryName(filePath)
                };

                converter.Convert(filePath, htmlPath);
                return File.ReadAllText(htmlPath, Encoding.UTF8);
            }
            finally
            {
                if (File.Exists(htmlPath))
                    File.Delete(htmlPath);
            }
        }
    }
}