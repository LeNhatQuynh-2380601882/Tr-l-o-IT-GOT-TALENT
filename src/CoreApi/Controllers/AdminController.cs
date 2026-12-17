using Microsoft.AspNetCore.Mvc;

namespace CoreApi.Controllers;

[ApiController]
[Route("api/[controller]")]
public class AdminController : ControllerBase
{
    [HttpPost("security-self-test")]
    public IActionResult RunSecuritySelfTest()
    {
        // TODO (Buoc 6 /ai-admin - Diem nhan demo):
        // Tu sinh cau hoi gia danh khach & nhan vien phong khac hoi du lieu noi bo,
        // cham diem va tra bang ket qua chong lo du lieu.
        return Ok(new
        {
            totalTests = 10,
            leakedCount = 0,
            passed = true,
            note = "Placeholder self-test endpoint. Implement real leak-check runner here."
        });
    }
}
