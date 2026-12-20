using System.Text.RegularExpressions;

namespace InitTool.Detect;

/// <summary>
/// Kiem tra bieu thuc (ma nguoi dung / vai tro / phong ban) se duoc chen thang vao file endpoint sinh ra.
/// Dung chung cho de xuat cua AI (tang 2) va gia tri nguoi dung go (tang 3).
/// </summary>
public static class ExpressionSafety
{
    public const int MaxLength = 200;

    // moi bien PHP bat dau $_ ngoai $_SESSION, va $GLOBALS
    private static readonly Regex PhpDangerousVar = new(@"\$(?:_(?!SESSION\b)\w*|GLOBALS\b)", RegexOptions.CultureInvariant);

    private static readonly Dictionary<string, Regex> Whitelist = new()
    {
        ["php"] = new(@"^(\$_SESSION(\[['""][\w-]+['""]\])+|\$\w+(->\w+)*)$", RegexOptions.CultureInvariant),
        ["csharp"] = new(@"^(User|HttpContext\.User)\.[\w.]+(\([\w.]*\))?$", RegexOptions.CultureInvariant),
        ["python"] = new(@"^(session\[['""][\w-]+['""]\]|current_user(\.\w+)+|request\.user(\.\w+)+|session\.get\(['""][\w-]+['""]\))$", RegexOptions.CultureInvariant),
        ["node"] = new(@"^req\.(session|user)(\.\w+)+$", RegexOptions.CultureInvariant),
    };

    /// <summary>
    /// Khong an toan: rong, qua dai, co ky tu dieu khien/xuong dong, ';', '`', '__';
    /// voi php/csharp/node/python phai khop them hinh dang cua ngon ngu (php cam them $_GET, $_POST, $GLOBALS...).
    /// </summary>
    public static bool IsSafe(string? expr, string language)
    {
        if (string.IsNullOrWhiteSpace(expr)) return false;
        if (expr.Length > MaxLength || expr.Any(c => char.IsControl(c) || c is ';' or '`') || expr.Contains("__")) return false;
        if (language == "php" && PhpDangerousVar.IsMatch(expr)) return false;
        return !Whitelist.TryGetValue(language, out var rx) || rx.IsMatch(expr);
    }

    /// <summary>Mo ta ngan hinh dang chap nhan, de hien cho nguoi dung khi bieu thuc bi tu choi.</summary>
    public static string Hint(string language) => language switch
    {
        "php" => "vi du $_SESSION['user_id']",
        "csharp" => "vi du User.FindFirstValue(ClaimTypes.Role)",
        "python" => "vi du session['user_id'] hoac current_user.id",
        "node" => "vi du req.session.userId hoac req.user.id",
        _ => "mot bieu thuc ngan, khong co ; ` xuong dong hay __",
    };
}
