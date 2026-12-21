using CoreApi.Auth;
using CoreApi.Data;
using CoreApi.Models;
using Microsoft.EntityFrameworkCore;

namespace CoreApi.Services;

public sealed record TicketDto(
    Guid Id, string DepartmentCode, string Summary, string Status, string? AssignedStaffId,
    DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt);

public sealed record ChatMessageDto(Guid Id, string Sender, string Content, bool IsFallback, DateTimeOffset CreatedAt);

/// <summary>
/// Chuyển người thật (mục 3.2 bản chốt). BR07: chỉ nhân viên đúng phòng xem/nhận; lưu ở DB lõi.
/// Q5: không xin tên/sđt (BR10 không áp dụng). Q6: hết hạn sau 10 phút không ai nhận.
/// Mọi đổi status ca chuyển đi qua các câu UPDATE có điều kiện trong lớp này.
/// </summary>
public sealed class HandoffService
{
    public static readonly TimeSpan OpenTimeout = TimeSpan.FromMinutes(10);

    public const string BusyMessageVi = "Hiện nhân viên đang bận, chưa thể nhận cuộc trò chuyện. Câu hỏi của bạn đã được ghi lại để phòng phụ trách bổ sung. Bạn có thể tiếp tục hỏi trợ lý AI.";
    public const string HandoffNoticeVi = "Đã chuyển bạn sang nhân viên thật. Từ giờ người trả lời là nhân viên, không phải AI.";
    public const string ClosedNoticeVi = "Nhân viên đã kết thúc hỗ trợ. Bạn đang trò chuyện lại với trợ lý AI.";

    private readonly AppDbContext _db;
    private readonly TimeProvider _clock;

    public HandoffService(AppDbContext db, TimeProvider clock)
    {
        _db = db;
        _clock = clock;
    }

    /// <summary>Khách/nhân viên yêu cầu gặp người thật trong phiên của mình.</summary>
    public async Task<TicketDto> CreateAsync(UserContext user, string sessionId, string departmentCode, CancellationToken ct)
    {
        var conversation = await _db.Conversations.FirstOrDefaultAsync(c => c.SessionId == sessionId, ct)
                           ?? throw new NotFoundException("Không tìm thấy phiên chat.");
        if (conversation.HostUserId != user.UserId || conversation.Role != user.Role)
            throw new ForbiddenRuleException("BR07", "Phiên chat này thuộc người dùng khác.");

        // Phòng nhận ca chỉ là định tuyến, không cấp quyền gì cho người hỏi
        var dept = await _db.Departments.FirstOrDefaultAsync(d => d.Code == departmentCode, ct)
                   ?? throw new DocumentRuleException("Phòng ban không tồn tại.");

        var existing = await _db.HandoffTickets.AsNoTracking().FirstOrDefaultAsync(t =>
            t.ConversationId == conversation.Id &&
            (t.Status == HandoffStatus.Open || t.Status == HandoffStatus.InProgress), ct);
        if (existing is not null) return ToDto(existing, dept.Code);

        var now = _clock.GetUtcNow();
        var ticket = new HandoffTicket
        {
            Id = Guid.NewGuid(), ConversationId = conversation.Id, DepartmentId = dept.Id,
            Summary = await SummarizeAsync(conversation.Id, ct), Status = HandoffStatus.Open,
            CreatedAt = now, ExpiresAt = now + OpenTimeout,
        };
        _db.HandoffTickets.Add(ticket);
        await _db.SaveChangesAsync(ct);
        return ToDto(ticket, dept.Code);
    }

    /// <summary>Hàng đợi của phòng mình (BR07). Phòng lấy từ token.</summary>
    public async Task<List<TicketDto>> QueueAsync(UserContext user, CancellationToken ct)
    {
        RequireDepartmentMember(user);
        await ExpireOverdueAsync(ct);
        return await _db.HandoffTickets.AsNoTracking()
            .Join(_db.Departments, t => t.DepartmentId, d => d.Id, (t, d) => new { t, d })
            .Where(x => x.d.Code == user.DepartmentCode &&
                        (x.t.Status == HandoffStatus.Open ||
                         (x.t.Status == HandoffStatus.InProgress && x.t.AssignedStaffId == user.UserId)))
            .OrderBy(x => x.t.CreatedAt)
            .Select(x => new TicketDto(x.t.Id, x.d.Code, x.t.Summary, x.t.Status, x.t.AssignedStaffId, x.t.CreatedAt, x.t.ExpiresAt))
            .ToListAsync(ct);
    }

    /// <summary>open -> in_progress. UPDATE có điều kiện nên 2 người bấm cùng lúc chỉ 1 người nhận được (RB04).</summary>
    public async Task<TicketDto> ClaimAsync(UserContext user, Guid ticketId, CancellationToken ct)
    {
        var (ticket, deptCode) = await LoadOwnDepartmentTicketAsync(user, ticketId, ct);
        var now = _clock.GetUtcNow();
        var updated = await _db.HandoffTickets
            .Where(t => t.Id == ticketId && t.Status == HandoffStatus.Open && t.ExpiresAt > now)
            .ExecuteUpdateAsync(s => s
                .SetProperty(t => t.Status, HandoffStatus.InProgress)
                .SetProperty(t => t.AssignedStaffId, user.UserId), ct);
        if (updated == 0)
        {
            await ExpireOverdueAsync(ct);
            throw new InvalidTransitionException("Ca này đã có người nhận, đã đóng hoặc đã hết hạn.");
        }
        // BR08: báo rõ cho khách là đã chuyển sang người thật
        await AddSystemMessageAsync(ticket.ConversationId, HandoffNoticeVi, ct);
        ticket.Status = HandoffStatus.InProgress;
        ticket.AssignedStaffId = user.UserId;
        return ToDto(ticket, deptCode);
    }

    public async Task<ChatMessageDto> ReplyAsync(UserContext user, Guid ticketId, string content, CancellationToken ct)
    {
        content = (content ?? "").Trim();
        if (content.Length is 0 or > 2000) throw new DocumentRuleException("Tin nhắn phải từ 1 đến 2000 ký tự.");
        var (ticket, _) = await LoadOwnDepartmentTicketAsync(user, ticketId, ct);
        if (ticket.Status != HandoffStatus.InProgress || ticket.AssignedStaffId != user.UserId)
            throw new ForbiddenRuleException("BR07", "Chỉ nhân viên đang nhận ca mới được trả lời.");
        var msg = new Message
        {
            Id = Guid.NewGuid(), ConversationId = ticket.ConversationId, Sender = Sender.Staff,
            Content = content, CreatedAt = _clock.GetUtcNow()
        };
        _db.Messages.Add(msg);
        await _db.SaveChangesAsync(ct);
        return new ChatMessageDto(msg.Id, msg.Sender, msg.Content, false, msg.CreatedAt);
    }

    /// <summary>in_progress -> closed, chỉ nhân viên đang nhận ca.</summary>
    public async Task<TicketDto> CloseAsync(UserContext user, Guid ticketId, CancellationToken ct)
    {
        var (ticket, deptCode) = await LoadOwnDepartmentTicketAsync(user, ticketId, ct);
        var updated = await _db.HandoffTickets
            .Where(t => t.Id == ticketId && t.Status == HandoffStatus.InProgress && t.AssignedStaffId == user.UserId)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.Status, HandoffStatus.Closed), ct);
        if (updated == 0) throw new InvalidTransitionException("Chỉ nhân viên đang nhận ca mới đóng được ca đang xử lý.");
        await AddSystemMessageAsync(ticket.ConversationId, ClosedNoticeVi, ct);
        ticket.Status = HandoffStatus.Closed;
        return ToDto(ticket, deptCode);
    }

    /// <summary>Tin nhắn của ca (nhân viên đúng phòng đang nhận ca).</summary>
    public async Task<List<ChatMessageDto>> TicketMessagesAsync(UserContext user, Guid ticketId, CancellationToken ct)
    {
        var (ticket, _) = await LoadOwnDepartmentTicketAsync(user, ticketId, ct);
        if (ticket.Status == HandoffStatus.InProgress && ticket.AssignedStaffId != user.UserId)
            throw new ForbiddenRuleException("BR07", "Ca đang do nhân viên khác xử lý.");
        return await MessagesOfAsync(ticket.ConversationId, null, ct);
    }

    /// <summary>
    /// open quá 10 phút -> expired (Q6): báo khách "nhân viên đang bận" + tạo câu chưa trả lời cho phòng đó.
    /// Chạy định kỳ bởi HandoffExpiryJob và mỗi khi đọc hàng đợi / trạng thái.
    /// </summary>
    public async Task<int> ExpireOverdueAsync(CancellationToken ct)
    {
        var now = _clock.GetUtcNow();
        var overdue = await _db.HandoffTickets.AsNoTracking()
            .Where(t => t.Status == HandoffStatus.Open && t.ExpiresAt <= now)
            .ToListAsync(ct);
        var count = 0;
        foreach (var t in overdue)
        {
            var updated = await _db.HandoffTickets
                .Where(x => x.Id == t.Id && x.Status == HandoffStatus.Open)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, HandoffStatus.Expired), ct);
            if (updated == 0) continue; // người khác vừa nhận hoặc job khác đã xử lý
            count++;
            var lastGuest = await _db.Messages.AsNoTracking()
                .Where(m => m.ConversationId == t.ConversationId && m.Sender == Sender.Guest)
                .OrderByDescending(m => m.CreatedAt).Select(m => m.Content).FirstOrDefaultAsync(ct);
            var lang = await _db.Conversations.Where(c => c.Id == t.ConversationId).Select(c => c.Language).FirstAsync(ct);
            _db.UnansweredQuestions.Add(new UnansweredQuestion
            {
                Id = Guid.NewGuid(), DepartmentId = t.DepartmentId,
                QuestionText = PiiRedactor.Redact(lastGuest ?? t.Summary), Language = lang,
                Status = UnansweredStatus.New, CreatedAt = now
            });
            _db.Messages.Add(new Message
            {
                Id = Guid.NewGuid(), ConversationId = t.ConversationId, Sender = Sender.Ai,
                Content = BusyMessageVi, CreatedAt = now
            });
            await _db.SaveChangesAsync(ct);
        }
        return count;
    }

    /// <summary>Trạng thái ca của 1 phiên (phía khách).</summary>
    public async Task<TicketDto?> ActiveOrLatestForSessionAsync(Guid conversationId, CancellationToken ct)
    {
        await ExpireOverdueAsync(ct);
        return await _db.HandoffTickets.AsNoTracking()
            .Where(t => t.ConversationId == conversationId)
            .OrderByDescending(t => t.CreatedAt)
            .Join(_db.Departments, t => t.DepartmentId, d => d.Id, (t, d) =>
                new TicketDto(t.Id, d.Code, t.Summary, t.Status, null, t.CreatedAt, t.ExpiresAt))
            .FirstOrDefaultAsync(ct);
    }

    public async Task<List<ChatMessageDto>> MessagesOfAsync(Guid conversationId, DateTimeOffset? after, CancellationToken ct)
    {
        var q = _db.Messages.AsNoTracking().Where(m => m.ConversationId == conversationId);
        if (after is not null) q = q.Where(m => m.CreatedAt > after);
        return await q.OrderBy(m => m.CreatedAt)
            .Select(m => new ChatMessageDto(m.Id, m.Sender, m.Content, m.IsFallback, m.CreatedAt))
            .ToListAsync(ct);
    }

    private async Task<(HandoffTicket ticket, string deptCode)> LoadOwnDepartmentTicketAsync(UserContext user, Guid id, CancellationToken ct)
    {
        RequireDepartmentMember(user);
        var row = await _db.HandoffTickets.AsNoTracking()
            .Join(_db.Departments, t => t.DepartmentId, d => d.Id, (t, d) => new { t, d.Code })
            .FirstOrDefaultAsync(x => x.t.Id == id, ct);
        // BR07: ca phòng khác => trả 404 như không tồn tại, không lộ là có ca
        if (row is null || row.Code != user.DepartmentCode) throw new NotFoundException("Không tìm thấy ca chuyển.");
        return (row.t, row.Code);
    }

    private static void RequireDepartmentMember(UserContext user)
    {
        if (!user.IsDepartmentMember)
            throw new ForbiddenRuleException("BR07", "Chỉ nhân viên của phòng ban mới xem/nhận ca chuyển.");
    }

    private async Task AddSystemMessageAsync(Guid conversationId, string text, CancellationToken ct)
    {
        _db.Messages.Add(new Message
        {
            Id = Guid.NewGuid(), ConversationId = conversationId, Sender = Sender.Ai,
            Content = text, CreatedAt = _clock.GetUtcNow()
        });
        await _db.SaveChangesAsync(ct);
    }

    /// <summary>Tóm tắt không dùng AI: các câu hỏi gần nhất của khách (không gửi hội thoại ra ngoài).</summary>
    private async Task<string> SummarizeAsync(Guid conversationId, CancellationToken ct)
    {
        var questions = await _db.Messages.AsNoTracking()
            .Where(m => m.ConversationId == conversationId && m.Sender == Sender.Guest)
            .OrderByDescending(m => m.CreatedAt).Take(5).Select(m => m.Content).ToListAsync(ct);
        questions.Reverse();
        if (questions.Count == 0) return "Khách yêu cầu gặp nhân viên (chưa hỏi gì).";
        var text = "Khách đã hỏi: " + string.Join(" | ", questions.Select(q => q.Length > 200 ? q[..200] + "…" : q));
        return text.Length > 1000 ? text[..1000] : text;
    }

    private static TicketDto ToDto(HandoffTicket t, string deptCode) =>
        new(t.Id, deptCode, t.Summary, t.Status, t.AssignedStaffId, t.CreatedAt, t.ExpiresAt);
}
