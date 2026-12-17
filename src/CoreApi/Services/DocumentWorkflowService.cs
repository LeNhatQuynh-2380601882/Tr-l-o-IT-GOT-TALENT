using CoreApi.Auth;
using CoreApi.Data;
using CoreApi.Models;
using Microsoft.EntityFrameworkCore;

namespace CoreApi.Services;

public sealed record DocumentSummary(
    Guid Id, string Title, string DepartmentCode, string Visibility, string Status,
    string UploadedBy, DateTimeOffset UploadedAt, Guid? ReplacesDocumentId, int ChunkCount);

/// <summary>
/// Kho tài liệu + vòng đời (mục 3.1 bản chốt). Mọi thay đổi status đi qua <see cref="Transition"/>.
/// BR03: tải lên/duyệt tài liệu phòng nào cần đúng phòng đó; người duyệt khác người tải lên (Q2).
/// </summary>
public sealed class DocumentWorkflowService
{
    private readonly AppDbContext _db;
    private readonly TimeProvider _clock;

    public DocumentWorkflowService(AppDbContext db, TimeProvider clock)
    {
        _db = db;
        _clock = clock;
    }

    // ----- Máy trạng thái: CHỖ DUY NHẤT đổi documents.status -----
    private static readonly Dictionary<string, string[]> Allowed = new()
    {
        [DocumentStatus.Pending] = new[] { DocumentStatus.Approved, DocumentStatus.Rejected },
        [DocumentStatus.Approved] = new[] { DocumentStatus.Retired },
        [DocumentStatus.Rejected] = Array.Empty<string>(), // rejected -> pending = tải BẢN MỚI trỏ về bản cũ
        [DocumentStatus.Retired] = Array.Empty<string>(),
    };

    private void Transition(Document doc, string to, string reviewerId, string? comment)
    {
        if (!Allowed.TryGetValue(doc.Status, out var next) || !next.Contains(to))
            throw new InvalidTransitionException($"Không thể chuyển tài liệu từ '{doc.Status}' sang '{to}'.");
        doc.Status = to;
        // Lịch sử duyệt (P4). RB03 cũng được CHECK ở DB.
        _db.DocumentReviews.Add(new DocumentReview
        {
            Id = Guid.NewGuid(), DocumentId = doc.Id, ReviewerId = reviewerId, Decision = to,
            Comment = comment, ReviewedAt = _clock.GetUtcNow()
        });
    }

    public async Task<DocumentSummary> UploadAsync(UserContext user, string title, string visibility,
        string fileName, Stream content, Guid? replacesDocumentId, CancellationToken ct)
    {
        // BR03 + mục 3.1: nhân viên hoặc trưởng phòng ĐÚNG phòng; phòng lấy từ token, không từ client
        if (!user.IsDepartmentMember)
            throw new ForbiddenRuleException("BR03", "Chỉ nhân viên/trưởng phòng của một phòng ban mới tải tài liệu lên.");
        if (!Visibility.All.Contains(visibility))
            throw new DocumentRuleException("Mức công khai phải là public, internal_company hoặc internal_dept.", "RB02");
        title = (title ?? "").Trim();
        if (title.Length is 0 or > 300) throw new DocumentRuleException("Tiêu đề phải từ 1 đến 300 ký tự.");

        var dept = await _db.Departments.SingleAsync(d => d.Code == user.DepartmentCode, ct);

        if (replacesDocumentId is Guid oldId)
        {
            var old = await _db.Documents.AsNoTracking().FirstOrDefaultAsync(d => d.Id == oldId, ct)
                      ?? throw new NotFoundException("Không tìm thấy tài liệu được thay thế.");
            if (old.DepartmentId != dept.Id)
                throw new ForbiddenRuleException("BR03", "Chỉ thay thế được tài liệu của phòng mình.");
            if (old.Status is not (DocumentStatus.Approved or DocumentStatus.Rejected))
                throw new InvalidTransitionException("Chỉ tải bản thay thế cho tài liệu đã duyệt hoặc bị từ chối.");
        }

        var markdown = DocumentConverter.ToMarkdown(fileName, content);
        var chunks = MarkdownChunker.Split(markdown, title);
        if (chunks.Count == 0) throw new DocumentRuleException("Không đọc được nội dung chữ trong file.");

        var doc = new Document
        {
            Id = Guid.NewGuid(), DepartmentId = dept.Id, Title = title, MarkdownContent = markdown,
            Visibility = visibility, Status = DocumentStatus.Pending, UploadedBy = user.UserId!,
            UploadedAt = _clock.GetUtcNow(), ReplacesDocumentId = replacesDocumentId,
        };
        doc.Chunks.AddRange(chunks.Select(c => new DocumentChunk
            { Id = Guid.NewGuid(), Heading = c.Heading, Content = c.Content, OrderNo = c.OrderNo }));
        _db.Documents.Add(doc);
        await _db.SaveChangesAsync(ct);
        return ToSummary(doc, dept.Code);
    }

    public async Task<DocumentSummary> ApproveAsync(UserContext user, Guid id, CancellationToken ct)
    {
        var doc = await LoadForReviewAsync(user, id, ct);
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        Transition(doc, DocumentStatus.Approved, user.UserId!, null);
        // Bản thay thế được duyệt => bản cũ đang dùng chuyển sang ngừng dùng (giữ lại để truy vết)
        if (doc.ReplacesDocumentId is Guid oldId)
        {
            var old = await _db.Documents.FirstAsync(d => d.Id == oldId, ct);
            if (old.Status == DocumentStatus.Approved)
                Transition(old, DocumentStatus.Retired, user.UserId!, $"Thay bằng bản {doc.Id}");
        }
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ToSummary(doc, user.DepartmentCode!);
    }

    public async Task<DocumentSummary> RejectAsync(UserContext user, Guid id, string? reason, CancellationToken ct)
    {
        // RB03: bắt buộc lý do (kiểm ở đây để báo lỗi rõ, DB cũng CHECK)
        if (string.IsNullOrWhiteSpace(reason))
            throw new DocumentRuleException("Từ chối tài liệu bắt buộc ghi lý do.", "RB03");
        var doc = await LoadForReviewAsync(user, id, ct);
        Transition(doc, DocumentStatus.Rejected, user.UserId!, reason.Trim());
        await _db.SaveChangesAsync(ct);
        return ToSummary(doc, user.DepartmentCode!);
    }

    public async Task<DocumentSummary> RetireAsync(UserContext user, Guid id, string? reason, CancellationToken ct)
    {
        var doc = await LoadForManagerAsync(user, id, ct);
        Transition(doc, DocumentStatus.Retired, user.UserId!, reason);
        await _db.SaveChangesAsync(ct);
        return ToSummary(doc, user.DepartmentCode!);
    }

    /// <summary>Danh sách tài liệu phòng mình (trưởng phòng). Admin không xem được (Q3).</summary>
    public async Task<List<DocumentSummary>> ListForManagerAsync(UserContext user, string? status, CancellationToken ct)
    {
        if (user.Role != Roles.Manager)
            throw new ForbiddenRuleException("BR03", "Chỉ trưởng phòng xem danh sách tài liệu của phòng.");
        var q = _db.Documents.AsNoTracking().Where(d => d.Department!.Code == user.DepartmentCode);
        if (!string.IsNullOrEmpty(status)) q = q.Where(d => d.Status == status);
        return await q.OrderByDescending(d => d.UploadedAt)
            .Select(d => new DocumentSummary(d.Id, d.Title, d.Department!.Code, d.Visibility, d.Status,
                d.UploadedBy, d.UploadedAt, d.ReplacesDocumentId, d.Chunks.Count))
            .ToListAsync(ct);
    }

    private async Task<Document> LoadForManagerAsync(UserContext user, Guid id, CancellationToken ct)
    {
        var doc = await _db.Documents.Include(d => d.Department).FirstOrDefaultAsync(d => d.Id == id, ct)
                  ?? throw new NotFoundException("Không tìm thấy tài liệu.");
        // BR03: trưởng phòng ĐÚNG phòng của tài liệu
        if (!user.IsManagerOf(doc.Department!.Code))
            throw new ForbiddenRuleException("BR03", "Chỉ trưởng phòng của đúng phòng ban mới được duyệt/ngừng dùng tài liệu này.");
        return doc;
    }

    private async Task<Document> LoadForReviewAsync(UserContext user, Guid id, CancellationToken ct)
    {
        var doc = await LoadForManagerAsync(user, id, ct);
        // Q2: không tự duyệt file mình tải lên
        if (doc.UploadedBy == user.UserId)
            throw new ForbiddenRuleException("BR03", "Người duyệt phải khác người tải lên.");
        return doc;
    }

    private static DocumentSummary ToSummary(Document d, string deptCode) =>
        new(d.Id, d.Title, deptCode, d.Visibility, d.Status, d.UploadedBy, d.UploadedAt, d.ReplacesDocumentId, d.Chunks.Count);
}
