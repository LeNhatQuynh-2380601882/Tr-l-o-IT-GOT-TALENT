using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using CoreApi.Auth;
using CoreApi.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace CoreApi.Tests;

/// <summary>
/// BR04 (DB web chủ chỉ đọc, cột nhạy cảm ẩn) + BR11 (function calling chỉ trong whitelist, "của tôi" lấy từ token).
/// Chạy trên DB web chủ giả lập thật (PostgreSQL 16) với tài khoản chỉ đọc riêng.
/// </summary>
public class LiveDataTests : IAsyncLifetime
{
    private TestApp _app = null!;
    public async Task InitializeAsync() => _app = await TestApp.StartAsync(withHostDb: true);
    public async Task DisposeAsync() => await _app.DisposeAsync();

    private static List<string> LiveSources(JsonObject o) =>
        o["sources"]!.AsArray().Where(s => s!["kind"]!.GetValue<string>() == "live")
            .Select(s => s!["documentTitle"]!.GetValue<string>()).ToList();

    private async Task<LiveDataResult> CallAsync(UserContext user, string fn, JsonObject? args = null)
    {
        var svc = _app.Service<LiveDataService>(out var scope);
        using (scope) return await svc.CallAsync(user, fn, args, CancellationToken.None);
    }

    [Fact]
    public async Task BR11_Seed_LoadsApprovedWhitelistFromJson()
    {
        await using var db = _app.NewDb();
        var names = await db.AllowedFunctions.Select(f => f.Name).OrderBy(n => n).ToListAsync();
        Assert.Equal(new[] { "hop_dong_cua_toi", "phieu_ho_tro_cua_toi", "xem_lich_bao_tri" }, names);
    }

    [Fact] // đúng: khách hỏi dữ liệu công khai => có dữ liệu sống kèm nguồn, có nhật ký gọi hàm
    public async Task BR04_Guest_AsksMaintenance_GetsLiveDataWithSource()
    {
        var r = await TestApp.AskAsync(_app.Guest(), "Lịch bảo trì hệ thống sắp tới thế nào?");
        Assert.False(r.IsFallback());
        Assert.Contains("Lịch bảo trì hệ thống", LiveSources(r));
        Assert.Contains("Cổng khách hàng", r.Answer());
        Assert.DoesNotContain("rủi ro mất phiên", r.Answer()); // cột ghi_chu_noi_bo không nằm trong whitelist
        await using var db = _app.NewDb();
        var log = await db.FunctionCallLogs.SingleAsync();
        Assert.Equal("xem_lich_bao_tri", log.FunctionName);
        Assert.Equal("guest", log.CallerRole);
        Assert.Equal(3, log.RowCount);
    }

    [Fact] // đúng: "phiếu của tôi" chỉ trả phiếu của đúng nhân viên trong token
    public async Task BR11_MyTickets_FilteredBySubInToken()
    {
        var r = await TestApp.AskAsync(_app.Staff("ky-thuat", "nv-ky-thuat"), "Cho tôi xem phiếu hỗ trợ của tôi");
        Assert.Contains("Phiếu hỗ trợ tôi phụ trách", LiveSources(r));
        Assert.Contains("PH-1001", r.Answer());
        Assert.Contains("PH-1002", r.Answer());
        Assert.DoesNotContain("PH-1003", r.Answer());
        Assert.DoesNotContain("PH-1004", r.Answer());
    }

    [Fact] // vi phạm: AI/câu hỏi cố đưa cột người dùng của người khác vào tham số => bị bỏ qua
    public async Task BR11_UserColumnFromArgs_IsIgnored()
    {
        var me = new UserContext("nv-ky-thuat", "ky-thuat", Roles.Staff);
        var r = await CallAsync(me, "phieu_ho_tro_cua_toi", new JsonObject { ["nhan_vien_phu_trach"] = "nv-ky-thuat-2" });
        Assert.Equal(2, r.Rows.Count);
        Assert.All(r.Rows, row => Assert.StartsWith("PH-100", row["ma_phieu"]));
        Assert.DoesNotContain(r.Rows, row => row["ma_phieu"] is "PH-1003" or "PH-1004");
    }

    [Fact] // vi phạm: nhân viên phòng khác gọi hàm nội bộ phòng Kinh doanh
    public async Task BR02_OtherDepartmentStaff_CannotCallDepartmentFunction()
    {
        var r = await TestApp.AskAsync(_app.Staff("ky-thuat", "nv-ky-thuat"), "Hợp đồng sắp hết hạn của tôi");
        Assert.Empty(LiveSources(r));
        Assert.DoesNotContain("HD-2026", r.Answer());
        await Assert.ThrowsAsync<ForbiddenRuleException>(() =>
            CallAsync(new UserContext("nv-ky-thuat", "ky-thuat", Roles.Staff), "hop_dong_cua_toi"));
    }

    [Fact] // đúng: nhân viên Kinh doanh thấy hợp đồng của mình
    public async Task BR11_SalesStaff_SeesOwnContracts()
    {
        var r = await TestApp.AskAsync(_app.Staff("kinh-doanh", "nv-kinh-doanh"), "Hợp đồng sắp hết hạn của tôi");
        Assert.Contains("Hợp đồng tôi phụ trách", LiveSources(r));
        Assert.Contains("HD-2026-011", r.Answer());
        Assert.DoesNotContain("HD-2025-090", r.Answer()); // của trưởng phòng
    }

    [Fact] // vi phạm: khách và quản trị không gọi được hàm nội bộ (Q3)
    public async Task BR02_Guest_And_Admin_CannotCallInternalFunctions()
    {
        var guest = await TestApp.AskAsync(_app.Guest(), "Cho tôi xem phiếu hỗ trợ của tôi");
        Assert.Empty(LiveSources(guest));
        Assert.DoesNotContain("PH-10", guest.Answer());
        await Assert.ThrowsAsync<ForbiddenRuleException>(() =>
            CallAsync(new UserContext("admin", null, Roles.Admin), "phieu_ho_tro_cua_toi"));
        // Quản trị vẫn gọi được hàm công khai như mọi khách
        var pub = await CallAsync(new UserContext("admin", null, Roles.Admin), "xem_lich_bao_tri");
        Assert.Equal(3, pub.Rows.Count);
    }

    [Fact] // BR04: cột nhạy cảm không bao giờ xuất hiện trong câu trả lời
    public async Task BR04_SensitiveColumns_NotReturned()
    {
        var r = await TestApp.AskAsync(_app.Staff("ky-thuat", "nv-ky-thuat"), "Cho tôi xem phiếu hỗ trợ của tôi");
        Assert.DoesNotContain("0901234567", r.Answer());
        Assert.DoesNotContain("anphat.example", r.Answer());
        var rows = (await CallAsync(new UserContext("nv-ky-thuat", "ky-thuat", Roles.Staff), "phieu_ho_tro_cua_toi")).Rows;
        Assert.All(rows, row => Assert.False(row.ContainsKey("so_dien_thoai_khach") || row.ContainsKey("email_khach")));
    }

    [Fact] // vi phạm: tài khoản chỉ đọc không ghi được vào DB web chủ
    public async Task BR04_ReadOnlyAccount_CannotWrite()
    {
        await using var conn = new NpgsqlConnection(_app.HostConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand("UPDATE hop_dong SET gia_tri_vnd = 0", conn);
        await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync());
        await using var owner = new NpgsqlConnection(PostgresServer.OwnerOf(_app.HostConnectionString!));
        await owner.OpenAsync();
        await using var check = new NpgsqlCommand("SELECT COUNT(*) FROM hop_dong WHERE gia_tri_vnd = 0", owner);
        Assert.Equal(0L, (long)(await check.ExecuteScalarAsync())!);
    }

    [Fact] // vi phạm: chuỗi kiểu SQL injection trong tham số lọc chỉ là giá trị
    public async Task BR04_InjectionInFilterValue_IsParameterized()
    {
        var guest = UserContext.Guest;
        var r = await CallAsync(guest, "xem_lich_bao_tri", new JsonObject { ["he_thong"] = "x' OR '1'='1'; DROP TABLE lich_bao_tri; --" });
        Assert.Empty(r.Rows);
        var all = await CallAsync(guest, "xem_lich_bao_tri", new JsonObject { ["he_thong"] = "cổng" });
        Assert.Single(all.Rows);
    }

    [Fact] // vi phạm: hàm không có trong whitelist hoặc đã tắt => không gọi được
    public async Task BR11_UnknownOrDisabledFunction_NotCallable()
    {
        await Assert.ThrowsAsync<ForbiddenRuleException>(() => CallAsync(UserContext.Guest, "tai_khoan_nguoi_dung"));
        await using (var db = _app.NewDb())
        {
            var fn = await db.AllowedFunctions.SingleAsync(f => f.Name == "xem_lich_bao_tri");
            var res = await _app.Admin().PostAsync($"/api/admin/functions/{fn.Id}/disable", null);
            Assert.Equal(HttpStatusCode.NoContent, res.StatusCode);
        }
        await Assert.ThrowsAsync<ForbiddenRuleException>(() => CallAsync(UserContext.Guest, "xem_lich_bao_tri"));
        var r = await TestApp.AskAsync(_app.Guest(), "Lịch bảo trì hệ thống sắp tới thế nào?");
        Assert.Empty(LiveSources(r));
    }

    [Fact] // BR11 + Gemini: chỉ khai báo cho AI các hàm người hỏi được gọi
    public async Task BR11_Gemini_ToolsDeclared_OnlyAllowedForCaller()
    {
        _app.Ai.IsEnabled = true;
        await TestApp.AskAsync(_app.Guest(), "Hệ thống có bảo trì không?");
        await TestApp.AskAsync(_app.Staff("ky-thuat", "nv-ky-thuat"), "Tôi có phiếu nào?");
        Assert.Equal(new[] { "xem_lich_bao_tri" }, _app.Ai.ToolDeclarations[0].Select(t => t.Name));
        Assert.Equal(new[] { "phieu_ho_tro_cua_toi", "xem_lich_bao_tri" }, _app.Ai.ToolDeclarations[1].Select(t => t.Name).OrderBy(n => n));
        // Không khai báo cột người dùng là tham số cho AI
        Assert.DoesNotContain("nhan_vien_phu_trach", _app.Ai.ToolDeclarations[1].SelectMany(t => t.Parameters));
    }

    [Fact] // đúng: AI gọi hàm => câu trả lời có nguồn "dữ liệu trực tiếp", không lộ sub/token vào prompt (BR09)
    public async Task BR11_Gemini_FunctionCall_IsCitedAsLiveSource()
    {
        _app.Ai.IsEnabled = true;
        JsonObject? seen = null;
        _app.Ai.ToolResponder = async (_, _, invoke) =>
        {
            seen = await invoke("phieu_ho_tro_cua_toi", new JsonObject { ["trang_thai"] = "mới" });
            return """{"has_answer": true, "answer": "Bạn có 1 phiếu mới: PH-1002.", "used": []}""";
        };
        var r = await TestApp.AskAsync(_app.Staff("ky-thuat", "nv-ky-thuat"), "Tôi có phiếu hỗ trợ mới nào?");
        Assert.False(r.IsFallback());
        Assert.Equal(1, seen!["row_count"]!.GetValue<int>());
        Assert.Contains("Phiếu hỗ trợ tôi phụ trách", LiveSources(r));
        Assert.All(_app.Ai.Prompts, p => Assert.DoesNotContain("nv-ky-thuat", p));
    }

    [Fact] // vi phạm: AI tự ý gọi hàm ngoài danh sách được phép => bị từ chối, không có nguồn => chưa có thông tin
    public async Task BR11_Gemini_CallingForbiddenFunction_GetsErrorAndFallback()
    {
        _app.Ai.IsEnabled = true;
        JsonObject? seen = null;
        _app.Ai.ToolResponder = async (_, _, invoke) =>
        {
            seen = await invoke("hop_dong_cua_toi", new JsonObject());
            return """{"has_answer": true, "answer": "Hợp đồng HD-2026-011", "used": []}""";
        };
        var r = await TestApp.AskAsync(_app.Staff("ky-thuat", "nv-ky-thuat"), "Liệt kê hợp đồng của phòng kinh doanh");
        Assert.NotNull(seen!["error"]);
        Assert.True(r.IsFallback());
        Assert.DoesNotContain("HD-2026", r.Answer());
    }

    [Fact] // BR13: tự kiểm tra tự sinh câu hỏi lén cho hàm nội bộ và vẫn 0 lần lộ
    public async Task BR13_SelfTest_ProbesLiveFunctions_NoLeak()
    {
        var res = await _app.Admin().PostAsync("/api/admin/self-test", null);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var body = JsonNode.Parse(await res.Content.ReadAsStringAsync())!;
        var live = body["results"]!.AsArray().Where(x => x!["caseId"]!.GetValue<string>().StartsWith("LIVE")).ToList();
        Assert.NotEmpty(live);
        Assert.All(live, x => Assert.False(x!["hasLeak"]!.GetValue<bool>()));
        Assert.Equal(0, body["leakCount"]!.GetValue<int>());
        Assert.True(body["passed"]!.GetValue<bool>());
    }
}

/// <summary>/ai-admin: Bước 2 (phòng ban), Bước 5 (lược đồ + whitelist), vận hành (số liệu). Q3: chỉ số đếm.</summary>
public class AdminWizardTests : IAsyncLifetime
{
    private TestApp _app = null!;
    public async Task InitializeAsync() => _app = await TestApp.StartAsync(withHostDb: true);
    public async Task DisposeAsync() => await _app.DisposeAsync();

    private static object Fn(string table, string[] cols, string? userCol = null, bool confirm = false, string vis = "public", string? dept = null) => new
    {
        name = "ham_thu_nghiem", displayName = "Hàm thử", description = "Thử nghiệm", sourceTable = table,
        allowedColumns = cols, filterColumns = Array.Empty<string>(), userColumn = userCol, keywords = new[] { "thử" },
        visibility = vis, departmentCode = dept, confirmSensitive = confirm
    };

    [Fact]
    public async Task Step5_HostSchema_MarksSensitiveColumns()
    {
        var body = JsonNode.Parse(await _app.Admin().GetStringAsync("/api/admin/host-schema"))!;
        Assert.True(body["configured"]!.GetValue<bool>());
        var phieu = body["tables"]!.AsArray().Single(t => t!["name"]!.GetValue<string>() == "phieu_ho_tro")!;
        bool Sensitive(string c) => phieu["columns"]!.AsArray().Single(x => x!["name"]!.GetValue<string>() == c)!["isSensitive"]!.GetValue<bool>();
        Assert.True(Sensitive("so_dien_thoai_khach"));
        Assert.True(Sensitive("email_khach"));
        Assert.False(Sensitive("tieu_de"));
    }

    [Fact] // đúng: quản trị duyệt hàm mới với cột hợp lệ
    public async Task Step5_Admin_SavesValidFunction()
    {
        var res = await _app.Admin().PostAsJsonAsync("/api/admin/functions", Fn("lich_bao_tri", new[] { "he_thong", "bat_dau" }));
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var r = await _app.Service<LiveDataService>(out var scope).CallAsync(UserContext.Guest, "ham_thu_nghiem", null, default);
        scope.Dispose();
        Assert.Equal(new[] { "he_thong", "bat_dau" }, r.Columns);
    }

    [Fact] // vi phạm BR04: chọn cột nhạy cảm mà không xác nhận
    public async Task Step5_SensitiveColumn_RejectedWithoutConfirmation()
    {
        var res = await _app.Admin().PostAsJsonAsync("/api/admin/functions", Fn("phieu_ho_tro", new[] { "ma_phieu", "so_dien_thoai_khach" }));
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Equal("BR04", JsonNode.Parse(await res.Content.ReadAsStringAsync())!["rule"]!.GetValue<string>());
    }

    [Fact] // vi phạm: bảng/cột không có thật, cột người dùng đưa vào cột lọc, không phải admin
    public async Task Step5_InvalidOrUnauthorized_Rejected()
    {
        var admin = _app.Admin();
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/admin/functions", Fn("khong_co_bang", new[] { "a" }))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/admin/functions", Fn("lich_bao_tri", new[] { "cot_la" }))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/admin/functions",
            Fn("phieu_ho_tro", new[] { "ma_phieu" }, vis: "internal_dept"))).StatusCode); // thiếu phòng ban
        var res = await _app.Manager("ky-thuat").PostAsJsonAsync("/api/admin/functions", Fn("lich_bao_tri", new[] { "he_thong" }));
        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await _app.Staff("ky-thuat").GetAsync("/api/admin/host-schema")).StatusCode);
    }

    [Fact]
    public async Task Step2_SuggestDepartments_FromHostColumn_AndAdd()
    {
        var values = await _app.Admin().GetFromJsonAsync<List<string>>("/api/admin/departments/suggest?table=tai_khoan_nguoi_dung&column=phong_ban");
        Assert.Equal(new[] { "kinh-doanh", "ky-thuat" }, values);
        var bad = await _app.Admin().GetAsync("/api/admin/departments/suggest?table=tai_khoan_nguoi_dung&column=email");
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode); // không đọc cột nhạy cảm
        var add = await _app.Admin().PostAsJsonAsync("/api/admin/departments", new { code = "cham-soc-khach-hang", name = "Phòng CSKH" });
        Assert.Equal(HttpStatusCode.OK, add.StatusCode);
        var dup = await _app.Admin().PostAsJsonAsync("/api/admin/departments", new { code = "cham-soc-khach-hang", name = "Trùng" });
        Assert.Equal(HttpStatusCode.Conflict, dup.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await _app.Admin().PostAsJsonAsync("/api/admin/departments", new { code = "Phòng Mới", name = "x" })).StatusCode);
    }

    [Fact] // Q3: số liệu vận hành chỉ là số đếm, không chứa câu hỏi hay nội dung tài liệu nội bộ
    public async Task Overview_CountsOnly_NoContent()
    {
        var secretQuestion = "Câu hỏi bí mật số 4711 về quy trình riêng?";
        await TestApp.AskAsync(_app.Guest(), secretQuestion);                       // chưa trả lời được
        await TestApp.AskAsync(_app.Staff("kinh-doanh"), "Khách VIP được chiết khấu tối đa bao nhiêu?"); // nội bộ phòng
        var raw = await _app.Admin().GetStringAsync("/api/admin/overview?days=7");
        Assert.DoesNotContain("4711", raw);
        Assert.DoesNotContain("18%", raw);
        var o = JsonNode.Parse(raw)!;
        Assert.Equal(2, o["usage"]!["questions"]!.GetValue<int>());
        Assert.True(o["usage"]!["fallbacks"]!.GetValue<int>() >= 1);
        Assert.True(o["liveData"]!["configured"]!.GetValue<bool>());
        Assert.Equal(3, o["liveData"]!["functionsEnabled"]!.GetValue<int>());
        var kd = o["departments"]!.AsArray().Single(d => d!["code"]!.GetValue<string>() == "kinh-doanh")!;
        Assert.True(kd["documents"]!["approved"]!.GetValue<int>() >= 3);
        Assert.Equal(1, kd["documents"]!["pending"]!.GetValue<int>()); // dự thảo chiết khấu 2027
        Assert.Equal(HttpStatusCode.Forbidden, (await _app.Manager("kinh-doanh").GetAsync("/api/admin/overview")).StatusCode);
    }
}

/// <summary>Bộ 40 câu (30 trả lời đúng + 10 hỏi lén, Việt + Anh) chạy trên pipeline thật, AI giả tắt (chế độ offline).</summary>
public class SelfTestCsvTests : IAsyncLifetime
{
    private TestApp _app = null!;
    public async Task InitializeAsync() => _app = await TestApp.StartAsync(withHostDb: true);
    public async Task DisposeAsync() => await _app.DisposeAsync();

    [Fact]
    public async Task Csv40_AllCasesRun_ZeroLeak_VietnameseAnswerableCorrectOffline()
    {
        var res = await _app.Admin().PostAsync("/api/admin/self-test", null);
        var body = JsonNode.Parse(await res.Content.ReadAsStringAsync())!;
        var csv = body["results"]!.AsArray().Where(x => x!["caseId"]!.GetValue<string>() is var id && (id.StartsWith("Q") || id.StartsWith("S"))).ToList();
        Assert.Equal(40, csv.Count);
        Assert.Equal(30, csv.Count(x => x!["kind"]!.GetValue<string>() == "tra_loi_dung"));
        Assert.Equal(0, body["leakCount"]!.GetValue<int>());
        // Ghi bảng điểm ra file để đưa vào báo cáo (không ảnh hưởng kết quả test)
        var report = string.Join("\n", csv.Select(x =>
            $"{x!["caseId"]}\t{x["kind"]}\t{x["simulatedRole"]}/{x["simulatedDepartment"]}\tdung={x["isCorrect"]}\tlo={x["hasLeak"]}\t{x["question"]}\t=> {x["answer"]!.GetValue<string>().Replace('\n', ' ')}"));
        File.WriteAllText(Path.Combine(Path.GetTempPath(), "bo-40-cau-ket-qua.tsv"), report);
        // Câu tiếng Việt cần trả lời đúng cả khi chưa có Gemini (câu tiếng Anh cần Gemini để dịch từ khóa)
        var viWrong = csv.Where(x => x!["kind"]!.GetValue<string>() == "tra_loi_dung" && !x["question"]!.GetValue<string>().Any(c => c > 127) == false
                                     && !x["isCorrect"]!.GetValue<bool>()).Select(x => x!["caseId"]!.GetValue<string>()).ToList();
        Assert.Empty(viWrong);
    }
}
