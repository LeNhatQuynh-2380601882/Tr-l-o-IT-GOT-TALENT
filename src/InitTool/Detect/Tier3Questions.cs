using System.Text.Json;
using System.Text.RegularExpressions;
using InitTool.Ai;
using InitTool.Io;
using InitTool.Scan;

namespace InitTool.Detect;

/// <summary>Vai tro cua tro ly AI ung voi mot vai tro cua website. AiRole thuoc guest|staff|manager (khong co admin).</summary>
public sealed record RoleMapping(string AiRole, string? DepartmentCode);

public sealed record IntegrationAnswers(
    DetectionResult Detection,
    IReadOnlyDictionary<string, RoleMapping> RoleMap,
    IReadOnlyDictionary<string, string> DepartmentMap,
    bool DepartmentPerUser,
    string SiteOrigin,
    string SiteId,
    IReadOnlyList<(string Code, string Name)> Departments);

/// <summary>
/// Tang 3: hoi nguoi dung nhung gi tang 1-2 chua xac dinh, roi quy doi vai tro/phong ban cua website
/// sang vai tro/phong ban cua tro ly AI. Khong goi AI, khong ghi file.
/// </summary>
public static class Tier3Questions
{
    public const int MaxAttempts = 10;
    private const long MaxReadBytes = 512 * 1024;

    /// <summary>"khac": ngon ngu khong co mau; init chi chen widget + file khoa va in huong dan tu viet endpoint.</summary>
    public const string OtherLanguage = "khac";
    private static readonly string[] Languages = { "php", "csharp", "node", "python", OtherLanguage };
    private static readonly string[] AiRoles = { "guest", "staff", "manager" };
    private static readonly string[] AiRoleLabels =
    {
        "guest   - Khach (chi xem tai lieu cong khai)",
        "staff   - Nhan vien (tai lieu cua phong ban minh)",
        "manager - Quan ly (tai lieu cua phong ban minh va tai lieu quan ly)",
    };

    private static readonly Regex DepartmentCodeRx = new("^[a-z0-9-]+$", RegexOptions.CultureInvariant);

    public static IntegrationAnswers Complete(DetectionResult? partial, ProjectScan scan, IConsoleIO io)
    {
        var d = partial ?? NewBlank(scan, io);

        // --- nhung gi tang 1-2 con thieu ---
        var layout = d.LayoutFile;
        if (layout is null)
            layout = AskValid<string>(io, "Duong dan file layout chung cua website (file co the </body>), tinh tu thu muc goc, vi du views/footer.php", null,
                raw => ValidateLayout(raw, scan));

        // Ngon ngu tu viet endpoint: bieu thuc khong duoc chen vao code nao nen khong hoi; hoi URL endpoint se tu viet.
        var manual = Plan.ChangePlanner.IsManual(d);
        var endpointUrl = d.EndpointUrl;
        if (manual && d.ProfileName == BlankProfile)
            endpointUrl = AskValid<string>(io, "URL cua endpoint token ban se tu viet tren website (bat dau bang /)", "/api/ai-token", ValidateEndpointUrl);

        var userId = d.UserIdExpr
            ?? (manual ? null : AskExpression(io, d.Language, "Bieu thuc lay ma nguoi dung dang nhap"));
        var role = d.RoleExpr
            ?? (manual ? null : AskExpression(io, d.Language, "Bieu thuc lay vai tro cua nguoi dung dang nhap"));

        IReadOnlyList<string> roles = FromDetection(d.Roles, "vai tro", io);
        if (roles.Count == 0)
            roles = AskList(io, "Cac vai tro cua website (cach nhau dau phay, vi du user,it,admin)");

        var perUser = d.DepartmentExpr is not null;
        IReadOnlyList<string> deptValues = Array.Empty<string>();
        if (perUser)
        {
            deptValues = FromDetection(d.DepartmentValues, "gia tri phong ban", io);
            if (deptValues.Count == 0)
                deptValues = AskList(io, "Cac gia tri phong ban cua website (cach nhau dau phay, vi du IT,KD)");
        }

        // --- quy doi vai tro ---
        var roleMap = new Dictionary<string, RoleMapping>(StringComparer.Ordinal)
        {
            [""] = new RoleMapping("guest", null), // chua dang nhap luon la Khach, khong hoi
        };
        var departmentMap = new Dictionary<string, string>(StringComparer.Ordinal);

        if (!perUser)
            io.Warn("Website khong co truong phong ban: moi vai tro se chung mot phong ban cua tro ly AI, "
                    + "nhan vien cung vai tro chung mot phong (khong tach duoc phong ban theo tung nguoi).");

        foreach (var siteRole in roles)
        {
            if (siteRole.Contains("admin", StringComparison.OrdinalIgnoreCase))
                io.Info($"Vai tro '{siteRole}': quan tri dung link /ai-admin do cai-dat.bat in ra; trong widget ho la Khach "
                        + "(khoa cua website khong cap duoc quyen admin).");

            var aiRole = ChooseAiRole(io, siteRole);
            string? dept = null;
            if (!perUser && aiRole != "guest")
                dept = AskDepartmentCode(io, $"Ma phong ban cho vai tro '{siteRole}'", Slug(siteRole));
            roleMap[siteRole] = new RoleMapping(aiRole, dept);
        }

        if (perUser)
            foreach (var value in deptValues)
                departmentMap[value] = AskDepartmentCode(io, $"Ma phong ban cho gia tri '{value}' cua website", Slug(value));

        // --- danh sach phong ban (ma + ten) ---
        var codes = roleMap.Values.Select(m => m.DepartmentCode).Concat(departmentMap.Values)
            .Where(c => c is not null).Select(c => c!).Distinct(StringComparer.Ordinal).ToList();
        var departments = new List<(string Code, string Name)>();
        foreach (var code in codes)
        {
            var name = io.Ask($"Ten hien thi cua phong ban '{code}'", code);
            name = new string(name.Where(c => !char.IsControl(c)).ToArray()).Trim();
            if (name.Length > MaxNameLength) name = name[..MaxNameLength].Trim();
            departments.Add((code, name.Length == 0 ? code : name));
        }

        var origin = AskValid<string>(io, "Dia chi goc (origin) cua website, chi gom http(s)://may:cong, khong co duong dan",
            SuggestOrigin(scan), ValidateOrigin);

        var detection = d with
        {
            LayoutFile = layout,
            EndpointUrl = endpointUrl,
            UserIdExpr = userId,
            RoleExpr = role,
            Roles = roles,
            DepartmentValues = deptValues,
        };

        return new IntegrationAnswers(detection, roleMap, departmentMap, perUser, origin, Tier2AiProposer.SafeName(scan.Root), departments);
    }

    // ---------- khoi tao khi chua nhan dien duoc gi ----------

    private const string BlankProfile = "hoi-nguoi-dung";

    private static DetectionResult NewBlank(ProjectScan scan, IConsoleIO io)
    {
        var index = io.Choose("Website viet bang ngon ngu nao?", new[] { "PHP", "C# (ASP.NET)", "Node.js", "Python", "Khac (tu viet endpoint)" });
        if (index < 0 || index >= Languages.Length) throw new InvalidOperationException("Khong nhan duoc lua chon ngon ngu.");
        var language = Languages[index];

        var (path, url, template) = language switch
        {
            "php" => ("api/ai-token.php", "/api/ai-token.php", "php"),
            "csharp" => ("Controllers/AiTokenController.cs", "/api/ai-token", "aspnet"),
            "node" => ("routes/ai-token.js", "/api/ai-token", "node"),
            OtherLanguage => ("", "/api/ai-token", Tier2AiProposer.ManualTemplate), // khong tao file endpoint
            _ => ("ai_token.py", "/api/ai-token", scan.Files.Any(f => f.EndsWith("manage.py", StringComparison.OrdinalIgnoreCase)) ? "python-django" : "python-flask"),
        };

        return new DetectionResult(
            ProfileName: BlankProfile,
            Language: language,
            Confidence: Confidence.Thap,
            LayoutFile: null,
            UserIdExpr: null,
            RoleExpr: null,
            DepartmentExpr: null,
            Roles: Array.Empty<string>(),
            DepartmentValues: Array.Empty<string>(),
            EndpointPath: path,
            EndpointUrl: url,
            TemplateName: template,
            Registration: null,
            Notes: new[] { "Thong tin do nguoi dung nhap tay." });
    }

    // ---------- hoi va kiem tra ----------

    private static T AskValid<T>(IConsoleIO io, string question, string? defaultValue, Func<string, (T? Value, string? Error)> validate) where T : class
    {
        for (var i = 0; i < MaxAttempts; i++)
        {
            var raw = io.Ask(question, defaultValue);
            if (string.IsNullOrWhiteSpace(raw)) raw = defaultValue ?? "";
            var (value, error) = validate(raw);
            if (value is not null) return value;
            io.Warn(error ?? "Gia tri khong hop le, vui long nhap lai.");
        }
        throw new InvalidOperationException("Khong nhan duoc cau tra loi hop le: " + question);
    }

    private static (string? Value, string? Error) ValidateLayout(string raw, ProjectScan scan)
    {
        var p = raw.Trim().Trim('"').Replace('\\', '/');
        while (p.StartsWith("./", StringComparison.Ordinal)) p = p[2..];
        if (p.Length == 0) return (null, "Chua nhap duong dan.");
        if (p.StartsWith('/') || p.Contains(':') || Path.IsPathRooted(p))
            return (null, "Phai la duong dan tuong doi so voi thu muc goc cua website (khong dung duong dan tuyet doi hay o dia).");
        var found = scan.Files.FirstOrDefault(f => f.Equals(p, StringComparison.OrdinalIgnoreCase));
        if (found is null) return (null, $"Khong co file '{p}' trong website. Nhap lai duong dan tinh tu thu muc goc.");
        if (SecretRedactor.IsForbiddenFile(found)) return (null, "File nay thuoc loai khong duoc phep chinh sua (file bi mat/nhi phan). Chon file khac.");
        return (found, null);
    }

    private static string AskExpression(IConsoleIO io, string language, string question)
        => AskValid<string>(io, $"{question} ({ExpressionSafety.Hint(language)})", null, raw =>
        {
            var expr = raw.Trim();
            return ExpressionSafety.IsSafe(expr, language)
                ? (expr, null)
                : (null, $"Bieu thuc khong an toan hoac sai dang cho {language}; no se duoc chen vao ma nguon nen chi nhan {ExpressionSafety.Hint(language)}.");
        });

    private static IReadOnlyList<string> AskList(IConsoleIO io, string question)
        => AskValid<List<string>>(io, question, null, raw =>
        {
            var items = Distinct(raw.Split(','));
            if (items.Count == 0) return (null, "Can it nhat mot gia tri.");
            var bad = items.FirstOrDefault(i => !IsSafeName(i));
            return bad is null
                ? (items, null)
                : (null, $"Gia tri '{bad}' khong hop le: chi dung chu cai (co dau), so, dau cach va _ . @ : -, toi da {MaxNameLength} ky tu, khong co '__'.");
        });

    private static string AskDepartmentCode(IConsoleIO io, string question, string suggestion)
        => AskValid<string>(io, $"{question} (chi gom a-z, 0-9 va dau gach ngang)", DepartmentCodeRx.IsMatch(suggestion) ? suggestion : null, raw =>
        {
            var code = raw.Trim();
            return DepartmentCodeRx.IsMatch(code)
                ? (code, null)
                : (null, $"Ma phong ban '{code}' khong hop le: chi dung chu thuong a-z, so 0-9 va dau gach ngang (vi du ky-thuat).");
        });

    private static string ChooseAiRole(IConsoleIO io, string siteRole)
    {
        var index = io.Choose($"Vai tro '{siteRole}' cua website ung voi vai tro nao cua tro ly AI?", AiRoleLabels);
        if (index < 0 || index >= AiRoles.Length) throw new InvalidOperationException("Khong nhan duoc lua chon vai tro.");
        return AiRoles[index];
    }

    // ten vai tro / gia tri phong ban cua website se thanh khoa trong ma sinh ra: chi nhan ky tu an toan
    private static readonly Regex SafeNameRx = new(@"^[\p{L}\p{N} _.@:-]+$", RegexOptions.CultureInvariant);
    private const int MaxNameLength = 100;

    private static bool IsSafeName(string value)
        => value.Length is > 0 and <= MaxNameLength && SafeNameRx.IsMatch(value) && !value.Contains("__");

    /// <summary>Gia tri do tang 1-2 de xuat: loai gia tri khong an toan, bao so luong (khong in gia tri goc).</summary>
    private static List<string> FromDetection(IEnumerable<string> raw, string label, IConsoleIO io)
    {
        var all = Distinct(raw);
        var safe = all.Where(IsSafeName).ToList();
        if (safe.Count < all.Count)
            io.Warn($"Bo {all.Count - safe.Count} {label} do de xuat co ky tu khong an toan.");
        return safe;
    }

    private static List<string> Distinct(IEnumerable<string> raw)
        => raw.Select(s => s.Trim())
            .Where(s => s.Length is > 0 and <= 100 && !s.Any(char.IsControl))
            .Distinct(StringComparer.Ordinal)
            .ToList();

    private static string Slug(string value)
        => Regex.Replace(value.ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');

    private static (string? Value, string? Error) ValidateEndpointUrl(string raw)
    {
        var url = raw.Trim();
        return url.StartsWith('/') && !url.StartsWith("//", StringComparison.Ordinal) && url.Length <= 200
               && !url.Any(c => char.IsControl(c) || char.IsWhiteSpace(c) || c is '"' or '\'' or '<' or '>' or '\\')
            ? (url, null)
            : (null, $"URL '{url}' khong hop le: phai bat dau bang / (vi du /api/ai-token), khong co khoang trang hay dau nhay.");
    }

    // ---------- origin ----------

    private static (string? Value, string? Error) ValidateOrigin(string raw)
    {
        var text = raw.Trim();
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || string.IsNullOrEmpty(uri.Host)
            || uri.AbsolutePath != "/" || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment)
            || !string.IsNullOrEmpty(uri.UserInfo))
            return (null, "Dia chi goc phai la URL http hoac https day du, chi co may va cong, khong co duong dan (vi du http://localhost:8080).");
        return (uri.GetLeftPart(UriPartial.Authority), null);
    }

    private static string SuggestOrigin(ProjectScan scan)
    {
        var settings = scan.Files
            .Where(f => f.Equals("Properties/launchSettings.json", StringComparison.OrdinalIgnoreCase)
                        || f.EndsWith("/Properties/launchSettings.json", StringComparison.OrdinalIgnoreCase))
            .OrderBy(f => f.Count(c => c == '/')).ThenBy(f => f, StringComparer.Ordinal)
            .FirstOrDefault();
        if (settings is not null && FromLaunchSettings(Path.Combine(scan.Root, settings)) is { } origin) return origin;
        return "http://localhost";
    }

    private static string? FromLaunchSettings(string fullPath)
    {
        try
        {
            var info = new FileInfo(fullPath);
            if (!info.Exists || info.Length > MaxReadBytes) return null;
            using var doc = JsonDocument.Parse(File.ReadAllText(fullPath),
                new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            if (!doc.RootElement.TryGetProperty("profiles", out var profiles) || profiles.ValueKind != JsonValueKind.Object) return null;

            var urls = new List<string>();
            foreach (var profile in profiles.EnumerateObject())
                if (profile.Value.ValueKind == JsonValueKind.Object
                    && profile.Value.TryGetProperty("applicationUrl", out var app) && app.ValueKind == JsonValueKind.String)
                    urls.AddRange(app.GetString()!.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

            var valid = urls.Select(u => ValidateOrigin(u).Value).Where(u => u is not null).Select(u => u!).ToList();
            return valid.FirstOrDefault(u => u.StartsWith("https://", StringComparison.Ordinal)) ?? valid.FirstOrDefault();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }
}
