using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace CoreApi.Auth;

/// <summary>
/// Khóa ký riêng từng website: JWT có header <c>kid</c> = mã website được kiểm bằng khóa của website đó
/// (JWT_SITE_KEYS=&lt;ma&gt;:&lt;khoa&gt;,&lt;ma&gt;:&lt;khoa&gt;). Không có kid => khóa chính (JWT_SIGNING_KEY).
/// Khóa website KHÔNG bao giờ cấp được vai trò admin.
/// </summary>
public static class SiteKeyPolicy
{
    public const int MinKeyBytes = 32;

    /// <summary>Claim lõi tự gắn (sau khi kiểm chữ ký) cho token ký bằng khóa website: giá trị = mã website.</summary>
    public const string SiteClaim = "tro_ly_ai_site";

    /// <summary>Phân tích JWT_SITE_KEYS. Ném InvalidOperationException khi sai định dạng, mã rỗng/trùng hoặc khóa &lt; 32 byte.</summary>
    public static IReadOnlyDictionary<string, string> Parse(string? raw)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(raw)) return result;

        foreach (var entry in raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var colon = entry.IndexOf(':');
            if (colon < 0)
                throw new InvalidOperationException("JWT_SITE_KEYS sai định dạng, cần <ma>:<khoa>,<ma>:<khoa>.");
            var id = entry[..colon].Trim();
            var key = entry[(colon + 1)..].Trim();
            if (id.Length == 0)
                throw new InvalidOperationException("JWT_SITE_KEYS có mã website rỗng.");
            if (Encoding.UTF8.GetByteCount(key) < MinKeyBytes)
                throw new InvalidOperationException($"JWT_SITE_KEYS: khóa của website '{id}' ngắn hơn {MinKeyBytes} ký tự.");
            if (!result.TryAdd(id, key))
                throw new InvalidOperationException($"JWT_SITE_KEYS: mã website '{id}' bị trùng.");
        }
        return result;
    }

    /// <summary>Khóa dùng để kiểm chữ ký. kid rỗng => khóa chính; kid có trong JwtSiteKeys => chỉ khóa đó; còn lại => rỗng (401).</summary>
    public static IEnumerable<SecurityKey> ResolveKeys(string? kid, CoreOptions o)
    {
        if (string.IsNullOrEmpty(kid))
            return new[] { new SymmetricSecurityKey(Encoding.UTF8.GetBytes(o.JwtSigningKey)) };
        if (o.JwtSiteKeys.TryGetValue(kid, out var siteKey))
            return new[] { new SymmetricSecurityKey(Encoding.UTF8.GetBytes(siteKey)) };
        return Array.Empty<SecurityKey>();
    }

    /// <summary>
    /// Token ký bằng khóa website (có kid) mà mang role=admin => bỏ claim role để thành Khách.
    /// Không dựa vào claim do payload tự đặt (website có thể giả mạo payload).
    /// </summary>
    public static void DemoteSiteAdmin(TokenValidatedContext ctx)
    {
        var kid = KidOf(ctx);
        if (string.IsNullOrEmpty(kid) || ctx.Principal is null) return;

        // ClaimsIdentity.FindFirst("role") không phân biệt hoa thường => "ROLE"/"Role" cũng là claim role
        static bool IsRoleClaim(Claim c) =>
            string.Equals(c.Type, "role", StringComparison.OrdinalIgnoreCase)
            || string.Equals(c.Type, ClaimTypes.Role, StringComparison.OrdinalIgnoreCase);
        if (!ctx.Principal.Claims.Any(c => IsRoleClaim(c)
                && string.Equals(c.Value.Trim(), Roles.Admin, StringComparison.OrdinalIgnoreCase))) return;

        var identities = ctx.Principal.Identities.Select(id => new ClaimsIdentity(
            id.Claims.Where(c => !IsRoleClaim(c)), id.AuthenticationType, id.NameClaimType, id.RoleClaimType));
        ctx.Principal = new ClaimsPrincipal(identities);
    }

    private static string? KidOf(TokenValidatedContext ctx) => ctx.SecurityToken switch
    {
        JsonWebToken jwt => jwt.Kid,
        JwtSecurityToken old => old.Header.Kid,
        _ => null,
    };

    // FindFirst("sub") không phân biệt hoa thường => "SUB"/"Sub" cũng là mã người dùng
    private static bool IsUserIdClaim(Claim c) =>
        string.Equals(c.Type, "sub", StringComparison.OrdinalIgnoreCase)
        || string.Equals(c.Type, ClaimTypes.NameIdentifier, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Định danh theo website. sub của website chỉ có nghĩa trong website đó (1, 2, 3... trùng giữa các website
    /// và với web demo), nên với token có kid: mọi claim mã người dùng đổi thành "{kid}:{sub}" và gắn claim
    /// <see cref="SiteClaim"/> = kid. Claim <see cref="SiteClaim"/> do payload tự đặt luôn bị bỏ (kể cả token khóa chính).
    /// </summary>
    public static void ApplySiteIdentity(TokenValidatedContext ctx)
    {
        if (ctx.Principal is null) return;
        var kid = KidOf(ctx);
        var hasKid = !string.IsNullOrEmpty(kid);

        var identities = ctx.Principal.Identities.Select(id =>
        {
            var claims = id.Claims
                .Where(c => !string.Equals(c.Type, SiteClaim, StringComparison.OrdinalIgnoreCase))
                .Select(c => hasKid && IsUserIdClaim(c) ? new Claim(c.Type, $"{kid}:{c.Value}", c.ValueType, c.Issuer) : c)
                .ToList();
            return new ClaimsIdentity(claims, id.AuthenticationType, id.NameClaimType, id.RoleClaimType);
        }).ToList();
        if (hasKid && identities.Count > 0) identities[0].AddClaim(new Claim(SiteClaim, kid!));
        ctx.Principal = new ClaimsPrincipal(identities);
    }
}
