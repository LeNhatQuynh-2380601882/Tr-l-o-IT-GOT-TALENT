using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using CoreApi.Auth;
using CoreApi.Services;
using Microsoft.EntityFrameworkCore;

namespace CoreApi.Tests;

/// <summary>
/// Định danh theo website: sub của token ký bằng khóa website (có kid) chỉ có nghĩa trong website đó.
/// Lõi đổi thành "{kid}:{sub}" để người dùng "1" của website A khác người dùng "1" của website B
/// và khác người dùng "1" của web demo (khóa chính). Hàm "của tôi" (lọc theo sub trên DB web demo)
/// không cho token website gọi.
/// </summary>
public class SiteIdentityTests : IAsyncLifetime
{
    private const string KeyA = "site_key_a_0123456789_abcdefghijklmnop";
    private const string KeyB = "site_key_b_0123456789_abcdefghijklmnop";
    private TestApp _app = null!;

    public async Task InitializeAsync() =>
        _app = await TestApp.StartAsync(withHostDb: true, siteKeys: $"siteA:{KeyA},siteB:{KeyB}");
    public async Task DisposeAsync() => await _app.DisposeAsync();

    private HttpClient SiteStaff(string kid, string key, string sub, string dept = "ky-thuat") =>
        _app.Client(TestApp.Token(sub, "staff", dept, key: key, kid: kid));

    private async Task<string?> HostUserIdOf(string session)
    {
        await using var db = _app.NewDb();
        return await db.Conversations.Where(c => c.SessionId == session).Select(c => c.HostUserId).SingleAsync();
    }

    [Fact]
    public async Task Same_sub_on_two_sites_gets_different_user_ids()
    {
        var sa = TestApp.NewSession();
        var sb = TestApp.NewSession();
        await TestApp.AskAsync(SiteStaff("siteA", KeyA, "1"), "Quy trình nghỉ phép thế nào?", sa);
        await TestApp.AskAsync(SiteStaff("siteB", KeyB, "1"), "Quy trình nghỉ phép thế nào?", sb);

        Assert.Equal("siteA:1", await HostUserIdOf(sa));
        Assert.Equal("siteB:1", await HostUserIdOf(sb));
    }

    [Fact]
    public async Task Main_key_token_user_id_unchanged()
    {
        var s = TestApp.NewSession();
        await TestApp.AskAsync(_app.Staff("ky-thuat", "1"), "Quy trình nghỉ phép thế nào?", s);

        Assert.Equal("1", await HostUserIdOf(s));
    }

    [Fact]
    public async Task Site_A_history_not_visible_to_site_B_or_main_key_same_sub()
    {
        var s = TestApp.NewSession();
        await TestApp.AskAsync(SiteStaff("siteA", KeyA, "1"), "Quy trình nghỉ phép thế nào?", s);

        var fromB = await SiteStaff("siteB", KeyB, "1").GetAsync($"/api/chat/{s}/messages");
        var fromMain = await _app.Staff("ky-thuat", "1").GetAsync($"/api/chat/{s}/messages");
        var fromA = await SiteStaff("siteA", KeyA, "1").GetAsync($"/api/chat/{s}/messages");

        Assert.Equal(HttpStatusCode.Forbidden, fromB.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, fromMain.StatusCode);
        Assert.Equal(HttpStatusCode.OK, fromA.StatusCode);
    }

    [Fact]
    public async Task Site_A_handoff_cannot_be_opened_by_site_B_same_sub()
    {
        var s = TestApp.NewSession();
        await TestApp.AskAsync(SiteStaff("siteA", KeyA, "1"), "Quy trình nghỉ phép thế nào?", s);

        var fromB = await SiteStaff("siteB", KeyB, "1")
            .PostAsJsonAsync("/api/chat/handoff", new { sessionId = s, departmentCode = "ky-thuat" });

        Assert.Equal(HttpStatusCode.Forbidden, fromB.StatusCode);
    }

    [Fact]
    public async Task Forged_site_marker_in_main_key_payload_is_ignored()
    {
        // Payload tự đặt claim đánh dấu website: lõi phải bỏ, không tin
        var s = TestApp.NewSession();
        var token = TestApp.Token("1", "staff", "ky-thuat", extra: new() { [SiteKeyPolicy.SiteClaim] = "siteA" });
        await TestApp.AskAsync(_app.Client(token), "Quy trình nghỉ phép thế nào?", s);

        Assert.Equal("1", await HostUserIdOf(s));
    }

    [Fact]
    public void FilterByUser_function_denied_for_site_user_allowed_for_main_key_user()
    {
        var site = new UserContext("siteA:nv-ky-thuat", "ky-thuat", Roles.Staff, SiteId: "siteA");
        var main = new UserContext("nv-ky-thuat", "ky-thuat", Roles.Staff);

        Assert.False(LiveDataService.IsAllowed(site, true, "public", null, filterByUser: true));
        Assert.True(LiveDataService.IsAllowed(main, true, "public", null, filterByUser: true));
        Assert.True(LiveDataService.IsAllowed(site, true, "public", null, filterByUser: false));
    }

    [Fact]
    public async Task Site_token_asking_my_tickets_gets_no_live_data()
    {
        // Cùng sub với nhân viên trong DB web demo, nhưng là người của website khác => không được xem phiếu
        var r = await TestApp.AskAsync(SiteStaff("siteA", KeyA, "nv-ky-thuat"), "Cho tôi xem phiếu hỗ trợ của tôi");

        Assert.DoesNotContain(r["sources"]!.AsArray(), x => x!["kind"]!.GetValue<string>() == "live");
        Assert.DoesNotContain("PH-1001", r.Answer());
        var main = await TestApp.AskAsync(_app.Staff("ky-thuat", "nv-ky-thuat"), "Cho tôi xem phiếu hỗ trợ của tôi");
        Assert.Contains("PH-1001", main.Answer());
    }

    [Fact]
    public async Task Site_token_direct_call_to_my_function_is_forbidden()
    {
        var svc = _app.Service<LiveDataService>(out var scope);
        using (scope)
            await Assert.ThrowsAsync<ForbiddenRuleException>(() => svc.CallAsync(
                new UserContext("siteA:nv-ky-thuat", "ky-thuat", Roles.Staff, SiteId: "siteA"),
                "phieu_ho_tro_cua_toi", null, CancellationToken.None));
    }
}
