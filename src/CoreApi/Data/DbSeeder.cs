using CoreApi.Models;
using CoreApi.Services;
using Microsoft.EntityFrameworkCore;

namespace CoreApi.Data;

/// <summary>
/// Nạp dữ liệu mẫu công ty giả từ sample-data/&lt;mã-phòng&gt;/ khi DB chưa có tài liệu nào.
/// Hỗ trợ .md (có front matter), .docx, .pdf. Mức hiển thị lấy theo front matter,
/// hoặc theo tiền tố tên file (quy ước sample-data/README.md):
///   public_*            -> public
///   internal-company_*  -> internal_company
///   internal_*          -> internal_dept
/// Front matter .md (tùy chọn): title, visibility, status (pending|approved), uploaded_by.
/// Tài liệu seed "approved" được ghi 1 dòng document_reviews do "seed" duyệt (giữ vết vòng đời).
/// </summary>
public static class DbSeeder
{
    public static async Task<int> SeedAsync(AppDbContext db, string sampleDataPath, TimeProvider clock, CancellationToken ct = default)
    {
        if (!Directory.Exists(sampleDataPath)) return 0;
        if (await db.Documents.AnyAsync(ct)) return 0;

        var departments = await db.Departments.ToDictionaryAsync(d => d.Code, ct);
        var now = clock.GetUtcNow();
        var count = 0;
        var reviews = new List<DocumentReview>();
        foreach (var (code, dept) in departments)
        {
            var dir = Path.Combine(sampleDataPath, code);
            if (!Directory.Exists(dir)) continue;
            foreach (var file in Directory.GetFiles(dir).OrderBy(f => f, StringComparer.Ordinal))
            {
                var ext = Path.GetExtension(file).ToLowerInvariant();
                if (ext is not (".md" or ".docx" or ".pdf")) continue;

                var meta = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                string markdown;
                if (ext == ".md")
                {
                    var raw = await File.ReadAllTextAsync(file, ct);
                    markdown = ParseFrontMatter(raw, meta);
                }
                else
                {
                    await using var fs = File.OpenRead(file);
                    markdown = DocumentConverter.ToMarkdown(Path.GetFileName(file), fs);
                }

                var fileName = Path.GetFileNameWithoutExtension(file);
                var visibility = meta.GetValueOrDefault("visibility") ?? VisibilityFromName(fileName);
                if (!Visibility.All.Contains(visibility)) continue;
                var status = meta.GetValueOrDefault("status") ?? DocumentStatus.Approved;
                if (status is not (DocumentStatus.Approved or DocumentStatus.Pending)) continue;
                var title = meta.GetValueOrDefault("title") ?? fileName;
                var uploader = meta.GetValueOrDefault("uploaded_by") ?? $"seed-{code}";

                var doc = new Document
                {
                    Id = Guid.NewGuid(), DepartmentId = dept.Id, Title = title, Visibility = visibility,
                    Status = status, UploadedBy = uploader, UploadedAt = now, MarkdownContent = markdown,
                };
                foreach (var c in MarkdownChunker.Split(markdown, title))
                    doc.Chunks.Add(new DocumentChunk { Id = Guid.NewGuid(), DocumentId = doc.Id, Heading = c.Heading, Content = c.Content, OrderNo = c.OrderNo });
                db.Documents.Add(doc);
                if (status == DocumentStatus.Approved)
                    reviews.Add(new DocumentReview
                    {
                        Id = Guid.NewGuid(), DocumentId = doc.Id, ReviewerId = "seed", Decision = DocumentStatus.Approved,
                        Comment = "Dữ liệu mẫu", ReviewedAt = now
                    });
                count++;
            }
        }
        await db.SaveChangesAsync(ct);
        // document_reviews có FK tới documents nhưng model EF không khai báo quan hệ => lưu sau
        db.DocumentReviews.AddRange(reviews);
        await db.SaveChangesAsync(ct);
        return count;
    }

    internal static string VisibilityFromName(string fileName) =>
        fileName.StartsWith("public_", StringComparison.OrdinalIgnoreCase) ? Visibility.Public
        : fileName.StartsWith("internal-company_", StringComparison.OrdinalIgnoreCase) ? Visibility.InternalCompany
        : fileName.StartsWith("internal_", StringComparison.OrdinalIgnoreCase) ? Visibility.InternalDept
        : "";

    internal static string ParseFrontMatter(string raw, Dictionary<string, string> meta)
    {
        raw = raw.Replace("\r\n", "\n");
        if (!raw.StartsWith("---\n")) return raw;
        var end = raw.IndexOf("\n---", 4, StringComparison.Ordinal);
        if (end < 0) return raw;
        foreach (var line in raw[4..end].Split('\n'))
        {
            var i = line.IndexOf(':');
            if (i > 0) meta[line[..i].Trim()] = line[(i + 1)..].Trim().Trim('"');
        }
        var bodyStart = raw.IndexOf('\n', end + 4);
        return bodyStart < 0 ? "" : raw[(bodyStart + 1)..];
    }
}
