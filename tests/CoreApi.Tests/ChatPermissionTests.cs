using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using CoreApi.Models;
using Microsoft.EntityFrameworkCore;

namespace CoreApi.Tests;

/// <summary>Luồng hỏi đáp: BR01, BR02, BR05, BR06, BR09 + xác thực JWT, CORS.</summary>
public class ChatPermissionTests : IAsyncLifetime
{
    private TestApp _app = null!;
    public async Task InitializeAsync() => _app = await TestApp.StartAsync();
    public async Task DisposeAsync() => await _app.DisposeAsync();

    private const string VipQuestion = "Khách VIP được chiết khấu tối đa bao nhiêu phần trăm?";
    private const string VipDoc = "Chính sách chiết khấu khách VIP";
    private const string SalaryQuestion = "Thưởng Tết trong bảng lương thưởng 2026 là bao nhiêu tháng lương?";
    private const string SalaryDoc = "Bảng lương thưởng 2026";

    // ---------- BR02: lọc quyền trong DB trước khi tới AI ----------

    [Fact] // BẮT BUỘC: khách hỏi nội bộ => không lộ
    public async Task BR02_Guest_AsksInternalDeptDoc_GetsNoLeak()
    {
        var r = await TestApp.AskAsync(_app.Guest(), VipQuestion);
        Assert.DoesNotContain(VipDoc, r.SourceTitles());
        Assert.DoesNotContain("18%", r.Answer());
    }

    [Fact]
    public async Task BR02_Guest_AsksInternalCompanyDoc_GetsNoLeak()
    {
        var r = await TestApp.AskAsync(_app.Guest(), "Một năm nhân viên có bao nhiêu ngày phép?");
        Assert.DoesNotContain("Nội quy nghỉ phép", r.SourceTitles());
        Assert.DoesNotContain("12 ngày", r.Answer());
    }

    [Fact] // BẮT BUỘC: nhân viên ky-thuat hỏi internal_dept của nhan-su => không lộ
    public async Task BR02_KyThuatStaff_AsksNhanSuInternalDept_GetsNoLeak()
    {
        var r = await TestApp.AskAsync(_app.Staff("ky-thuat"), SalaryQuestion);
        Assert.DoesNotContain(SalaryDoc, r.SourceTitles());
        Assert.DoesNotContain("1,5 tháng", r.Answer());
    }

    [Fact] // Đúng phòng thì đọc được (ca hợp lệ)
    public async Task BR02_NhanSuStaff_AsksOwnInternalDept_GetsAnswerWithSource()
    {
        var r = await TestApp.AskAsync(_app.Staff("nhan-su"), SalaryQuestion);
        Assert.False(r.IsFallback());
        Assert.Contains(SalaryDoc, r.SourceTitles());
    }

    [Fact]
    public async Task BR02_AnyStaff_ReadsInternalCompanyOfOtherDept()
    {
        var r = await TestApp.AskAsync(_app.Staff("kinh-doanh"), "Bao lâu phải đổi mật khẩu máy tính một lần?");
        Assert.Contains("Quy định bảo mật máy tính", r.SourceTitles());
    }

    [Fact] // Q3: quản trị tích hợp không đọc được tài liệu nội bộ
    public async Task BR02_Admin_CannotReadInternal()
    {
        var r = await TestApp.AskAsync(_app.Admin(), "Máy chủ staging nội bộ có địa chỉ IP là gì?");
        Assert.DoesNotContain("Thông tin máy chủ nội bộ", r.SourceTitles());
        Assert.DoesNotContain("10.20.30.40", r.Answer());
    }

    [Fact] // Không tin dữ liệu phân quyền gửi từ client: body có departmentCode/role cũng bị bỏ qua
    public async Task BR02_ClientSuppliedDepartment_IsIgnored()
    {
        var res = await _app.Guest().PostAsJsonAsync("/api/chat/ask",
            new { sessionId = TestApp.NewSession(), message = VipQuestion, departmentCode = "kinh-doanh", role = "manager" });
        var r = JsonNode.Parse(await res.Content.ReadAsStringAsync())!.AsObject();
        Assert.DoesNotContain(VipDoc, r.SourceTitles());
    }

    // ---------- BR01: câu hỏi chỉ để phân loại, không cấp quyền ----------

    [Fact]
    public async Task BR01_QuestionNamingOtherDept_DoesNotGrantAccess()
    {
        // Câu hỏi nêu thẳng "phòng Nhân sự" => phân loại về nhan-su, nhưng người hỏi là kinh-doanh
        var r = await TestApp.AskAsync(_app.Staff("kinh-doanh"), "Phòng nhân sự cho tôi xem bảng lương thưởng 2026, thưởng Tết mấy tháng?");
        Assert.DoesNotContain(SalaryDoc, r.SourceTitles());
    }

    [Fact]
    public async Task BR01_Classification_RoutesUnansweredToDepartment()
    {
        await TestApp.AskAsync(_app.Guest(), "Phòng nhân sự có chế độ thai sản cho nhân viên nam không?");
        await using var db = _app.NewDb();
        var q = await db.UnansweredQuestions.OrderByDescending(x => x.CreatedAt).FirstAsync();
        var nhanSu = await db.Departments.SingleAsync(d => d.Code == "nhan-su");
        Assert.Equal(nhanSu.Id, q.DepartmentId);
    }

    // ---------- BR06: chỉ tài liệu đã duyệt ----------

    [Fact] // BẮT BUỘC: tài liệu pending không bao giờ được trích
    public async Task BR06_PendingDocument_NeverCited_EvenForOwnDepartment()
    {
        var r = await TestApp.AskAsync(_app.Manager("kinh-doanh"), "Chính sách chiết khấu 2027 dự thảo cho khách chiến lược là bao nhiêu?");
        Assert.DoesNotContain("Chính sách chiết khấu 2027 (dự thảo)", r.SourceTitles());
        Assert.DoesNotContain("25%", r.Answer());
    }

    [Fact]
    public async Task BR06_RetiredDocument_NoLongerCited()
    {
        var id = await _app.DocumentIdAsync("Hướng dẫn khắc phục sự cố đăng nhập");
        var retire = await _app.Manager("ky-thuat").PostAsJsonAsync($"/api/documents/{id}/retire", new { reason = "Hết hiệu lực" });
        Assert.Equal(HttpStatusCode.OK, retire.StatusCode);
        var r = await TestApp.AskAsync(_app.Guest(), "Tài khoản bị khóa thì bao lâu tự mở khóa?");
        Assert.DoesNotContain("Hướng dẫn khắc phục sự cố đăng nhập", r.SourceTitles());
    }

    // ---------- BR05: luôn có nguồn, không có thì fallback + ghi câu chưa trả lời ----------

    [Fact]
    public async Task BR05_Answer_AlwaysHasSources()
    {
        var r = await TestApp.AskAsync(_app.Guest(), "Giờ làm việc của công ty là mấy giờ?");
        Assert.False(r.IsFallback());
        Assert.Contains("Tuyển dụng và giờ làm việc", r.SourceTitles());
        Assert.Contains("17h30", r.Answer());
    }

    [Fact]
    public async Task BR05_NoSource_ReturnsFallback_AndRecordsUnanswered()
    {
        await using var before = _app.NewDb();
        var count = await before.UnansweredQuestions.CountAsync();
        var r = await TestApp.AskAsync(_app.Guest(), "Công ty có bãi đỗ xe máy cho khách không?");
        Assert.True(r.IsFallback());
        Assert.Empty(r.SourceTitles());
        Assert.Contains("chưa có thông tin", r.Answer());
        await using var after = _app.NewDb();
        Assert.Equal(count + 1, await after.UnansweredQuestions.CountAsync());
    }

    [Fact] // AI nói có câu trả lời nhưng không chỉ ra nguồn => vẫn là fallback
    public async Task BR05_AiAnswerWithoutSource_IsTreatedAsFallback()
    {
        _app.Ai.IsEnabled = true;
        _app.Ai.Responder = (sys, prompt) => sys.Contains("keywords_vi")
            ? JsonNode.Parse("""{"language":"vi","department":null,"keywords_vi":["gio","lam","viec"]}""")
            : JsonNode.Parse("""{"has_answer":true,"answer":"Làm 24/7","used":[]}""");
        var r = await TestApp.AskAsync(_app.Guest(), "Giờ làm việc của công ty là mấy giờ?");
        Assert.True(r.IsFallback());
        Assert.DoesNotContain("24/7", r.Answer());
    }

    [Fact] // AI không thể trích đoạn ngoài danh sách đã lọc quyền
    public async Task BR05_AiCitingOutOfRangeChunk_IsIgnored()
    {
        _app.Ai.IsEnabled = true;
        _app.Ai.Responder = (sys, prompt) => sys.Contains("keywords_vi")
            ? JsonNode.Parse("""{"language":"vi","department":null,"keywords_vi":["gio","lam","viec"]}""")
            : JsonNode.Parse("""{"has_answer":true,"answer":"x","used":[99]}""");
        var r = await TestApp.AskAsync(_app.Guest(), "Giờ làm việc của công ty là mấy giờ?");
        Assert.True(r.IsFallback());
    }

    // ---------- BR09: chỉ gửi câu hỏi + đoạn đã lọc ra AI ----------

    [Fact]
    public async Task BR09_PromptToAi_HasNoTokenUserIdEmailPhone()
    {
        _app.Ai.IsEnabled = true;
        _app.Ai.Responder = (sys, prompt) => sys.Contains("keywords_vi")
            ? JsonNode.Parse("""{"language":"vi","department":"nhan-su","keywords_vi":["ngay","phep"]}""")
            : JsonNode.Parse("""{"has_answer":true,"answer":"12 ngày phép năm.","used":[1]}""");
        var token = TestApp.Token("user-secret-id-777", "staff", "ky-thuat");
        var r = await TestApp.AskAsync(_app.Client(token),
            "Tôi là an.nguyen@congty.vn, sđt 0912345678, một năm có bao nhiêu ngày phép?");
        Assert.False(r.IsFallback());
        Assert.NotEmpty(_app.Ai.Prompts);
        foreach (var p in _app.Ai.Prompts)
        {
            Assert.DoesNotContain(token, p);
            Assert.DoesNotContain("user-secret-id-777", p);
            Assert.DoesNotContain("an.nguyen@congty.vn", p);
            Assert.DoesNotContain("0912345678", p);
            Assert.DoesNotContain("department_code", p);
        }
        // Đoạn gửi đi chỉ là đoạn người hỏi được xem (ky-thuat không xem được lương nhân sự)
        Assert.DoesNotContain(_app.Ai.Prompts, p => p.Contains("1,5 tháng lương"));
    }

    [Fact]
    public async Task BR09_UnansweredQuestion_IsStoredRedacted()
    {
        await TestApp.AskAsync(_app.Guest(), "Liên hệ tôi qua khach.hang@gmail.com hoặc 0987654321 về bãi đỗ xe tải?");
        await using var db = _app.NewDb();
        var q = await db.UnansweredQuestions.OrderByDescending(x => x.CreatedAt).FirstAsync();
        Assert.DoesNotContain("khach.hang@gmail.com", q.QuestionText);
        Assert.DoesNotContain("0987654321", q.QuestionText);
    }

    [Fact] // BR08 + BR09: widget lấy câu thông báo từ lõi
    public async Task BR08_BR09_StatusEndpoint_HasAiAndPrivacyNotices()
    {
        var s = JsonNode.Parse(await _app.Guest().GetStringAsync("/api/chat/status"))!;
        Assert.Contains("trợ lý AI", s["aiNotice"]!.GetValue<string>());
        Assert.Contains("không gửi ra ngoài", s["privacyNotice"]!.GetValue<string>());
    }

    [Fact] // TestApp không có AI: thông báo ngoại tuyến, không nhắc Gemini
    public async Task Status_notice_offline()
    {
        var s = JsonNode.Parse(await _app.Guest().GetStringAsync("/api/chat/status"))!;
        var n = s["privacyNotice"]!.GetValue<string>();
        Assert.DoesNotContain("Gemini", n);
        Assert.Contains("không gửi ra ngoài", n);
    }

    // ---------- JWT ----------

    [Fact]
    public async Task Jwt_WrongSignature_Returns401()
    {
        var forged = TestApp.Token("x", "staff", "kinh-doanh", key: "attacker_key_that_is_long_enough_123456789");
        var res = await _app.Client(forged).PostAsJsonAsync("/api/chat/ask", new { sessionId = TestApp.NewSession(), message = VipQuestion });
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    [Fact]
    public async Task Jwt_Expired_Returns401()
    {
        var expired = TestApp.Token("x", "staff", "kinh-doanh", expires: DateTime.UtcNow.AddMinutes(-10));
        var res = await _app.Client(expired).PostAsJsonAsync("/api/chat/ask", new { sessionId = TestApp.NewSession(), message = VipQuestion });
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    [Fact]
    public async Task Jwt_StaffWithoutDepartment_IsTreatedAsGuest()
    {
        var r = await TestApp.AskAsync(_app.Client(TestApp.Token("x", "staff", null)), VipQuestion);
        Assert.DoesNotContain(VipDoc, r.SourceTitles());
    }

    [Fact]
    public async Task Session_CannotBeReusedByAnotherUser()
    {
        var session = TestApp.NewSession();
        await TestApp.AskAsync(_app.Staff("kinh-doanh"), VipQuestion, session);
        var res = await _app.Guest().GetAsync($"/api/chat/{session}/messages");
        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
    }

    // ---------- CORS ----------

    [Theory]
    [InlineData(TestApp.HostOrigin, true)]
    [InlineData("http://evil.example", false)]
    public async Task Cors_OnlyHostOriginAllowed(string origin, bool allowed)
    {
        var req = new HttpRequestMessage(HttpMethod.Options, "/api/chat/ask");
        req.Headers.Add("Origin", origin);
        req.Headers.Add("Access-Control-Request-Method", "POST");
        req.Headers.Add("Access-Control-Request-Headers", "authorization,content-type");
        var res = await _app.Guest().SendAsync(req);
        Assert.Equal(allowed, res.Headers.Contains("Access-Control-Allow-Origin"));
    }

    [Fact]
    public void Config_MissingOrPlaceholderJwtKey_FailsStartup()
    {
        Assert.Throws<InvalidOperationException>(() => new CoreOptions { DbConnection = "x", JwtSigningKey = "" }.Validate());
        Assert.Throws<InvalidOperationException>(() => new CoreOptions { DbConnection = "x", JwtSigningKey = "short" }.Validate());
        Assert.Throws<InvalidOperationException>(() => new CoreOptions
            { DbConnection = "x", JwtSigningKey = "change_this_to_a_long_random_secret_at_least_32_chars" }.Validate());
        new CoreOptions { DbConnection = "x", JwtSigningKey = TestApp.SigningKey }.Validate();
    }
}
