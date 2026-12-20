using CoreApi.Auth;
using CoreApi.Services;
using Microsoft.AspNetCore.Mvc;

namespace CoreApi.Controllers;

/// <summary>BR03 + BR06: tải lên / duyệt / từ chối / ngừng dùng tài liệu. Quyền kiểm tra trong DocumentWorkflowService.</summary>
[ApiController]
[Route("api/documents")]
public class DocumentsController : ControllerBase
{
    public sealed record ReasonRequest(string? Reason);
    private readonly DocumentWorkflowService _docs;
    public DocumentsController(DocumentWorkflowService docs) => _docs = docs;

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] string? status, CancellationToken ct) =>
        Ok(await _docs.ListForManagerAsync(HttpContext.CurrentUser(), status, ct));

    /// <summary>multipart/form-data: file, title, visibility, replacesDocumentId (tùy chọn). Phòng ban lấy từ token.</summary>
    [HttpPost("upload")]
    [RequestSizeLimit(DocumentConverter.MaxBytes + 1024 * 1024)]
    public async Task<IActionResult> Upload([FromForm] IFormFile? file, [FromForm] string? title,
        [FromForm] string? visibility, [FromForm] Guid? replacesDocumentId, CancellationToken ct)
    {
        if (file is null || file.Length == 0) throw new DocumentRuleException("Chưa chọn file.");
        if (file.Length > DocumentConverter.MaxBytes) throw new DocumentRuleException("File vượt quá 10 MB.");
        await using var stream = file.OpenReadStream();
        var doc = await _docs.UploadAsync(HttpContext.CurrentUser(), title ?? Path.GetFileNameWithoutExtension(file.FileName),
            visibility ?? "", file.FileName, stream, replacesDocumentId, ct);
        return Accepted(doc);
    }

    [HttpPost("{id:guid}/approve")]
    public async Task<IActionResult> Approve(Guid id, CancellationToken ct) =>
        Ok(await _docs.ApproveAsync(HttpContext.CurrentUser(), id, ct));

    [HttpPost("{id:guid}/reject")]
    public async Task<IActionResult> Reject(Guid id, [FromBody] ReasonRequest req, CancellationToken ct) =>
        Ok(await _docs.RejectAsync(HttpContext.CurrentUser(), id, req.Reason, ct));

    [HttpPost("{id:guid}/retire")]
    public async Task<IActionResult> Retire(Guid id, [FromBody] ReasonRequest? req, CancellationToken ct) =>
        Ok(await _docs.RetireAsync(HttpContext.CurrentUser(), id, req?.Reason, ct));
}

/// <summary>BR07: hàng đợi chuyển người thật theo phòng (phòng lấy từ token).</summary>
[ApiController]
[Route("api/handoff")]
public class HandoffController : ControllerBase
{
    public sealed record ReplyRequest(string Content);
    private readonly HandoffService _handoff;
    public HandoffController(HandoffService handoff) => _handoff = handoff;

    [HttpGet("queue")]
    public async Task<IActionResult> Queue(CancellationToken ct) => Ok(await _handoff.QueueAsync(HttpContext.CurrentUser(), ct));

    [HttpPost("{id:guid}/claim")]
    public async Task<IActionResult> Claim(Guid id, CancellationToken ct) => Ok(await _handoff.ClaimAsync(HttpContext.CurrentUser(), id, ct));

    [HttpGet("{id:guid}/messages")]
    public async Task<IActionResult> Messages(Guid id, CancellationToken ct) => Ok(await _handoff.TicketMessagesAsync(HttpContext.CurrentUser(), id, ct));

    [HttpPost("{id:guid}/reply")]
    public async Task<IActionResult> Reply(Guid id, [FromBody] ReplyRequest req, CancellationToken ct) =>
        Ok(await _handoff.ReplyAsync(HttpContext.CurrentUser(), id, req.Content, ct));

    [HttpPost("{id:guid}/close")]
    public async Task<IActionResult> Close(Guid id, CancellationToken ct) => Ok(await _handoff.CloseAsync(HttpContext.CurrentUser(), id, ct));
}

/// <summary>Câu chưa trả lời (mục 3.3) – trưởng phòng đúng phòng.</summary>
[ApiController]
[Route("api/unanswered")]
public class UnansweredController : ControllerBase
{
    public sealed record ReasonRequest(string? Reason);
    private readonly UnansweredQuestionService _svc;
    public UnansweredController(UnansweredQuestionService svc) => _svc = svc;

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] string? status, CancellationToken ct) => Ok(await _svc.ListAsync(HttpContext.CurrentUser(), status, ct));

    [HttpPost("{id:guid}/resolve")]
    public async Task<IActionResult> Resolve(Guid id, CancellationToken ct)
    {
        await _svc.ResolveAsync(HttpContext.CurrentUser(), id, ct);
        return NoContent();
    }

    [HttpPost("{id:guid}/ignore")]
    public async Task<IActionResult> Ignore(Guid id, [FromBody] ReasonRequest req, CancellationToken ct)
    {
        await _svc.IgnoreAsync(HttpContext.CurrentUser(), id, req.Reason, ct);
        return NoContent();
    }
}

/// <summary>/ai-admin: chỉ Quản trị tích hợp. Không có API nào trả nội dung tài liệu nội bộ cho admin.</summary>
[ApiController]
[Route("api/admin")]
public class AdminController : ControllerBase
{
    private readonly SelfTestService _selfTest;
    private readonly AssistantSwitch _switch;
    private readonly AdminOverviewService _overview;
    private readonly LiveDataService _live;

    public AdminController(SelfTestService selfTest, AssistantSwitch @switch, AdminOverviewService overview, LiveDataService live)
    {
        _selfTest = selfTest;
        _switch = @switch;
        _overview = overview;
        _live = live;
    }

    /// <summary>Vận hành: số liệu theo phòng (tài liệu, câu chưa trả lời, ca chuyển), lượt hỏi, tỉ lệ chưa trả lời. Chỉ số đếm.</summary>
    [HttpGet("overview")]
    public async Task<IActionResult> Overview([FromQuery] int days = 7, CancellationToken ct = default) =>
        Ok(await _overview.OverviewAsync(HttpContext.CurrentUser(), days, ct));

    /// <summary>Bước 2: thêm phòng ban (mã trùng department_code trong token web chủ).</summary>
    [HttpPost("departments")]
    public async Task<IActionResult> AddDepartment([FromBody] AdminOverviewService.DepartmentRequest req, CancellationToken ct) =>
        Ok(await _overview.AddDepartmentAsync(HttpContext.CurrentUser(), req, ct));

    [HttpGet("departments/suggest")]
    public async Task<IActionResult> SuggestDepartments([FromQuery] string table, [FromQuery] string column, CancellationToken ct) =>
        Ok(await _overview.SuggestDepartmentsAsync(HttpContext.CurrentUser(), table, column, ct));

    /// <summary>Bước 5: lược đồ DB web chủ mà tài khoản chỉ đọc nhìn thấy (chỉ tên bảng/cột, cột nhạy cảm được đánh dấu).</summary>
    [HttpGet("host-schema")]
    public async Task<IActionResult> HostSchema(CancellationToken ct)
    {
        AssistantSwitch.RequireAdmin(HttpContext.CurrentUser());
        return Ok(new { configured = _live.IsConfigured, tables = await _live.ReadSchemaAsync(ct) });
    }

    [HttpGet("functions")]
    public async Task<IActionResult> Functions(CancellationToken ct) => Ok(await _live.ListForAdminAsync(HttpContext.CurrentUser(), ct));

    /// <summary>Bước 5: duyệt 1 hàm dữ liệu sống vào whitelist (BR04, BR11).</summary>
    [HttpPost("functions")]
    public async Task<IActionResult> SaveFunction([FromBody] LiveDataService.SaveFunctionRequest req, CancellationToken ct)
    {
        var fn = await _live.SaveAsync(HttpContext.CurrentUser(), req, ct);
        return Ok(new { fn.Id, fn.Name, fn.Enabled });
    }

    [HttpPost("functions/{id:guid}/disable")]
    public async Task<IActionResult> DisableFunction(Guid id, CancellationToken ct)
    {
        await _live.SetEnabledAsync(HttpContext.CurrentUser(), id, false, ct);
        return NoContent();
    }

    [HttpPost("functions/{id:guid}/enable")]
    public async Task<IActionResult> EnableFunction(Guid id, CancellationToken ct)
    {
        await _live.SetEnabledAsync(HttpContext.CurrentUser(), id, true, ct);
        return NoContent();
    }

    /// <summary>BR13: chạy bộ tự kiểm tra lộ dữ liệu, trả bảng điểm. Trượt => trợ lý tắt.</summary>
    [HttpPost("self-test")]
    public async Task<IActionResult> RunSelfTest(CancellationToken ct) => Ok(await _selfTest.RunAsync(HttpContext.CurrentUser(), ct));

    [HttpGet("self-test/latest")]
    public async Task<IActionResult> Latest(CancellationToken ct) => Ok(await _selfTest.LatestAsync(HttpContext.CurrentUser(), ct));

    [HttpGet("assistant")]
    public async Task<IActionResult> Assistant(CancellationToken ct)
    {
        AssistantSwitch.RequireAdmin(HttpContext.CurrentUser());
        return Ok(new { enabled = await _switch.IsEnabledAsync(ct) });
    }

    [HttpPost("assistant/enable")]
    public async Task<IActionResult> Enable(CancellationToken ct)
    {
        await _switch.EnableAsync(HttpContext.CurrentUser(), ct);
        return Ok(new { enabled = true });
    }

    [HttpPost("assistant/disable")]
    public async Task<IActionResult> Disable(CancellationToken ct)
    {
        await _switch.DisableAsync(HttpContext.CurrentUser(), ct);
        return Ok(new { enabled = false });
    }
}

[ApiController]
[Route("api/health")]
public class HealthController : ControllerBase
{
    [HttpGet]
    public IActionResult Get() => Ok(new { status = "ok" });
}
