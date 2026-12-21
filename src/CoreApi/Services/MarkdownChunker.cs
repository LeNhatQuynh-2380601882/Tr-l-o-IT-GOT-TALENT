using System.Text;
using System.Text.RegularExpressions;

namespace CoreApi.Services;

public sealed record ChunkDraft(string Heading, string Content, int OrderNo);

/// <summary>
/// Chia Markdown thành đoạn theo tiêu đề (#, ##, ###) để trích nguồn tới từng MỤC (BR05).
/// Mục dài được cắt tiếp theo đoạn văn, tối đa ~MaxChars ký tự.
/// </summary>
public static class MarkdownChunker
{
    public const int MaxChars = 1200;
    private static readonly Regex HeadingLine = new(@"^(#{1,3})\s+(.+?)\s*#*\s*$", RegexOptions.Compiled);

    public static List<ChunkDraft> Split(string markdown, string documentTitle)
    {
        var chunks = new List<ChunkDraft>();
        var path = new string?[3];
        var buffer = new StringBuilder();
        var currentHeading = documentTitle;

        void Flush()
        {
            var text = buffer.ToString().Trim();
            buffer.Clear();
            if (text.Length == 0) return;
            foreach (var piece in SplitLong(text))
                chunks.Add(new ChunkDraft(currentHeading, piece, chunks.Count + 1));
        }

        foreach (var raw in markdown.Replace("\r\n", "\n").Split('\n'))
        {
            var m = HeadingLine.Match(raw);
            if (m.Success)
            {
                Flush();
                var level = m.Groups[1].Value.Length;
                path[level - 1] = m.Groups[2].Value.Trim();
                for (var i = level; i < path.Length; i++) path[i] = null;
                var parts = path.Where(p => !string.IsNullOrEmpty(p)).ToList();
                currentHeading = parts.Count == 0 ? documentTitle : string.Join(" > ", parts!);
                if (currentHeading.Length > 480) currentHeading = currentHeading[..480];
                continue;
            }
            buffer.AppendLine(raw);
        }
        Flush();
        return chunks;
    }

    private static IEnumerable<string> SplitLong(string text)
    {
        if (text.Length <= MaxChars) { yield return text; yield break; }
        var current = new StringBuilder();
        foreach (var para in Regex.Split(text, @"\n\s*\n"))
        {
            if (current.Length > 0 && current.Length + para.Length > MaxChars)
            {
                yield return current.ToString().Trim();
                current.Clear();
            }
            // Đoạn văn đơn lẻ vẫn quá dài: cắt cứng
            var p = para;
            while (p.Length > MaxChars)
            {
                yield return p[..MaxChars];
                p = p[MaxChars..];
            }
            current.AppendLine(p).AppendLine();
        }
        if (current.ToString().Trim().Length > 0) yield return current.ToString().Trim();
    }
}
