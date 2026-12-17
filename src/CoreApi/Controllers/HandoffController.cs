using Microsoft.AspNetCore.Mvc;

namespace CoreApi.Controllers;

[ApiController]
[Route("api/[controller]")]
public class HandoffController : ControllerBase
{
    public record CreateHandoffRequest(string SessionId, string DepartmentCode, string Reason);

    [HttpPost]
    public IActionResult Create([FromBody] CreateHandoffRequest request)
    {
        // TODO (BR07): Tom tat hoi thoai & tao ca chuyen nhan vien trong DB loi (khong ghi vao DB web chu)
        return Accepted(new { request.SessionId, request.DepartmentCode, status = "queued" });
    }

    [HttpGet("queue")]
    public IActionResult GetQueue([FromQuery] string departmentCode)
    {
        // TODO (BR07): Chi nhan vien dung phong ban moi xem va nhan ca
        return Ok(new { departmentCode, tickets = Array.Empty<object>() });
    }
}
