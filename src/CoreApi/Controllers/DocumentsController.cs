using Microsoft.AspNetCore.Mvc;

namespace CoreApi.Controllers;

[ApiController]
[Route("api/[controller]")]
public class DocumentsController : ControllerBase
{
    [HttpGet]
    public IActionResult List([FromQuery] string? departmentCode)
    {
        // TODO (BR03, BR06): Tra danh sach tai lieu theo phong ban & trang thai duyet
        return Ok(new { departmentCode, items = Array.Empty<object>() });
    }

    [HttpPost("upload")]
    public IActionResult Upload()
    {
        // TODO (BR03): Nhan PDF/Word -> chuyen Markdown -> AI goi y phong ban & muc cong khai -> trang thai Pending
        return Accepted(new { status = "pending_approval" });
    }

    [HttpPost("{id:guid}/approve")]
    public IActionResult Approve(Guid id)
    {
        // TODO (BR03, BR06): Chi truong phong dung phong ban moi duoc duyet
        return Ok(new { id, status = "approved" });
    }
}
