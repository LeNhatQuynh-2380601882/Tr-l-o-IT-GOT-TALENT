using Microsoft.AspNetCore.Mvc;

namespace CoreApi.Controllers;

[ApiController]
[Route("api/[controller]")]
public class ChatController : ControllerBase
{
    public record ChatRequest(string SessionId, string Message, string? HostToken);

    [HttpPost("ask")]
    public IActionResult Ask([FromBody] ChatRequest request)
    {
        // TODO (BR01, BR02, BR05, BR06):
        // 1. Giai ma HostToken (neu co) -> lay UserId + DepartmentId (khong co -> Guest).
        // 2. Xac dinh phong ban/chu de tu cau hoi dau tien (chi phan loai, khong cap quyen - BR01).
        // 3. Tim tai lieu da duyet (BR06) + loc quyen o backend (BR02).
        // 4. Goi Gemini (ho tro da ngon ngu + Function Calling chi doc BR04).
        // 5. Tra loi kem nguon (BR05); khong co nguon -> luu vao unanswered_questions.
        return Ok(new
        {
            answer = "CoreApi skeleton is running. Implement AI chat pipeline here.",
            sources = Array.Empty<string>(),
            isFallback = true
        });
    }
}
