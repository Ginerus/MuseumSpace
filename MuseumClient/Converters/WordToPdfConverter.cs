using Syncfusion.DocIO;
using Syncfusion.DocIO.DLS;
using Syncfusion.DocToPDFConverter;
using Syncfusion.Pdf;
using System;
using System.IO;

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

            WordDocument? wordDocument = null;
            PdfDocument? pdfDocument = null;

            try
            {
                wordDocument = new WordDocument(inputPath, formatType);

                var converter = new DocToPDFConverter();
                pdfDocument = converter.ConvertToPDF(wordDocument);
                pdfDocument.Save(outputPath);
            }
            finally
            {
                pdfDocument?.Close(true);
                wordDocument?.Close();
            }
        }
    }
}
