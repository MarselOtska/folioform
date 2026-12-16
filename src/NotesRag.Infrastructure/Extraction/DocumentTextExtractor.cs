using System.IO.Compression;
using System.Net;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using NotesRag.Core.Abstractions;
using NotesRag.Core.Documents;
using UglyToad.PdfPig;

namespace NotesRag.Infrastructure.Extraction;

/// <summary>
/// Extracts text by file type:
///   .pdf                 PdfPig text layer (no OCR)
///   .docx / .pptx        the Office XML parts inside the zip (no Office install needed)
///   .txt .md .csv        decoded as text
///   .html .htm           tags stripped, scripts and styles removed
/// </summary>
public sealed class DocumentTextExtractor : IDocumentTextExtractor
{
    // Guards against zip bombs: no single office part may expand beyond this.
    private const long MaxPartBytes = 50L * 1024 * 1024;

    private static readonly XNamespace WordNs = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace DrawingNs = "http://schemas.openxmlformats.org/drawingml/2006/main";

    public string ExtractText(byte[] content, string fileName)
    {
        var extension = SupportedDocuments.Extension(fileName);
        return extension switch
        {
            ".pdf" => ExtractPdf(content),
            ".docx" => ExtractDocx(content),
            ".pptx" => ExtractPptx(content),
            ".html" or ".htm" => StripHtml(DecodeText(content)),
            ".txt" or ".md" or ".markdown" or ".csv" => DecodeText(content),
            _ => throw new NotSupportedException($"Unsupported file type '{extension}'."),
        };
    }

    private static string ExtractPdf(byte[] content)
    {
        using var document = PdfDocument.Open(content);
        var pages = document.GetPages()
            .Select(page => page.Text)
            .Where(text => !string.IsNullOrWhiteSpace(text));
        return string.Join('\n', pages);
    }

    private static string ExtractDocx(byte[] content)
    {
        using var zip = new ZipArchive(new MemoryStream(content), ZipArchiveMode.Read);
        var part = zip.GetEntry("word/document.xml")
            ?? throw new InvalidDataException("Not a valid DOCX: word/document.xml is missing.");

        var document = XDocument.Load(OpenPart(part));
        return JoinParagraphs(document.Descendants(WordNs + "p"), WordNs + "t");
    }

    private static string ExtractPptx(byte[] content)
    {
        using var zip = new ZipArchive(new MemoryStream(content), ZipArchiveMode.Read);
        var slides = zip.Entries
            .Where(e => Regex.IsMatch(e.FullName, @"^ppt/slides/slide\d+\.xml$"))
            .OrderBy(e => int.Parse(Regex.Match(e.FullName, @"\d+").Value))
            .ToList();

        if (slides.Count == 0)
        {
            throw new InvalidDataException("Not a valid PPTX: no slides found.");
        }

        var slideTexts = slides.Select(slide =>
        {
            var document = XDocument.Load(OpenPart(slide));
            return JoinParagraphs(document.Descendants(DrawingNs + "p"), DrawingNs + "t");
        });

        return string.Join("\n\n", slideTexts.Where(t => t.Length > 0));
    }

    private static Stream OpenPart(ZipArchiveEntry entry)
    {
        if (entry.Length > MaxPartBytes)
        {
            throw new InvalidDataException($"Document part '{entry.FullName}' is too large.");
        }

        return entry.Open();
    }

    private static string JoinParagraphs(IEnumerable<XElement> paragraphs, XName textName) =>
        string.Join('\n', paragraphs
            .Select(p => string.Concat(p.Descendants(textName).Select(t => t.Value)))
            .Where(line => line.Trim().Length > 0));

    private static string DecodeText(byte[] content)
    {
        using var stream = new MemoryStream(content);
        using var reader = new StreamReader(stream, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    private static string StripHtml(string html)
    {
        var text = Regex.Replace(html, @"<(script|style)\b[^>]*>.*?</\1\s*>", " ", RegexOptions.IgnoreCase | RegexOptions.Singleline);
        text = Regex.Replace(text, @"</?(p|div|br|li|h[1-6]|tr|section|article)\b[^>]*>", "\n", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, "<[^>]+>", " ");
        text = WebUtility.HtmlDecode(text);
        text = Regex.Replace(text, @"[ \t]+", " ");
        text = Regex.Replace(text, @"\n\s*\n+", "\n\n");
        return text.Trim();
    }
}
