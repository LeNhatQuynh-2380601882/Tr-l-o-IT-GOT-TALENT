using System.Text;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using UglyToad.PdfPig;

namespace CoreApi.Services;

/// <summary>
/// Chuyển file tải lên (PDF, DOCX, MD, TXT) thành Markdown (mục 3.1 bản chốt: "chuyển Markdown thành công").
/// DOCX: Heading1..3 => #..###. PDF: mỗi trang thành 1 mục "Trang n" (PDF không có cấu trúc tiêu đề).
/// </summary>
public static class DocumentConverter
{
    public const long MaxBytes = 10 * 1024 * 1024; // 10 MB

    public static string ToMarkdown(string fileName, Stream content)
    {
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        return ext switch
        {
            ".docx" => FromDocx(content),
            ".pdf" => FromPdf(content),
            ".md" or ".markdown" or ".txt" => new StreamReader(content, Encoding.UTF8).ReadToEnd(),
            _ => throw new DocumentRuleException("Chỉ nhận file PDF, DOCX, MD hoặc TXT.")
        };
    }

    private static string FromDocx(Stream content)
    {
        using var ms = new MemoryStream();
        content.CopyTo(ms);
        ms.Position = 0;
        using var doc = WordprocessingDocument.Open(ms, false);
        var body = doc.MainDocumentPart?.Document?.Body
                   ?? throw new DocumentRuleException("File DOCX không có nội dung.");
        var sb = new StringBuilder();
        foreach (var para in body.Descendants<Paragraph>())
        {
            var text = string.Concat(para.Descendants<Text>().Select(t => t.Text)).Trim();
            if (text.Length == 0) continue;
            var style = para.ParagraphProperties?.ParagraphStyleId?.Val?.Value ?? "";
            var prefix = style.ToLowerInvariant() switch
            {
                "heading1" or "title" or "tieude1" => "# ",
                "heading2" or "tieude2" => "## ",
                "heading3" or "tieude3" => "### ",
                "listparagraph" => "- ",
                _ => ""
            };
            sb.Append(prefix).AppendLine(text).AppendLine();
        }
        return sb.ToString();
    }

    private static string FromPdf(Stream content)
    {
        using var ms = new MemoryStream();
        content.CopyTo(ms);
        using var pdf = PdfDocument.Open(ms.ToArray());
        var sb = new StringBuilder();
        foreach (var page in pdf.GetPages())
        {
            var text = string.Join(" ", page.GetWords().Select(w => w.Text)).Trim();
            if (text.Length == 0) continue;
            sb.AppendLine($"## Trang {page.Number}").AppendLine().AppendLine(text).AppendLine();
        }
        return sb.ToString();
    }
}
