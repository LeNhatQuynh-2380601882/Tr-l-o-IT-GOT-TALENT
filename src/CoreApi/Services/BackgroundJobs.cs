using CoreApi.Data;
using CoreApi.Models;
using Microsoft.EntityFrameworkCore;

namespace CoreApi.Services;

/// <summary>
/// BR12 (Q7): xóa NỘI DUNG hội thoại sau 30 ngày, GIỮ số liệu thống kê.
/// Không xóa dòng messages (để còn đếm số câu, số lần fallback); chỉ thay nội dung bằng chuỗi cố định
/// và xóa trích nguồn. Đánh dấu conversations.purged_at.
/// </summary>
public sealed class RetentionService
{
    public const string PurgedContent = "[đã xóa sau 30 ngày]";
    private readonly AppDbContext _db;
    private readonly TimeProvider _clock;

    public RetentionService(AppDbContext db, TimeProvider clock)
    {
        _db = db;
        _clock = clock;
    }

    public async Task<int> PurgeExpiredAsync(CancellationToken ct)
    {
        var now = _clock.GetUtcNow();
        var ids = await _db.Conversations
            .Where(c => c.PurgedAt == null && c.PurgeAfter <= now)
            .Select(c => c.Id).ToListAsync(ct);
        if (ids.Count == 0) return 0;

        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        var messageIds = _db.Messages.Where(m => ids.Contains(m.ConversationId)).Select(m => m.Id);
        await _db.MessageCitations.Where(c => messageIds.Contains(c.MessageId)).ExecuteDeleteAsync(ct);
        await _db.Messages.Where(m => ids.Contains(m.ConversationId))
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.Content, PurgedContent), ct);
        // Tóm tắt ca chuyển người thật cũng là nội dung hội thoại -> xóa chữ, giữ trạng thái
        await _db.HandoffTickets.Where(t => ids.Contains(t.ConversationId))
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.Summary, PurgedContent), ct);
        await _db.Conversations.Where(c => ids.Contains(c.Id))
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.PurgedAt, now), ct);
        await tx.CommitAsync(ct);
        return ids.Count;
    }
}

/// <summary>Chạy định kỳ: hết hạn yêu cầu gặp nhân viên (10 phút) và xóa nội dung hội thoại cũ (BR12).</summary>
public sealed class MaintenanceJob : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<MaintenanceJob> _log;
    private readonly TimeSpan _interval;

    public MaintenanceJob(IServiceScopeFactory scopes, ILogger<MaintenanceJob> log, TimeSpan? interval = null)
    {
        _scopes = scopes;
        _log = log;
        _interval = interval ?? TimeSpan.FromSeconds(30);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = _scopes.CreateScope();
                var expired = await scope.ServiceProvider.GetRequiredService<HandoffService>().ExpireOverdueAsync(stoppingToken);
                var purged = await scope.ServiceProvider.GetRequiredService<RetentionService>().PurgeExpiredAsync(stoppingToken);
                if (expired + purged > 0) _log.LogInformation("Bảo trì: {Expired} yêu cầu hết hạn, {Purged} hội thoại đã xóa nội dung", expired, purged);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                _log.LogWarning("Bảo trì lỗi: {Type}", ex.GetType().Name);
            }
            try { await Task.Delay(_interval, stoppingToken); } catch (OperationCanceledException) { break; }
        }
    }
}
