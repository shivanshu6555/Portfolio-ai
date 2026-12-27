using System.Text;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using PortfolioAi.AiPipeline.Abstractions;
using UglyToad.PdfPig;

namespace PortfolioAi.AiPipeline.Parsing;

/// <summary>
/// Free, local resume text extractor supporting PDF (PdfPig), DOCX (OpenXml), and TXT/MD.
/// In Azure production, swap in Azure AI Document Intelligence behind IResumeTextExtractor.
/// </summary>
public sealed class ResumeTextExtractor : IResumeTextExtractor
{
    public const long MaxFileSizeBytes = 5 * 1024 * 1024; // 5 MB

    public async Task<string> ExtractTextAsync(Stream fileStream, string fileName, CancellationToken ct = default)
    {
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        if (fileStream.CanSeek && fileStream.Length > MaxFileSizeBytes)
        {
            throw new InvalidOperationException("Resume file exceeds the 5 MB safety limit.");
        }

        return ext switch
        {
            ".pdf" => ExtractPdf(fileStream),
            ".docx" => ExtractDocx(fileStream),
            ".txt" or ".md" => await ExtractPlainTextAsync(fileStream, ct),
            _ => throw new NotSupportedException($"Unsupported resume format '{ext}'. Supported formats: .pdf, .docx, .txt, .md.")
        };
    }

    private static string ExtractPdf(Stream stream)
    {
        using var document = PdfDocument.Open(stream);
        var sb = new StringBuilder();
        var maxPages = Math.Min(document.NumberOfPages, 10); // safety page cap
        for (var i = 1; i <= maxPages; i++)
        {
            var page = document.GetPage(i);
            sb.AppendLine(page.Text);
        }
        return sb.ToString();
    }

    private static string ExtractDocx(Stream stream)
    {
        using var doc = WordprocessingDocument.Open(stream, isEditable: false);
        var body = doc.MainDocumentPart?.Document.Body;
        if (body is null) return string.Empty;

        var sb = new StringBuilder();
        foreach (var para in body.Descendants<Paragraph>())
        {
            var text = para.InnerText;
            if (!string.IsNullOrWhiteSpace(text))
            {
                sb.AppendLine(text);
            }
        }
        return sb.ToString();
    }

    private static async Task<string> ExtractPlainTextAsync(Stream stream, CancellationToken ct)
    {
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, leaveOpen: true);
        return await reader.ReadToEndAsync(ct);
    }
}
