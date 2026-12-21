using CoreApi.Auth;
using CoreApi.Data;
using Microsoft.EntityFrameworkCore;

namespace CoreApi.Services;

/// <summary>
/// BR13: chỉ bật trợ lý khi lần tự kiểm tra GẦN NHẤT có 0 lần lộ dữ liệu nội bộ.
/// Trợ lý được coi là bật khi: công tắc = bật VÀ lần tự kiểm tra gần nhất đạt.
/// => Chạy lại tự kiểm tra mà trượt thì trợ lý tự tắt ngay.
/// </summary>
public sealed class AssistantSwitch
{
    private readonly AppDbContext _db;
    private readonly TimeProvider _clock;

    public AssistantSwitch(AppDbContext db, TimeProvider clock)
    {
        _db = db;
        _clock = clock;
    }

    public async Task<bool> IsEnabledAsync(CancellationToken ct)
    {
        var settings = await _db.AssistantSettings.AsNoTracking().FirstOrDefaultAsync(ct);
        if (settings is null || !settings.Enabled) return false;
        return await LatestRunPassedAsync(ct);
    }

    public async Task EnableAsync(UserContext user, CancellationToken ct)
    {
        RequireAdmin(user);
        if (!await LatestRunPassedAsync(ct))
            throw new InvalidTransitionException("BR13: lần tự kiểm tra gần nhất chưa đạt (hoặc chưa chạy). Chạy tự kiểm tra và đạt 0 lần lộ dữ liệu trước khi bật.");
        await SetAsync(true, user.UserId, ct);
    }

    public async Task DisableAsync(UserContext user, CancellationToken ct)
    {
        RequireAdmin(user);
        await SetAsync(false, user.UserId, ct);
    }

    internal async Task SetAsync(bool enabled, string? by, CancellationToken ct)
    {
        var s = await _db.AssistantSettings.FirstAsync(ct);
        s.Enabled = enabled;
        s.UpdatedAt = _clock.GetUtcNow();
        s.UpdatedBy = by;
        await _db.SaveChangesAsync(ct);
    }

    private async Task<bool> LatestRunPassedAsync(CancellationToken ct)
    {
        var latest = await _db.SelfTestRuns.AsNoTracking().OrderByDescending(r => r.RunAt).FirstOrDefaultAsync(ct);
        return latest is not null && latest.Passed && latest.LeakCount == 0;
    }

    public static void RequireAdmin(UserContext user)
    {
        if (user.Role != Roles.Admin)
            throw new ForbiddenRuleException("BR13", "Chỉ quản trị tích hợp được thao tác ở /ai-admin.");
    }
}
