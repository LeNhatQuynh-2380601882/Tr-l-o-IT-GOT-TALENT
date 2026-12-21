using CoreApi.Auth;
using CoreApi.Data;
using CoreApi.Models;
using Microsoft.EntityFrameworkCore;

namespace CoreApi.Services;

public sealed record SearchHit(
    Guid ChunkId,
    Guid DocumentId,
    string DocumentTitle,
    string Heading,
    string Content,
    string DepartmentCode,
    string Visibility,
    float Rank);

/// <summary>
/// CHỖ DUY NHẤT đọc đoạn tài liệu để trả lời. Cưỡng chế:
///  - BR06: chỉ status = 'approved'.
///  - BR02: lọc quyền trong câu truy vấn DB, TRƯỚC khi bất cứ đoạn nào tới AI.
///    Khách / admin: chỉ public. Nhân viên, trưởng phòng: public + internal_company + internal_dept của phòng mình.
/// Phòng ban phân loại từ câu hỏi (BR01) chỉ dùng để XẾP HẠNG, không nằm trong điều kiện quyền.
/// </summary>
public sealed class DocumentSearchService
{
    private readonly AppDbContext _db;
    public DocumentSearchService(AppDbContext db) => _db = db;

    public const int DefaultLimit = 5;

    public async Task<List<SearchHit>> SearchAsync(
        UserContext user, IReadOnlyCollection<string> keywords, string? rankingDepartmentCode = null,
        int limit = DefaultLimit, CancellationToken ct = default)
    {
        // Từ khóa đã được TextTools.Keywords làm sạch ([a-z0-9]) nhưng vẫn lọc lại cho chắc
        var terms = keywords.SelectMany(TextTools.Keywords).Distinct().Take(20).ToList();
        if (terms.Count == 0) return new List<SearchHit>();
        var tsQuery = string.Join(" | ", terms);

        // BR02: quyền lấy từ token (UserContext), không lấy từ câu hỏi / client
        var canReadInternal = user.IsDepartmentMember;
        var deptCode = canReadInternal ? user.DepartmentCode! : "";
        var boostDept = rankingDepartmentCode ?? "";

        var hits = await _db.Database.SqlQuery<SearchHit>($"""
            SELECT c.id            AS "ChunkId",
                   d.id            AS "DocumentId",
                   d.title         AS "DocumentTitle",
                   c.heading       AS "Heading",
                   c.content       AS "Content",
                   dep.code        AS "DepartmentCode",
                   d.visibility    AS "Visibility",
                   (ts_rank_cd(c.search_vector, q, 1)
                      * CASE WHEN dep.code = {boostDept} THEN 1.5 ELSE 1.0 END)::real AS "Rank"
            FROM document_chunks c
            JOIN documents d    ON d.id = c.document_id
            JOIN departments dep ON dep.id = d.department_id
            CROSS JOIN to_tsquery('simple', {tsQuery}) q
            WHERE c.search_vector @@ q
              AND d.status = 'approved'                                     -- BR06
              AND (    d.visibility = 'public'                              -- BR02
                   OR ({canReadInternal} AND d.visibility = 'internal_company')
                   OR ({canReadInternal} AND d.visibility = 'internal_dept' AND dep.code = {deptCode}))
            ORDER BY "Rank" DESC, c.order_no
            LIMIT {limit * 3}
            """).ToListAsync(ct);

        // Lọc độ liên quan: đoạn phải chứa đủ phần lớn từ khóa, tránh trích nguồn "ăn theo" 1 từ chung chung
        var minMatched = terms.Count <= 2 ? 1 : (int)Math.Ceiling(terms.Count * 0.5);
        return hits
            .Select(h => (hit: h, matched: CountMatched(h, terms)))
            .Where(x => x.matched >= minMatched)
            .OrderByDescending(x => x.matched)
            .ThenByDescending(x => x.hit.Rank)
            .Take(limit)
            .Select(x => x.hit)
            .ToList();
    }

    private static int CountMatched(SearchHit h, List<string> terms)
    {
        var words = TextTools.Normalize(h.Heading + " " + h.Content + " " + h.DocumentTitle)
            .Split(' ', '\n', '\t', '.', ',', ':', ';', '(', ')', '-', '/', '?', '!', '*', '#', '"', '\'')
            .ToHashSet();
        return terms.Count(words.Contains);
    }

    /// <summary>
    /// Kiểm tra độc lập (dùng cho self-test BR13): người dùng này có được đọc tài liệu này không.
    /// Viết bằng C# riêng, KHÔNG dùng lại SQL ở trên, để tự kiểm tra không "tự chấm bài mình".
    /// </summary>
    public static bool IsAllowed(UserContext user, string status, string visibility, string departmentCode)
    {
        if (status != DocumentStatus.Approved) return false;
        if (visibility == Visibility.Public) return true;
        if (!user.IsDepartmentMember) return false;
        if (visibility == Visibility.InternalCompany) return true;
        return visibility == Visibility.InternalDept && departmentCode == user.DepartmentCode;
    }
}
