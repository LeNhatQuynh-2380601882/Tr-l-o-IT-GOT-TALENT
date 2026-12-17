using CoreApi.Auth;
using CoreApi.Services;
using Microsoft.AspNetCore.Mvc;

namespace CoreApi.Controllers;

/// <summary>
/// API cho widget. Người hỏi được xác định CHỈ từ JWT trong header Authorization (không có => Khách).
/// Body không nhận departmentId/role/userId (không tin dữ liệu phân quyền từ client).
/// </summary>
[ApiController]
[Route("api/chat")]
public class ChatController : ControllerBase
{
    public sealed record AskRequest(string SessionId, string Message);
    public sealed record HandoffRequest(string SessionId, string DepartmentCode);

    private readonly ChatService _chat;
    private readonly HandoffService _handoff;
    private readonly AssistantSwitch _switch;

    public ChatController(ChatService chat, HandoffService handoff, AssistantSwitch @switch)
    {
        _chat = chat;
        _handoff = handoff;
        _switch = @switch;
    }

    /// <summary>Trạng thái để widget hiển thị (BR08: luôn báo đang trò chuyện với AI; BR09: lưu ý dịch vụ AI nước ngoài).</summary>
    [HttpGet("status")]
    public async Task<IActionResult> Status(CancellationToken ct)
    {
        var user = HttpContext.CurrentUser();
        return Ok(new
        {
            enabled = await _switch.IsEnabledAsync(ct),
            role = user.Role,
            departmentCode = user.DepartmentCode,
            aiNotice = "Bạn đang trò chuyện với trợ lý AI, không phải nhân viên.",                  // BR08
            privacyNotice = "Câu hỏi được xử lý bằng dịch vụ AI (Google Gemini) đặt ở nước ngoài. Đừng nhập thông tin cá nhân.", // BR09
        });
    }

    [HttpPost("ask")]
    public async Task<ActionResult<AskResponse>> Ask([FromBody] AskRequest req, CancellationToken ct) =>
        Ok(await _chat.AskAsync(HttpContext.CurrentUser(), req.SessionId, req.Message, ct));

    /// <summary>Lịch sử + trạng thái ca chuyển người thật của phiên mình (widget hỏi định kỳ).</summary>
    [HttpGet("{sessionId}/messages")]
    public async Task<IActionResult> Messages(string sessionId, [FromQuery] DateTimeOffset? after, CancellationToken ct)
    {
        var conv = await _chat.FindOwnConversationAsync(HttpContext.CurrentUser(), sessionId, ct);
        if (conv is null) return Ok(new { messages = Array.Empty<object>(), handoff = (object?)null });
        var ticket = await _handoff.ActiveOrLatestForSessionAsync(conv.Id, ct);
        var messages = await _handoff.MessagesOfAsync(conv.Id, after, ct);
        return Ok(new
        {
            messages,
            handoff = ticket is null ? null : new { ticket.Id, ticket.Status, ticket.DepartmentCode, ticket.ExpiresAt }
        });
    }

    [HttpPost("handoff")]
    public async Task<ActionResult<TicketDto>> Handoff([FromBody] HandoffRequest req, CancellationToken ct)
    {
        var t = await _handoff.CreateAsync(HttpContext.CurrentUser(), req.SessionId, req.DepartmentCode, ct);
        // Không trả tóm tắt nội bộ về cho người hỏi
        return Ok(t with { Summary = "" });
    }
}
