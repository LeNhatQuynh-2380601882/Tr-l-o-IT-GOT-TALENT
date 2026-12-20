using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using InitTool.Ai;
using InitTool.Io;
using InitTool.Profiles;
using InitTool.Scan;
using YamlDotNet.Core;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace InitTool.Detect;

/// <summary>
/// Tang 2: nho AI doc mot so file chon loc (da che bi mat) de de xuat cach gan tro ly vao website.
/// Chi goi AI khi nguoi dung go CO. De xuat hop le duoc luu thanh ho so profilesDir/tu-sinh/&lt;ten-thu-muc&gt;.yaml.
/// </summary>
public sealed class Tier2AiProposer(IChatAi ai, IConsoleIO io, string profilesDir)
{
    public const int MaxCandidateFiles = 8;
    public const int MaxCharsPerFile = 12_000;
    public const int MaxTreeLines = 400;
    private const long MaxReadBytes = 512 * 1024;

    private static readonly HashSet<string> KnownLanguages = new(StringComparer.Ordinal) { "php", "csharp", "node", "python" };

    private static readonly HashSet<string> TextExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".php", ".cs", ".cshtml", ".razor", ".js", ".mjs", ".ts", ".py", ".go", ".rb", ".java", ".html", ".htm",
        ".ejs", ".pug", ".hbs", ".twig", ".jsp", ".gohtml", ".tmpl", ".vue", ".erb",
    };

    private const string SystemPrompt = """
        You help integrate a chat assistant widget into an existing website. You receive a project file tree and a few
        source files (secrets already masked as ***). Reply with ONE JSON object only, no markdown, with exactly these keys:
        "language": one of php, csharp, node, python, or the real language name in lowercase (for example go, ruby, java);
        "layout_file": relative path (taken from the file tree) of the shared page layout that contains the closing body tag, or null;
        "user_id_expr": source-code expression that yields the logged-in user's id in that language, or null;
        "role_expr": expression that yields the user's role, or null;
        "department_expr": expression that yields the user's department code, or null;
        "roles": array of role names used by the site;
        "department_values": array of department codes used by the site;
        "endpoint_path": relative path of a NEW file to create that serves the token endpoint;
        "endpoint_url": URL path of that endpoint, starting with "/";
        "registration": null, or {"file": existing relative path, "insert_after_regex": regex of the line after which to insert, "line": the code line to insert} used to register the new route;
        "endpoint_code": complete source code of the token endpoint, ONLY when language is not php, csharp, node or python, otherwise null.
        Use only paths that appear in the file tree. Never use absolute paths or "..". Do not invent secrets.
        """;

    private static readonly string[] LayoutHints = { "layout", "base", "header", "footer", "master", "shared" };
    private static readonly string[] LoginHints = { "login", "auth", "session", "signin", "account", "user" };
    private static readonly Regex ExcludedPath = new(@"config|db|database|settings|secret|credential|connection",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly string[] EntryHints = { "route", "urls", "app", "main", "index", "program", "startup", "server", "wsgi", "manage" };

    public async Task<DetectionResult?> ProposeAsync(ProjectScan scan, string providerName, CancellationToken ct)
    {
        var allowed = scan.Files.Where(f => !SecretRedactor.IsForbiddenFile(f)).ToList();
        var candidates = PickCandidates(allowed);

        io.Info($"Khong nhan dien duoc bang ho so co san. Co the nho AI ({providerName}) de xuat.");
        io.Info("Cac file se duoc gui:");
        foreach (var c in candidates) io.Info("  - " + c.Rel);
        io.Info($"Kem theo cay thu muc (toi da {MaxTreeLines} dong, khong gom file bi mat).");
        io.Info("Cac dong chua mat khau/khoa/chuoi ket noi se duoc an truoc khi gui.");

        if (!io.ConfirmCo($"Gui cac file tren cho {providerName}? Cac dong chua mat khau/khoa/chuoi ket noi se duoc an truoc khi gui.")) return null;

        string? reply;
        try
        {
            reply = await ai.CompleteJsonAsync(SystemPrompt, BuildUserPrompt(scan.Root, allowed, candidates), ct);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            io.Warn("Goi AI that bai: " + e.GetType().Name);
            return null;
        }
        if (string.IsNullOrWhiteSpace(reply))
        {
            io.Warn("AI khong tra loi.");
            return null;
        }

        var result = Parse(reply, scan, allowed, out var reason);
        if (result is null)
        {
            io.Warn("De xuat cua AI khong dung dinh dang hoac co duong dan khong an toan: " + reason);
            return null;
        }

        SaveProfile(result, scan);
        return result;
    }

    // ---------- chon file va dung prompt ----------

    private sealed record Candidate(string Rel, int Score);

    private List<Candidate> PickCandidates(List<string> files)
    {
        return files
            .Where(f => TextExtensions.Contains(Path.GetExtension(f)) && !ExcludedPath.IsMatch(f))
            .Select(f => new Candidate(f, Score(f)))
            .Where(c => c.Score > 0)
            .OrderByDescending(c => c.Score)
            .ThenBy(c => c.Rel.Count(ch => ch == '/'))
            .ThenBy(c => c.Rel, StringComparer.Ordinal)
            .Take(MaxCandidateFiles)
            .ToList();
    }

    private static int Score(string path)
    {
        var name = Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
        var full = path.ToLowerInvariant();
        var score = 0;
        if (LayoutHints.Any(h => name.Contains(h))) score += 5;
        if (LoginHints.Any(h => name.Contains(h))) score += 4;
        if (EntryHints.Any(h => name == h || name.StartsWith(h))) score += 3;
        if (LoginHints.Any(h => full.Contains("/" + h)) || full.Contains("controllers/")) score += 1;
        return score;
    }

    private string BuildUserPrompt(string root, List<string> files, List<Candidate> candidates)
    {
        var sb = new StringBuilder();
        sb.AppendLine("FILE TREE:");
        foreach (var f in files.Take(MaxTreeLines)) sb.AppendLine(f);
        if (files.Count > MaxTreeLines) sb.AppendLine($"... ({files.Count - MaxTreeLines} more files not shown)");
        sb.AppendLine();
        sb.AppendLine("SOURCE FILES:");
        foreach (var c in candidates)
        {
            var text = ReadText(root, c.Rel);
            if (text is null) continue;
            text = SecretRedactor.Redact(text); // che truoc, cat sau: dong bi cat doi khong mat tu khoa
            if (text.Length > MaxCharsPerFile) text = text[..MaxCharsPerFile];
            sb.AppendLine($"=== {c.Rel} ===");
            sb.AppendLine(text);
        }
        return sb.ToString();
    }

    private static string? ReadText(string root, string relative)
    {
        var full = System.IO.Path.Combine(root, relative);
        try
        {
            var info = new FileInfo(full);
            return info.Exists && info.Length <= MaxReadBytes ? File.ReadAllText(full) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    // ---------- doc va kiem tra de xuat ----------

    private DetectionResult? Parse(string reply, ProjectScan scan, List<string> allowed, out string reason)
    {
        reason = "";
        JsonElement root;
        try
        {
            using var doc = JsonDocument.Parse(StripFence(reply));
            root = doc.RootElement.Clone();
        }
        catch (JsonException)
        {
            reason = "khong phai JSON.";
            return null;
        }
        if (root.ValueKind != JsonValueKind.Object) { reason = "JSON khong phai doi tuong."; return null; }

        var language = NormalizeLanguage(Str(root, "language"));
        if (language is null) { reason = "thieu language."; return null; }
        var known = KnownLanguages.Contains(language);
        var allowedSet = new HashSet<string>(allowed, StringComparer.Ordinal);
        var notes = new List<string> { "Do AI de xuat, can nguoi dung kiem tra." };

        string? layout = null;
        var layoutRaw = Str(root, "layout_file");
        if (layoutRaw is not null)
        {
            layout = ExistingPath(layoutRaw, allowedSet);
            if (layout is null) { reason = "layout_file nam ngoai thu muc du an, khong ton tai hoac la file bi cam."; return null; }
        }

        var endpointPath = SafeEndpointPath(Str(root, "endpoint_path"), language, scan);
        if (endpointPath is null) { reason = "endpoint_path khong hop le (trung file co san, file bi cam, sai duoi file...)."; return null; }
        var endpointUrl = Str(root, "endpoint_url");
        if (endpointUrl is null || !endpointUrl.StartsWith('/') || endpointUrl.Length > 200 || endpointUrl.Any(char.IsControl))
        {
            reason = "endpoint_url khong hop le.";
            return null;
        }

        var userId = SafeExpr(root, "user_id_expr", language, notes);
        var role = SafeExpr(root, "role_expr", language, notes);
        var department = SafeExpr(root, "department_expr", language, notes);

        Registration? registration = null;
        if (root.TryGetProperty("registration", out var reg) && reg.ValueKind == JsonValueKind.Object)
        {
            var regFile = ExistingPath(Str(reg, "file") ?? "", allowedSet);
            var regex = Str(reg, "insert_after_regex");
            var line = Str(reg, "line");
            if (regFile is null || regex is null || line is null || !IsValidRegex(regex)
                || regex.Any(char.IsControl) || line.Any(char.IsControl))
            {
                reason = "registration khong hop le.";
                return null;
            }
            if (known && !IsSafeRegistrationLine(language, line, endpointPath))
                notes.Add("Bo dong dang ky route do AI de xuat (khong theo hinh dang an toan), can nguoi dung them tay.");
            else if (!known)
                notes.Add("Ngon ngu khac: tu dang ky endpoint theo huong dan.");
            else if (language == "csharp")
                notes.Add("ASP.NET tu tim controller, khong can dong dang ky.");
            else
                registration = new Registration(regFile, regex, line);
        }

        var endpointCode = known ? null : Str(root, "endpoint_code");
        if (!known && string.IsNullOrWhiteSpace(endpointCode))
        {
            reason = "ngon ngu la nhung khong co endpoint_code.";
            return null;
        }

        if (layout is null) notes.Add("AI khong chi ra file layout.");

        return new DetectionResult(
            ProfileName: "tu-sinh-" + SafeName(scan.Root),
            Language: language,
            Confidence: Confidence.TrungBinh,
            LayoutFile: layout,
            UserIdExpr: userId,
            RoleExpr: role,
            DepartmentExpr: department,
            Roles: Strings(root, "roles"),
            DepartmentValues: Strings(root, "department_values"),
            EndpointPath: endpointPath,
            EndpointUrl: endpointUrl,
            TemplateName: known ? TemplateFor(language, scan) : "ai",
            Registration: registration,
            AiWrittenEndpoint: endpointCode,
            Notes: notes);
    }

    private static string? NormalizeLanguage(string? raw)
    {
        var l = raw?.Trim().ToLowerInvariant();
        return l switch
        {
            null or "" => null,
            "php" => "php",
            "csharp" or "c#" or "cs" or "dotnet" or "aspnet" or "asp.net" => "csharp",
            "node" or "nodejs" or "node.js" or "javascript" or "js" or "typescript" => "node",
            "python" or "py" => "python",
            _ => l.Length <= 30 && l.All(c => char.IsLetterOrDigit(c) || c is '+' or '-' or '.') ? l : null,
        };
    }

    private static string TemplateFor(string language, ProjectScan scan) => language switch
    {
        "csharp" => "aspnet",
        "python" => scan.Files.Any(f => f.EndsWith("manage.py", StringComparison.OrdinalIgnoreCase)) ? "python-django" : "python-flask",
        _ => language,
    };

    private static string? Str(JsonElement obj, string name)
        => obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(v.GetString())
            ? v.GetString()!.Trim()
            : null;

    // moi bien PHP bat dau $_ ngoai $_SESSION, va $GLOBALS
    private static readonly Regex PhpDangerousVar = new(@"\$(?:_(?!SESSION\b)\w*|GLOBALS\b)", RegexOptions.CultureInvariant);

    private static readonly Dictionary<string, Regex> ExprWhitelist = new()
    {
        ["php"] = new(@"^(\$_SESSION(\[['""][\w-]+['""]\])+|\$\w+(->\w+)*)$", RegexOptions.CultureInvariant),
        ["csharp"] = new(@"^(User|HttpContext\.User)\.[\w.]+(\([\w.]*\))?$", RegexOptions.CultureInvariant),
        ["python"] = new(@"^(session\[['""][\w-]+['""]\]|current_user(\.\w+)+|request\.user(\.\w+)+|session\.get\(['""][\w-]+['""]\))$", RegexOptions.CultureInvariant),
        ["node"] = new(@"^req\.(session|user)(\.\w+)+$", RegexOptions.CultureInvariant),
    };

    /// <summary>Bieu thuc di vao ma sinh ra: khong an toan (; ` xuong dong, qua dai, ngoai whitelist) -> null kem ghi chu.</summary>
    private static string? SafeExpr(JsonElement obj, string name, string language, List<string> notes)
    {
        var s = Str(obj, name);
        if (s is null) return null;
        var ok = s.Length <= 200 && !s.Any(c => char.IsControl(c) || c is ';' or '`') && !s.Contains("__");
        if (ok && language == "php" && PhpDangerousVar.IsMatch(s)) ok = false;
        if (ok && ExprWhitelist.TryGetValue(language, out var rx)) ok = rx.IsMatch(s);
        if (ok) return s;
        notes.Add($"Bo {name} do AI de xuat vi khong theo hinh dang an toan cua {language}; se hoi nguoi dung.");
        return null;
    }

    private static bool IsSafeRegistrationLine(string language, string line, string endpointPath)
    {
        var stem = Path.GetFileNameWithoutExtension(endpointPath);
        var file = Path.GetFileName(endpointPath);
        const string P = @"[\w./\-]+";
        switch (language)
        {
            case "php":
                return Regex.IsMatch(line, @"^(require|include)(_once)?[\s(]+['""]" + P + @"['""]\s*\)?\s*;?$")
                       && line.Contains(file, StringComparison.OrdinalIgnoreCase);
            case "node":
                return Regex.IsMatch(line, @"^(app\.use\(\s*(['""][\w/.\-]*['""]\s*,\s*)?)?require\(\s*['""]" + P + @"['""]\s*\)\s*\)?\s*;?$")
                       && line.Contains(stem, StringComparison.OrdinalIgnoreCase);
            case "python":
                return Regex.IsMatch(line, @"^(from [\w.]+ import [\w, ]+|import [\w.]+"
                           + @"|path\(\s*['""][\w/.\-]*['""]\s*,\s*[\w.]+(\s*,\s*name\s*=\s*['""][\w\-]*['""])?\s*\)\s*,?"
                           + @"|app\.register_blueprint\(\s*[\w.]+\s*\))$");
            default:
                return false; // csharp: controller tu duoc tim thay
        }
    }

    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "COM0", "LPT0", "CONIN$", "CONOUT$",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    private static readonly Dictionary<string, string[]> LanguageExtensions = new()
    {
        ["php"] = new[] { ".php" },
        ["csharp"] = new[] { ".cs" },
        ["node"] = new[] { ".js", ".mjs", ".cjs", ".ts" },
        ["python"] = new[] { ".py" },
    };

    /// <summary>File MOI do AI muon tao: khong de len file co san, khong vao thu muc/file an hay bi cam, dung duoi theo ngon ngu.</summary>
    private static string? SafeEndpointPath(string? raw, string language, ProjectScan scan)
    {
        var p = RelativeSafe(raw);
        if (p is null || p.IndexOfAny(new[] { '<', '>', '"', '|', '?', '*' }) >= 0) return null;
        if (scan.Files.Contains(p, StringComparer.OrdinalIgnoreCase)) return null;
        if (SecretRedactor.IsForbiddenFile(p)) return null;
        foreach (var seg in p.Split('/'))
        {
            if (seg.StartsWith('.') || seg.EndsWith('.') || seg.EndsWith(' ')) return null;
            var stem = seg.Contains('.') ? seg[..seg.IndexOf('.')] : seg;
            if (Reserved.Contains(stem.TrimEnd())) return null;
        }
        var ext = Path.GetExtension(p);
        if (ext.Length == 0) return null;
        if (LanguageExtensions.TryGetValue(language, out var exts)
            && !exts.Contains(ext, StringComparer.OrdinalIgnoreCase)) return null;
        return p;
    }

    private static List<string> Strings(JsonElement obj, string name)
    {
        var list = new List<string>();
        if (!obj.TryGetProperty(name, out var arr) || arr.ValueKind != JsonValueKind.Array) return list;
        foreach (var e in arr.EnumerateArray())
        {
            if (e.ValueKind != JsonValueKind.String) continue;
            var s = e.GetString()!.Trim();
            if (s.Length is > 0 and <= 100 && !s.Any(char.IsControl) && !list.Contains(s)) list.Add(s);
            if (list.Count >= 50) break;
        }
        return list;
    }

    private static bool IsValidRegex(string pattern)
    {
        try { _ = new Regex(pattern, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2)); return true; }
        catch (ArgumentException) { return false; }
    }

    /// <summary>Duong dan tuong doi an toan: khong rong, khong "..", khong tuyet doi/o dia.</summary>
    private static string? RelativeSafe(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var p = raw.Trim().Replace('\\', '/');
        if (p.Any(char.IsControl) || p.Length > 260) return null;
        if (p.StartsWith('/') || p.StartsWith('~') || p.Contains(':') || Path.IsPathRooted(p)) return null;
        var parts = p.Split('/');
        if (parts.Any(s => s is ".." or "." or "")) return null;
        return p;
    }

    private static string? ExistingPath(string raw, HashSet<string> allowed)
    {
        var p = RelativeSafe(raw);
        return p is not null && allowed.Contains(p) ? p : null;
    }

    private static string StripFence(string text)
    {
        var t = text.Trim();
        if (!t.StartsWith("```")) return t;
        var nl = t.IndexOf('\n');
        if (nl < 0) return t;
        t = t[(nl + 1)..];
        var end = t.LastIndexOf("```", StringComparison.Ordinal);
        return (end >= 0 ? t[..end] : t).Trim();
    }

    // ---------- luu ho so ----------

    public static string SafeName(string root)
    {
        var folder = System.IO.Path.GetFileName(System.IO.Path.GetFullPath(root).TrimEnd('\\', '/'));
        var decomposed = folder.Replace('đ', 'd').Replace('Đ', 'D').Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder();
        foreach (var ch in decomposed)
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark) sb.Append(char.ToLowerInvariant(ch));
        var name = Regex.Replace(sb.ToString(), "[^a-z0-9]+", "-").Trim('-');
        return name.Length == 0 ? "du-an" : name.Length > 60 ? name[..60].Trim('-') : name;
    }

    private void SaveProfile(DetectionResult r, ProjectScan scan)
    {
        var profile = new Profile
        {
            Ten = r.ProfileName,
            MoTa = "Ho so do AI de xuat cho du an " + SafeName(scan.Root),
            NgonNgu = r.Language,
            NhanDien = new NhanDienSpec { File = r.LayoutFile is null ? new() : new() { r.LayoutFile } },
            GanChat = new GanChatSpec { FileUngVien = r.LayoutFile is null ? new() : new() { r.LayoutFile } },
            NguoiDung = new NguoiDungSpec
            {
                MacDinh = new MacDinhSpec { Ma = r.UserIdExpr, VaiTro = r.RoleExpr, PhongBan = r.DepartmentExpr },
            },
            Endpoint = new EndpointSpec { Dich = r.EndpointPath, Mau = r.TemplateName, Url = r.EndpointUrl },
            DangKy = r.Registration is null
                ? null
                : new DangKySpec { File = r.Registration.File, ChenSau = r.Registration.InsertAfterRegex, Dong = r.Registration.Line },
        };

        try
        {
            var serializer = new SerializerBuilder()
                .WithNamingConvention(UnderscoredNamingConvention.Instance)
                .ConfigureDefaultValuesHandling(DefaultValuesHandling.OmitNull)
                .Build();
            var dir = System.IO.Path.Combine(profilesDir, "tu-sinh");
            Directory.CreateDirectory(dir);
            File.WriteAllText(System.IO.Path.Combine(dir, SafeName(scan.Root) + ".yaml"), serializer.Serialize(profile), new UTF8Encoding(false));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or YamlException)
        {
            io.Warn("Khong luu duoc ho so tu sinh: " + e.GetType().Name);
        }
    }
}
