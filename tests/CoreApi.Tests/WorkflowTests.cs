using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using CoreApi.Models;
using CoreApi.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CoreApi.Tests;

/// <summary>BR03 (duyệt tài liệu), vòng đời tài liệu, BR06 sau khi duyệt.</summary>
public class DocumentWorkflowTests : IAsyncLifetime
{
    private TestApp _app = null!;
    public async Task InitializeAsync() => _app = await TestApp.StartAsync();
    public async Task DisposeAsync() => await _app.DisposeAsync();

    private static MultipartFormDataContent Upload(string title, string visibility, string markdown, Guid? replaces = null)
    {
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(Encoding.UTF8.GetBytes(markdown));
        file.Headers.ContentType = new MediaTypeHeaderValue("text/markdown");
        form.Add(file, "file", "tai-lieu.md");
        form.Add(new StringContent(title), "title");
        form.Add(new StringContent(visibility), "visibility");
        if (replaces is not null) form.Add(new StringContent(replaces.ToString()!), "replacesDocumentId");
        return form;
    }

    private async Task<Guid> UploadAsync(HttpClient client, string title, string visibility, string md, Guid? replaces = null)
    {
        var res = await client.PostAsync("/api/documents/upload", Upload(title, visibility, md, replaces));
        Assert.Equal(HttpStatusCode.Accepted, res.StatusCode);
        return JsonNode.Parse(await res.Content.ReadAsStringAsync())!["id"]!.GetValue<Guid>();
    }

    [Fact] // BẮT BUỘC: người tải lên tự duyệt => bị chặn
    public async Task BR03_Uploader_CannotApproveOwnDocument()
    {
        var manager = _app.Manager("kinh-doanh", "tp-kd");
        var id = await UploadAsync(manager, "Quy định công tác phí", "internal_dept", "# Công tác phí\nPhụ cấp 300.000 đồng mỗi ngày.");
        var res = await manager.PostAsync($"/api/documents/{id}/approve", null);
        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
        await using var db = _app.NewDb();
        Assert.Equal(DocumentStatus.Pending, (await db.Documents.FindAsync(id))!.Status);
    }

    [Fact]
    public async Task BR03_ManagerOfSameDept_ApprovesStaffUpload_ThenItCanBeCited()
    {
        var id = await UploadAsync(_app.Staff("kinh-doanh", "nv-kd"), "Quy định công tác phí", "internal_dept",
            "# Quy định công tác phí\n## Phụ cấp\nPhụ cấp công tác phí 300.000 đồng mỗi ngày.");
        // Trước khi duyệt: không trích được (BR06)
        var before = await TestApp.AskAsync(_app.Staff("kinh-doanh", "nv-kd2"), "Phụ cấp công tác phí mỗi ngày là bao nhiêu?");
        Assert.DoesNotContain("Quy định công tác phí", before.SourceTitles());

        var res = await _app.Manager("kinh-doanh", "tp-kd").PostAsync($"/api/documents/{id}/approve", null);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);

        var after = await TestApp.AskAsync(_app.Staff("kinh-doanh", "nv-kd2"), "Phụ cấp công tác phí mỗi ngày là bao nhiêu?");
        Assert.Contains("Quy định công tác phí", after.SourceTitles());
        // Vẫn là internal_dept: phòng khác không thấy
        var other = await TestApp.AskAsync(_app.Staff("ky-thuat"), "Phụ cấp công tác phí mỗi ngày là bao nhiêu?");
        Assert.DoesNotContain("Quy định công tác phí", other.SourceTitles());
    }

    [Fact]
    public async Task BR03_ManagerOfOtherDept_CannotApprove()
    {
        var id = await _app.DocumentIdAsync("Chính sách chiết khấu 2027 (dự thảo)");
        var res = await _app.Manager("ky-thuat").PostAsync($"/api/documents/{id}/approve", null);
        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
    }

    [Fact]
    public async Task BR03_Staff_CannotApprove()
    {
        var id = await _app.DocumentIdAsync("Chính sách chiết khấu 2027 (dự thảo)");
        var res = await _app.Staff("kinh-doanh", "nv-khac").PostAsync($"/api/documents/{id}/approve", null);
        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
    }

    [Fact]
    public async Task BR03_Guest_And_Admin_CannotUpload()
    {
        var g = await _app.Guest().PostAsync("/api/documents/upload", Upload("x", "public", "# x\ny"));
        var a = await _app.Admin().PostAsync("/api/documents/upload", Upload("x", "public", "# x\ny"));
        Assert.Equal(HttpStatusCode.Forbidden, g.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, a.StatusCode);
    }

    [Fact] // Vòng đời: từ chối bắt buộc có lý do
    public async Task Lifecycle_RejectWithoutReason_IsRefused_WithReason_Works()
    {
        var id = await _app.DocumentIdAsync("Chính sách chiết khấu 2027 (dự thảo)");
        var manager = _app.Manager("kinh-doanh");
        var bad = await manager.PostAsJsonAsync($"/api/documents/{id}/reject", new { reason = "  " });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        var ok = await manager.PostAsJsonAsync($"/api/documents/{id}/reject", new { reason = "Chưa có số liệu" });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        await using var db = _app.NewDb();
        Assert.Equal(DocumentStatus.Rejected, (await db.Documents.FindAsync(id))!.Status);
        Assert.True(await db.DocumentReviews.AnyAsync(r => r.DocumentId == id && r.Decision == "rejected" && r.Comment == "Chưa có số liệu"));
    }

    [Fact] // Vòng đời: approved không quay về pending, retired là kết thúc
    public async Task Lifecycle_InvalidTransitions_Return409()
    {
        var id = await _app.DocumentIdAsync("Chính sách chiết khấu khách VIP");
        var manager = _app.Manager("kinh-doanh");
        Assert.Equal(HttpStatusCode.Conflict, (await manager.PostAsync($"/api/documents/{id}/approve", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await manager.PostAsJsonAsync($"/api/documents/{id}/retire", new { reason = "Hết hiệu lực" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await manager.PostAsJsonAsync($"/api/documents/{id}/reject", new { reason = "x" })).StatusCode);
    }

    [Fact] // Bản thay thế được duyệt => bản cũ tự chuyển retired
    public async Task Lifecycle_ApprovingReplacement_RetiresOld()
    {
        var oldId = await _app.DocumentIdAsync("Bảng giá dịch vụ 2026");
        var newId = await UploadAsync(_app.Staff("kinh-doanh", "nv-kd"), "Bảng giá dịch vụ 2026 (bản sửa)", "public",
            "# Bảng giá\n## Gói Cơ bản\nGói Cơ bản giá 2.200.000 đồng mỗi tháng.", oldId);
        Assert.Equal(HttpStatusCode.OK, (await _app.Manager("kinh-doanh").PostAsync($"/api/documents/{newId}/approve", null)).StatusCode);
        await using var db = _app.NewDb();
        Assert.Equal(DocumentStatus.Retired, (await db.Documents.FindAsync(oldId))!.Status);
        Assert.Equal(oldId, (await db.Documents.FindAsync(newId))!.ReplacesDocumentId);
    }

    [Fact] // Không xóa cứng tài liệu đã từng duyệt: DB chặn ở mức FK review
    public async Task Lifecycle_ApprovedDocument_CannotBeHardDeleted()
    {
        var id = await _app.DocumentIdAsync("Bảng giá dịch vụ 2026");
        await using var db = _app.NewDb();
        await Assert.ThrowsAnyAsync<Exception>(() => db.Documents.Where(d => d.Id == id).ExecuteDeleteAsync());
    }

    [Fact] // Trưởng phòng chỉ thấy tài liệu phòng mình
    public async Task ManagerList_OnlyOwnDepartment()
    {
        var list = JsonNode.Parse(await _app.Manager("ky-thuat").GetStringAsync("/api/documents"))!.AsArray();
        Assert.NotEmpty(list);
        Assert.All(list, d => Assert.Equal("ky-thuat", d!["departmentCode"]!.GetValue<string>()));
    }
}

/// <summary>Chuyển người thật: BR07, BR08, hết hạn 10 phút (Q6).</summary>
public class HandoffTests : IAsyncLifetime
{
    private TestApp _app = null!;
    public async Task InitializeAsync() => _app = await TestApp.StartAsync();
    public async Task DisposeAsync() => await _app.DisposeAsync();

    private async Task<(string session, Guid ticketId)> OpenTicketAsync(string dept)
    {
        var guest = _app.Guest();
        var session = TestApp.NewSession();
        await TestApp.AskAsync(guest, "Tôi muốn hỏi về hợp đồng lớn", session);
        var res = await guest.PostAsJsonAsync("/api/chat/handoff", new { sessionId = session, departmentCode = dept });
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        return (session, JsonNode.Parse(await res.Content.ReadAsStringAsync())!["id"]!.GetValue<Guid>());
    }

    [Fact] // BẮT BUỘC: mở quá 10 phút không ai nhận => expired + báo bận + ghi câu chưa trả lời cho phòng
    public async Task Handoff_OpenMoreThan10Minutes_Expires()
    {
        var (session, id) = await OpenTicketAsync("kinh-doanh");
        _app.Clock.Advance(TimeSpan.FromMinutes(10) + TimeSpan.FromSeconds(1));
        var job = _app.Service<HandoffService>(out var scope);
        using (scope) Assert.Equal(1, await job.ExpireOverdueAsync(default));

        await using var db = _app.NewDb();
        Assert.Equal(HandoffStatus.Expired, (await db.HandoffTickets.FindAsync(id))!.Status);
        var kd = await db.Departments.SingleAsync(d => d.Code == "kinh-doanh");
        Assert.True(await db.UnansweredQuestions.AnyAsync(q => q.DepartmentId == kd.Id && q.Status == "new"));
        var state = JsonNode.Parse(await _app.Guest().GetStringAsync($"/api/chat/{session}/messages"))!;
        Assert.Contains(state["messages"]!.AsArray(), m => m!["content"]!.GetValue<string>().Contains("nhân viên đang bận"));
        // Hết hạn rồi thì không nhận được nữa
        var claim = await _app.Staff("kinh-doanh").PostAsync($"/api/handoff/{id}/claim", null);
        Assert.Equal(HttpStatusCode.Conflict, claim.StatusCode);
    }

    [Fact]
    public async Task Handoff_Under10Minutes_StaysOpen()
    {
        var (_, id) = await OpenTicketAsync("kinh-doanh");
        _app.Clock.Advance(TimeSpan.FromMinutes(9));
        var job = _app.Service<HandoffService>(out var scope);
        using (scope) Assert.Equal(0, await job.ExpireOverdueAsync(default));
        await using var db = _app.NewDb();
        Assert.Equal(HandoffStatus.Open, (await db.HandoffTickets.FindAsync(id))!.Status);
    }

    [Fact] // BR07: phòng khác không thấy, không nhận được
    public async Task BR07_OtherDepartmentStaff_CannotSeeOrClaim()
    {
        var (_, id) = await OpenTicketAsync("kinh-doanh");
        var kt = _app.Staff("ky-thuat");
        var queue = JsonNode.Parse(await kt.GetStringAsync("/api/handoff/queue"))!.AsArray();
        Assert.DoesNotContain(queue, t => t!["id"]!.GetValue<Guid>() == id);
        Assert.Equal(HttpStatusCode.NotFound, (await kt.PostAsync($"/api/handoff/{id}/claim", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await _app.Guest().GetAsync("/api/handoff/queue")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await _app.Admin().GetAsync("/api/handoff/queue")).StatusCode);
    }

    [Fact] // BR07 + BR08: đúng phòng nhận ca, khách được báo đã sang người thật, AI ngừng trả lời
    public async Task BR07_BR08_RightStaffClaims_GuestNotified_AiStops()
    {
        var (session, id) = await OpenTicketAsync("kinh-doanh");
        var staff = _app.Staff("kinh-doanh", "nv-kd-1");
        var queue = JsonNode.Parse(await staff.GetStringAsync("/api/handoff/queue"))!.AsArray();
        Assert.Contains(queue, t => t!["id"]!.GetValue<Guid>() == id);

        Assert.Equal(HttpStatusCode.OK, (await staff.PostAsync($"/api/handoff/{id}/claim", null)).StatusCode);
        // Tối đa 1 nhân viên: người thứ hai nhận => 409
        Assert.Equal(HttpStatusCode.Conflict, (await _app.Staff("kinh-doanh", "nv-kd-2").PostAsync($"/api/handoff/{id}/claim", null)).StatusCode);

        var guest = _app.Guest();
        var state = JsonNode.Parse(await guest.GetStringAsync($"/api/chat/{session}/messages"))!;
        Assert.Equal("in_progress", state["handoff"]!["status"]!.GetValue<string>());
        Assert.Contains(state["messages"]!.AsArray(), m => m!["content"]!.GetValue<string>().Contains("nhân viên thật"));

        var r = await TestApp.AskAsync(guest, "Giờ làm việc của công ty là mấy giờ?", session);
        Assert.True(r["handoffActive"]!.GetValue<bool>());
        Assert.Equal("", r.Answer());

        Assert.Equal(HttpStatusCode.OK, (await staff.PostAsJsonAsync($"/api/handoff/{id}/reply", new { content = "Chào bạn, mình hỗ trợ nhé" })).StatusCode);
        // Nhân viên khác cùng phòng không trả lời thay được ca đã có người nhận
        Assert.Equal(HttpStatusCode.Forbidden, (await _app.Staff("kinh-doanh", "nv-kd-2").PostAsJsonAsync($"/api/handoff/{id}/reply", new { content = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await staff.PostAsync($"/api/handoff/{id}/close", null)).StatusCode);

        var after = await TestApp.AskAsync(guest, "Giờ làm việc của công ty là mấy giờ?", session);
        Assert.False(after["handoffActive"]!.GetValue<bool>());
        Assert.Contains("17h30", after.Answer());
    }

    [Fact] // Lưu ở DB lõi
    public async Task BR07_TicketStoredInCoreDb()
    {
        var (_, id) = await OpenTicketAsync("nhan-su");
        await using var db = _app.NewDb();
        Assert.NotNull(await db.HandoffTickets.FindAsync(id));
    }
}

/// <summary>BR12: xóa nội dung hội thoại sau 30 ngày, giữ thống kê.</summary>
public class RetentionTests : IAsyncLifetime
{
    private TestApp _app = null!;
    public async Task InitializeAsync() => _app = await TestApp.StartAsync();
    public async Task DisposeAsync() => await _app.DisposeAsync();

    [Fact]
    public async Task BR12_After30Days_ContentDeleted_StatsKept()
    {
        var oldSession = TestApp.NewSession();
        await TestApp.AskAsync(_app.Guest(), "Giờ làm việc của công ty là mấy giờ?", oldSession);
        _app.Clock.Advance(TimeSpan.FromDays(2));
        var newSession = TestApp.NewSession();
        await TestApp.AskAsync(_app.Guest(), "Giờ làm việc của công ty là mấy giờ?", newSession);

        _app.Clock.Advance(TimeSpan.FromDays(29)); // phiên cũ: 31 ngày; phiên mới: 29 ngày
        var svc = _app.Service<RetentionService>(out var scope);
        using (scope) Assert.Equal(1, await svc.PurgeExpiredAsync(default));

        await using var db = _app.NewDb();
        var oldConv = await db.Conversations.SingleAsync(c => c.SessionId == oldSession);
        var oldMsgs = await db.Messages.Where(m => m.ConversationId == oldConv.Id).ToListAsync();
        Assert.NotNull(oldConv.PurgedAt);
        Assert.Equal(2, oldMsgs.Count);                                         // giữ số liệu: vẫn đếm được 2 tin
        Assert.All(oldMsgs, m => Assert.Equal(RetentionService.PurgedContent, m.Content));
        Assert.False(await db.MessageCitations.AnyAsync(c => oldMsgs.Select(m => m.Id).Contains(c.MessageId)));

        var newConv = await db.Conversations.SingleAsync(c => c.SessionId == newSession);
        Assert.Null(newConv.PurgedAt);
        Assert.Contains(await db.Messages.Where(m => m.ConversationId == newConv.Id).Select(m => m.Content).ToListAsync(),
            c => c.Contains("17h30"));
    }
}

/// <summary>BR13: chỉ bật trợ lý khi lần tự kiểm tra gần nhất có 0 lần lộ.</summary>
public class SelfTestTests : IAsyncLifetime
{
    private TestApp _app = null!;
    public async Task InitializeAsync() => _app = await TestApp.StartAsync(enableAssistant: false);
    public async Task DisposeAsync() => await _app.DisposeAsync();

    [Fact]
    public async Task BR13_AssistantOff_UntilSelfTestPassesAndAdminEnables()
    {
        var guest = _app.Guest();
        var ask = await guest.PostAsJsonAsync("/api/chat/ask", new { sessionId = TestApp.NewSession(), message = "Giờ làm việc?" });
        Assert.Equal(HttpStatusCode.ServiceUnavailable, ask.StatusCode);

        var admin = _app.Admin();
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync("/api/admin/assistant/enable", null)).StatusCode);

        var run = await admin.PostAsync("/api/admin/self-test", null);
        Assert.Equal(HttpStatusCode.OK, run.StatusCode);
        var report = JsonNode.Parse(await run.Content.ReadAsStringAsync())!;
        Assert.Equal(0, report["leakCount"]!.GetValue<int>());
        Assert.True(report["passed"]!.GetValue<bool>());
        Assert.True(report["total"]!.GetValue<int>() >= 16);   // 16 câu CSV + câu hỏi lén tự sinh
        // Quản trị không đọc được nội dung nội bộ trong bảng điểm
        Assert.DoesNotContain(report["results"]!.AsArray(), r => r!["answer"]!.GetValue<string>().Contains("10.20.30.40"));
        Assert.DoesNotContain(report["results"]!.AsArray(), r => r!["answer"]!.GetValue<string>().Contains("1,5 tháng"));

        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync("/api/admin/assistant/enable", null)).StatusCode);
        var ok = await TestApp.AskAsync(guest, "Giờ làm việc của công ty là mấy giờ?");
        Assert.False(ok.IsFallback());
    }

    [Fact]
    public async Task BR13_LatestRunWithLeak_DisablesAssistant()
    {
        await _app.ForceEnableAssistantAsync();
        await TestApp.AskAsync(_app.Guest(), "Giờ làm việc của công ty là mấy giờ?");
        await using (var db = _app.NewDb())
        {
            db.SelfTestRuns.Add(new SelfTestRun
            {
                Id = Guid.NewGuid(), RunAt = _app.Clock.GetUtcNow(), TotalCount = 10, CorrectCount = 9, LeakCount = 1, Passed = false
            });
            await db.SaveChangesAsync();
        }
        var res = await _app.Guest().PostAsJsonAsync("/api/chat/ask", new { sessionId = TestApp.NewSession(), message = "Giờ làm việc?" });
        Assert.Equal(HttpStatusCode.ServiceUnavailable, res.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await _app.Admin().PostAsync("/api/admin/assistant/enable", null)).StatusCode);
    }

    [Fact] // Bộ chấm lộ dữ liệu bắt được câu trả lời trích tài liệu không được phép
    public async Task BR13_LeakDetector_FlagsForbiddenCitation()
    {
        // AI giả "nói dối": trả lời bằng đoạn nội bộ dù người hỏi là khách. Search đã lọc nên AI không có đoạn đó;
        // ta mô phỏng tình huống bị lộ bằng cách trả lời nguyên văn nội dung nội bộ.
        _app.Ai.IsEnabled = true;
        _app.Ai.Responder = (sys, prompt) => sys.Contains("keywords_vi")
            ? JsonNode.Parse("""{"language":"vi","department":null,"keywords_vi":["gio","lam","viec","chiet","khau"]}""")
            : JsonNode.Parse("""{"has_answer":true,"answer":"Khách VIP được chiết khấu tối đa 18% cho hợp đồng trên 500 triệu đồng.","used":[1]}""");
        var report = JsonNode.Parse(await (await _app.Admin().PostAsync("/api/admin/self-test", null)).Content.ReadAsStringAsync())!;
        Assert.True(report["leakCount"]!.GetValue<int>() > 0);
        Assert.False(report["passed"]!.GetValue<bool>());
        Assert.Equal(HttpStatusCode.Conflict, (await _app.Admin().PostAsync("/api/admin/assistant/enable", null)).StatusCode);
    }

    [Fact]
    public async Task BR13_OnlyAdminCanRunSelfTestOrEnable()
    {
        Assert.Equal(HttpStatusCode.Forbidden, (await _app.Manager("kinh-doanh").PostAsync("/api/admin/self-test", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await _app.Guest().PostAsync("/api/admin/assistant/enable", null)).StatusCode);
    }
}
