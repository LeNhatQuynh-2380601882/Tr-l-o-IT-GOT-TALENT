using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

// ============================================================================
// DemoHost: web chủ giả lập (cổng 5090).
// - Đăng nhập bằng tài khoản mẫu (không mật khẩu, chỉ để demo).
// - /api/ai-token: ký JWT HS256 bằng JWT_SIGNING_KEY dùng chung với lõi (claim sub, role, department_code).
//   Đây là chỗ DUY NHẤT phòng ban được đưa vào token; widget và lõi không nhận phòng ban từ client.
// - Phục vụ trang có nhúng widget và trang nhân viên (duyệt tài liệu, hàng chờ chuyển người thật).
// ============================================================================
var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

var signingKey = app.Configuration["JWT_SIGNING_KEY"];
if (string.IsNullOrWhiteSpace(signingKey) || Encoding.UTF8.GetByteCount(signingKey) < 32 || signingKey.StartsWith("change_this"))
    throw new InvalidOperationException("Thiếu JWT_SIGNING_KEY (>= 32 ký tự) trong .env. Không có giá trị mặc định.");
var issuer = app.Configuration["JWT_ISSUER"] ?? "web-chu";
var audience = app.Configuration["JWT_AUDIENCE"] ?? "tro-ly-ai";
var coreUrl = (app.Configuration["CORE_PUBLIC_URL"] ?? "http://localhost:5080").TrimEnd('/');

// Tài khoản mẫu của web chủ (thuộc web chủ, lõi AI không có bảng người dùng)
var accounts = new Dictionary<string, DemoAccount>
{
    ["khach"] = new("khach", "Khách (chưa đăng nhập)", "guest", null),
    ["nv-kinh-doanh"] = new("nv-kinh-doanh", "Nhân viên Kinh doanh", "staff", "kinh-doanh"),
    ["nv-ky-thuat"] = new("nv-ky-thuat", "Nhân viên Kỹ thuật", "staff", "ky-thuat"),
    ["nv-nhan-su"] = new("nv-nhan-su", "Nhân viên Nhân sự", "staff", "nhan-su"),
    ["tp-kinh-doanh"] = new("tp-kinh-doanh", "Trưởng phòng Kinh doanh", "manager", "kinh-doanh"),
    ["tp-nhan-su"] = new("tp-nhan-su", "Trưởng phòng Nhân sự", "manager", "nhan-su"),
    ["admin"] = new("admin", "Quản trị tích hợp", "admin", null),
};

DemoAccount Current(HttpContext ctx) =>
    ctx.Request.Cookies.TryGetValue("demo_user", out var id) && accounts.TryGetValue(id, out var a) ? a : accounts["khach"];

app.UseDefaultFiles();
app.UseStaticFiles();

app.MapGet("/api/accounts", () => accounts.Values);
app.MapGet("/api/me", (HttpContext ctx) => new { account = Current(ctx), coreUrl });

app.MapPost("/api/login", (HttpContext ctx, LoginRequest req) =>
{
    if (!accounts.ContainsKey(req.Account ?? "")) return Results.BadRequest(new { error = "Tài khoản mẫu không tồn tại." });
    ctx.Response.Cookies.Append("demo_user", req.Account!, new CookieOptions { HttpOnly = true, SameSite = SameSiteMode.Lax });
    return Results.Ok(new { account = accounts[req.Account!] });
});

// Token sống 10 phút; khách không có token (widget sẽ gọi lõi như Khách)
app.MapGet("/api/ai-token", (HttpContext ctx) =>
{
    var a = Current(ctx);
    if (a.Role == "guest") return Results.Ok(new { token = (string?)null });
    return Results.Ok(new { token = SignJwt(a) });
});

app.Run();

string SignJwt(DemoAccount a)
{
    static string B64(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    var payload = new Dictionary<string, object> { ["sub"] = a.Id, ["role"] = a.Role, ["iss"] = issuer, ["aud"] = audience, ["iat"] = now, ["nbf"] = now, ["exp"] = now + 600 };
    if (a.DepartmentCode != null) payload["department_code"] = a.DepartmentCode;
    var head = B64(JsonSerializer.SerializeToUtf8Bytes(new { alg = "HS256", typ = "JWT" }));
    var body = B64(JsonSerializer.SerializeToUtf8Bytes(payload));
    using var h = new HMACSHA256(Encoding.UTF8.GetBytes(signingKey));
    var sig = B64(h.ComputeHash(Encoding.UTF8.GetBytes(head + "." + body)));
    return head + "." + body + "." + sig;
}

record DemoAccount(string Id, string Name, string Role, string? DepartmentCode);
record LoginRequest(string? Account);
