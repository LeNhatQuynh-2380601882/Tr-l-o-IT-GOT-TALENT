using CoreApi.Auth;
using CoreApi.Data;
using CoreApi.Models;
using Microsoft.EntityFrameworkCore;

namespace CoreApi.Services;

public sealed record UnansweredDto(Guid Id, string? DepartmentCode, string QuestionText, string Language,
    string Status, string? IgnoreReason, DateTimeOffset CreatedAt);

/// <summary>
/// Câu chưa trả lời (mục 3.3): new -> resolved | ignored (ignored bắt buộc lý do).
/// Chỉ trưởng phòng đúng phòng xem/xử lý. Đổi status chỉ ở <see cref="Transition"/>.
/// </summary>
public sealed class UnansweredQuestionService
{
    private readonly AppDbContext _db;
    public UnansweredQuestionService(AppDbContext db) => _db = db;

    public async Task<List<UnansweredDto>> ListAsync(UserContext user, string? status, CancellationToken ct)
    {
        RequireManager(user);
        var q = _db.UnansweredQuestions.AsNoTracking()
            .Join(_db.Departments, u => u.DepartmentId, d => d.Id, (u, d) => new { u, d.Code })
            .Where(x => x.Code == user.DepartmentCode);
        if (!string.IsNullOrEmpty(status)) q = q.Where(x => x.u.Status == status);
        return await q.OrderByDescending(x => x.u.CreatedAt)
            .Select(x => new UnansweredDto(x.u.Id, x.Code, x.u.QuestionText, x.u.Language, x.u.Status, x.u.IgnoreReason, x.u.CreatedAt))
            .ToListAsync(ct);
    }

    public Task ResolveAsync(UserContext user, Guid id, CancellationToken ct) =>
        Transition(user, id, UnansweredStatus.Resolved, null, ct);

    public Task IgnoreAsync(UserContext user, Guid id, string? reason, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(reason))
            throw new DocumentRuleException("Bỏ qua câu hỏi bắt buộc ghi lý do.");
        return Transition(user, id, UnansweredStatus.Ignored, reason.Trim(), ct);
    }

    private async Task Transition(UserContext user, Guid id, string to, string? reason, CancellationToken ct)
    {
        RequireManager(user);
        var row = await _db.UnansweredQuestions
            .Join(_db.Departments, u => u.DepartmentId, d => d.Id, (u, d) => new { u, d.Code })
            .FirstOrDefaultAsync(x => x.u.Id == id, ct);
        if (row is null || row.Code != user.DepartmentCode) throw new NotFoundException("Không tìm thấy câu hỏi.");
        if (row.u.Status != UnansweredStatus.New)
            throw new InvalidTransitionException($"Câu hỏi đã ở trạng thái '{row.u.Status}'.");
        row.u.Status = to;
        row.u.IgnoreReason = reason;
        await _db.SaveChangesAsync(ct);
    }

    private static void RequireManager(UserContext user)
    {
        if (user.Role != Roles.Manager || string.IsNullOrEmpty(user.DepartmentCode))
            throw new ForbiddenRuleException("BR03", "Chỉ trưởng phòng xem và xử lý câu chưa trả lời của phòng mình.");
    }
}
