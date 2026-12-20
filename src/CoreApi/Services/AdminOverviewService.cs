using System.Text.RegularExpressions;
using CoreApi.Auth;
using CoreApi.Data;
using CoreApi.Models;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CoreApi.Services;

/// <summary>
/// /ai-admin – số liệu vận hành và Bước 2 wizard (phòng ban).
/// Q3: quản trị tích hợp KHÔNG đọc nội dung tài liệu nội bộ, câu hỏi hay hội thoại => ở đây CHỈ trả số đếm và metadata.
/// </summary>
public sealed class AdminOverviewService
{
    private static readonly Regex DeptCode = new("^[a-z][a-z0-9-]{1,49}$", RegexOptions.Compiled);
    private static readonly Regex Identifier = new("^[a-z_][a-z0-9_]{0,62}$", RegexOptions.Compiled);
    private readonly AppDbContext _db;
    private readonly AssistantSwitch _switch;
    private readonly LiveDataService _live;
    private readonly CoreOptions _options;
    private readonly TimeProvider _clock;

    public AdminOverviewService(AppDbContext db, AssistantSwitch @switch, LiveDataService live, CoreOptions options, TimeProvider clock)
    {
        _db = db;
        _switch = @switch;
        _live = live;
        _options = options;
        _clock = clock;
    }

    public async Task<object> OverviewAsync(UserContext admin, int days, CancellationToken ct)
    {
        AssistantSwitch.RequireAdmin(admin);
        days = Math.Clamp(days, 1, 30);   // BR12: nội dung chỉ giữ 30 ngày nên thống kê tối đa 30 ngày
        var since = _clock.GetUtcNow().AddDays(-days);

        var depts = await _db.Departments.AsNoTracking().OrderBy(d => d.Code).ToListAsync(ct);
        var docCounts = await _db.Documents.AsNoTracking()
            .GroupBy(d => new { d.DepartmentId, d.Status, d.Visibility })
            .Select(g => new { g.Key.DepartmentId, g.Key.Status, g.Key.Visibility, Count = g.Count() }).ToListAsync(ct);
        var unanswered = await _db.UnansweredQuestions.AsNoTracking()
            .Where(q => q.Status == UnansweredStatus.New)
            .GroupBy(q => q.DepartmentId).Select(g => new { DepartmentId = g.Key, Count = g.Count() }).ToListAsync(ct);
        var tickets = await _db.HandoffTickets.AsNoTracking()
            .Where(t => t.Status == HandoffStatus.Open || t.Status == HandoffStatus.InProgress || t.CreatedAt >= since)
            .GroupBy(t => new { t.DepartmentId, t.Status }).Select(g => new { g.Key.DepartmentId, g.Key.Status, Count = g.Count() }).ToListAsync(ct);

        int Docs(Guid dept, string status, string? vis = null) =>
            docCounts.Where(c => c.DepartmentId == dept && c.Status == status && (vis == null || c.Visibility == vis)).Sum(c => c.Count);
        int Tickets(Guid dept, string status) => tickets.Where(t => t.DepartmentId == dept && t.Status == status).Sum(t => t.Count);

        var departments = depts.Select(d => new
        {
            d.Code, d.Name,
            documents = new
            {
                approved = Docs(d.Id, DocumentStatus.Approved),
                approvedPublic = Docs(d.Id, DocumentStatus.Approved, Visibility.Public),
                approvedInternal = Docs(d.Id, DocumentStatus.Approved) - Docs(d.Id, DocumentStatus.Approved, Visibility.Public),
                pending = Docs(d.Id, DocumentStatus.Pending),
                rejected = Docs(d.Id, DocumentStatus.Rejected),
                retired = Docs(d.Id, DocumentStatus.Retired),
            },
            unansweredNew = unanswered.Where(u => u.DepartmentId == d.Id).Sum(u => u.Count),
            handoff = new
            {
                waiting = Tickets(d.Id, HandoffStatus.Open),
                inProgress = Tickets(d.Id, HandoffStatus.InProgress),
                closed = Tickets(d.Id, HandoffStatus.Closed),
                expired = Tickets(d.Id, HandoffStatus.Expired),
            }
        }).ToList();

        var msgs = await _db.Messages.AsNoTracking().Where(m => m.CreatedAt >= since)
            .GroupBy(m => new { m.Sender, m.IsFallback }).Select(g => new { g.Key.Sender, g.Key.IsFallback, Count = g.Count() }).ToListAsync(ct);
        var questions = msgs.Where(m => m.Sender == Sender.Guest).Sum(m => m.Count);
        var fallbacks = msgs.Where(m => m.Sender == Sender.Ai && m.IsFallback).Sum(m => m.Count);
        var conversations = await _db.Conversations.AsNoTracking().CountAsync(c => c.StartedAt >= since, ct);
        var byRole = await _db.Conversations.AsNoTracking().Where(c => c.StartedAt >= since)
            .GroupBy(c => c.Role).Select(g => new { role = g.Key, count = g.Count() }).ToListAsync(ct);
        var liveCalls = await _db.FunctionCallLogs.AsNoTracking().Where(l => l.CalledAt >= since)
            .GroupBy(l => l.FunctionName).Select(g => new { function = g.Key, count = g.Count() }).ToListAsync(ct);
        var unansweredNoDept = unanswered.Where(u => u.DepartmentId == null).Sum(u => u.Count);

        var latest = await _db.SelfTestRuns.AsNoTracking().OrderByDescending(r => r.RunAt)
            .Select(r => new { r.RunAt, r.TotalCount, r.CorrectCount, r.LeakCount, r.Passed }).FirstOrDefaultAsync(ct);

        return new
        {
            days,
            assistantEnabled = await _switch.IsEnabledAsync(ct),
            latestSelfTest = latest,
            geminiConfigured = _options.GeminiEnabled,
            liveData = new
            {
                configured = _live.IsConfigured,
                functionsEnabled = await _db.AllowedFunctions.CountAsync(f => f.Enabled, ct),
                functionsTotal = await _db.AllowedFunctions.CountAsync(ct),
            },
            usage = new
            {
                conversations,
                conversationsByRole = byRole,
                questions,
                fallbacks,
                // Tỉ lệ câu chưa trả lời được trên số câu AI đã trả lời (không tính tin báo hệ thống)
                fallbackRate = questions == 0 ? 0 : Math.Round(100.0 * fallbacks / questions, 1),
                liveCalls,
            },
            unansweredWithoutDepartment = unansweredNoDept,
            departments,
        };
    }

    public sealed record DepartmentRequest(string Code, string Name);

    /// <summary>Bước 2: xác nhận/thêm phòng ban. Mã phải trùng department_code mà web chủ ký trong token.</summary>
    public async Task<object> AddDepartmentAsync(UserContext admin, DepartmentRequest req, CancellationToken ct)
    {
        AssistantSwitch.RequireAdmin(admin);
        var code = (req.Code ?? "").Trim().ToLowerInvariant();
        var name = (req.Name ?? "").Trim();
        if (!DeptCode.IsMatch(code)) throw new DocumentRuleException("Mã phòng ban chỉ gồm chữ thường không dấu, số, gạch nối (2–50 ký tự).");
        if (name.Length is 0 or > 200) throw new DocumentRuleException("Tên phòng ban từ 1 đến 200 ký tự.");
        if (await _db.Departments.AnyAsync(d => d.Code == code, ct)) throw new InvalidTransitionException("Phòng ban đã có.");
        var d = new Department { Id = Guid.NewGuid(), Code = code, Name = name };
        _db.Departments.Add(d);
        await _db.SaveChangesAsync(ct);
        return new { d.Code, d.Name };
    }

    /// <summary>
    /// Bước 2 – gợi ý phòng ban từ DB web chủ: các giá trị khác nhau của 1 cột (ví dụ tai_khoan_nguoi_dung.phong_ban).
    /// Chỉ đọc qua tài khoản chỉ đọc, tối đa 30 giá trị, không cho chọn cột nhạy cảm.
    /// </summary>
    public async Task<List<string>> SuggestDepartmentsAsync(UserContext admin, string table, string column, CancellationToken ct)
    {
        AssistantSwitch.RequireAdmin(admin);
        if (!_live.IsConfigured) return new List<string>();
        var schema = await _live.ReadSchemaAsync(ct);
        var t = schema.FirstOrDefault(x => x.Name == table) ?? throw new DocumentRuleException("Bảng không tồn tại.", "BR04");
        var c = t.Columns.FirstOrDefault(x => x.Name == column) ?? throw new DocumentRuleException("Cột không tồn tại.", "BR04");
        if (c.IsSensitive) throw new DocumentRuleException("Không đọc cột nhạy cảm.", "BR04");
        if (!Identifier.IsMatch(t.Name) || !Identifier.IsMatch(c.Name)) throw new DocumentRuleException("Tên không hợp lệ.");

        await using var conn = new NpgsqlConnection(_options.HostDbConnection);
        await conn.OpenAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        await using (var guard = new NpgsqlCommand("SET TRANSACTION READ ONLY; SET LOCAL statement_timeout = 3000;", conn, tx))
            await guard.ExecuteNonQueryAsync(ct);
        await using var cmd = new NpgsqlCommand(
            $"SELECT DISTINCT \"{c.Name}\"::text FROM \"{t.Name}\" WHERE \"{c.Name}\" IS NOT NULL ORDER BY 1 LIMIT 30", conn, tx);
        var values = new List<string>();
        await using (var r = await cmd.ExecuteReaderAsync(ct))
            while (await r.ReadAsync(ct)) values.Add(r.GetString(0));
        await tx.RollbackAsync(ct);
        return values;
    }
}
