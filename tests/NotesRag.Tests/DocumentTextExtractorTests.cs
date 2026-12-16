using System.IO.Compression;
using System.Text;
using NotesRag.Core.Documents;
using NotesRag.Infrastructure.Extraction;
using Xunit;

namespace NotesRag.Tests;

public class DocumentTextExtractorTests
{
    private readonly DocumentTextExtractor _extractor = new();

    [Fact]
    public void Pdf_preserves_page_order_and_skips_blank_pages()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "pages.pdf");
        var text = _extractor.ExtractText(File.ReadAllBytes(path), "pages.PDF");
        Assert.Equal("First page\nLast page", text);
    }

    [Fact]
    public void Plain_text_and_markdown_are_returned_as_is()
    {
        var bytes = Encoding.UTF8.GetBytes("# Heading\n\nSome notes on graphs.");
        Assert.Equal("# Heading\n\nSome notes on graphs.", _extractor.ExtractText(bytes, "notes.md"));
        Assert.Equal("Some notes on graphs.", _extractor.ExtractText(Encoding.UTF8.GetBytes("Some notes on graphs."), "notes.TXT"));
    }

    [Fact]
    public void Csv_is_returned_as_text()
    {
        var text = _extractor.ExtractText(Encoding.UTF8.GetBytes("unit,topic\n1,graphs"), "syllabus.csv");
        Assert.Equal("unit,topic\n1,graphs", text);
    }

    [Fact]
    public void Html_drops_scripts_styles_and_tags_and_decodes_entities()
    {
        const string html = "<html><head><style>p{color:red}</style><script>var x=1;</script></head>" +
                            "<body><h1>Trees</h1><p>A tree &amp; a graph.</p></body></html>";

        var text = _extractor.ExtractText(Encoding.UTF8.GetBytes(html), "page.html");

        Assert.Contains("Trees", text);
        Assert.Contains("A tree & a graph.", text);
        Assert.DoesNotContain("color:red", text);
        Assert.DoesNotContain("var x", text);
        Assert.DoesNotContain("<", text);
    }

    [Fact]
    public void Docx_paragraphs_are_read_from_word_document_xml()
    {
        var docx = BuildZip(
            ("word/document.xml",
             """
             <w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">
               <w:body>
                 <w:p><w:r><w:t>First paragraph.</w:t></w:r></w:p>
                 <w:p><w:r><w:t>Second </w:t></w:r><w:r><w:t>part.</w:t></w:r></w:p>
                 <w:p></w:p>
               </w:body>
             </w:document>
             """));

        var text = _extractor.ExtractText(docx, "lecture.docx");

        Assert.Equal("First paragraph.\nSecond part.", text);
    }

    [Fact]
    public void Pptx_slides_are_read_in_numeric_order()
    {
        const string ns = "http://schemas.openxmlformats.org/drawingml/2006/main";
        var pptx = BuildZip(
            ("ppt/slides/slide10.xml", $"<p:sld xmlns:p=\"http://schemas.openxmlformats.org/presentationml/2006/main\" xmlns:a=\"{ns}\"><a:p><a:r><a:t>Tenth slide</a:t></a:r></a:p></p:sld>"),
            ("ppt/slides/slide2.xml", $"<p:sld xmlns:p=\"http://schemas.openxmlformats.org/presentationml/2006/main\" xmlns:a=\"{ns}\"><a:p><a:r><a:t>Second slide</a:t></a:r></a:p></p:sld>"),
            ("ppt/slides/slide1.xml", $"<p:sld xmlns:p=\"http://schemas.openxmlformats.org/presentationml/2006/main\" xmlns:a=\"{ns}\"><a:p><a:r><a:t>First slide</a:t></a:r></a:p></p:sld>"));

        var text = _extractor.ExtractText(pptx, "deck.pptx");

        Assert.Equal("First slide\n\nSecond slide\n\nTenth slide", text);
    }

    [Fact]
    public void Invalid_office_file_is_rejected_with_a_clear_error()
    {
        var notZip = Encoding.UTF8.GetBytes("this is not a zip");
        Assert.ThrowsAny<Exception>(() => _extractor.ExtractText(notZip, "broken.docx"));
    }

    [Fact]
    public void Unsupported_extension_throws()
    {
        Assert.Throws<NotSupportedException>(() => _extractor.ExtractText([1, 2, 3], "photo.png"));
        Assert.False(SupportedDocuments.IsSupported("photo.png"));
        Assert.True(SupportedDocuments.IsSupported("Lecture.DOCX"));
    }

    private static byte[] BuildZip(params (string Name, string Content)[] entries)
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, content) in entries)
            {
                using var stream = zip.CreateEntry(name).Open();
                var bytes = Encoding.UTF8.GetBytes(content);
                stream.Write(bytes, 0, bytes.Length);
            }
        }

        return buffer.ToArray();
    }
}
