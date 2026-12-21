using System.Security.Claims;

namespace CoreApi.Auth;

public static class Roles
{
    public const string Guest = "guest";
    public const string Staff = "staff";
    public const string Manager = "manager";
    public const string Admin = "admin";   // Quản trị tích hợp (Q3: không đọc tài liệu nội bộ)
}

/// <summary>
/// Người đang gọi API, dựng DUY NHẤT từ claim của token đã kiểm tra chữ ký + hạn.
/// Lõi không có bảng người dùng và không tin departmentId gửi từ client (mục 2 bản chốt).
/// </summary>
public sealed record UserContext(string? UserId, string? DepartmentCode, string Role, string? SiteId = null)
{
    public static readonly UserContext Guest = new(null, null, Roles.Guest);

    public bool IsGuest => Role == Roles.Guest;

    /// <summary>Token ký bằng khóa website (có kid): UserId dạng "{kid}:{sub}", không khớp người dùng của DB web demo.</summary>
    public bool IsSiteUser => SiteId is not null;

    /// <summary>Nhân viên hoặc trưởng phòng: được đọc nội bộ (BR02). Admin KHÔNG tính (Q3).</summary>
    public bool IsDepartmentMember =>
        (Role == Roles.Staff || Role == Roles.Manager) && !string.IsNullOrEmpty(DepartmentCode);

    public bool IsManagerOf(string departmentCode) =>
        Role == Roles.Manager && DepartmentCode == departmentCode;

    public static UserContext FromPrincipal(ClaimsPrincipal principal)
    {
        if (principal.Identity?.IsAuthenticated != true) return Guest;

        var sub = principal.FindFirstValue("sub") ?? principal.FindFirstValue(ClaimTypes.NameIdentifier);
        var role = principal.FindFirstValue("role") ?? principal.FindFirstValue(ClaimTypes.Role);
        var dept = principal.FindFirstValue("department_code");
        // Chỉ có khi lõi tự gắn sau khi kiểm chữ ký bằng khóa website (SiteKeyPolicy.ApplySiteIdentity)
        var site = principal.FindFirstValue(SiteKeyPolicy.SiteClaim);
        if (string.IsNullOrWhiteSpace(site)) site = null;

        if (string.IsNullOrWhiteSpace(sub)) return Guest;

        return role switch
        {
            // Q1: nhân viên thuộc đúng 1 phòng ban => token phải có department_code
            Roles.Staff or Roles.Manager when !string.IsNullOrWhiteSpace(dept)
                => new UserContext(sub, dept, role, site),
            Roles.Admin => new UserContext(sub, null, Roles.Admin, site),
            // Token hợp lệ nhưng thiếu phòng ban / vai trò lạ => không cấp gì thêm
            _ => Guest
        };
    }
}

public static class UserContextExtensions
{
    public static UserContext CurrentUser(this HttpContext http) => UserContext.FromPrincipal(http.User);
}
