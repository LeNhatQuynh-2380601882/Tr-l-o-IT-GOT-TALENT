using System.Net;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using InitTool.Detect;
using InitTool.Scan;

namespace InitTool.Plan;

/// <summary>
/// Lap ChangeSet tu cau tra loi cua nguoi dung: file endpoint moi, file khoa, the widget trong layout, dong dang ky route.
/// Khong ghi gi xuong dia; khong bao gio de len file co san.
/// </summary>
public static class ChangePlanner
{
    public const int SiteKeyBytes = 36; // 36 byte -> 48 ky tu base64url, >= 32 ky tu theo yeu cau cua loi
    public const long MaxEditableBytes = 2 * 1024 * 1024;
    public const string BackupIgnore = ".tro-ly-ai-backup/";
    private const string WidgetPath = "/widget/widget.js";

    private static readonly Dictionary<string, string> TemplateFiles = new(StringComparer.Ordinal)
    {
        ["php"] = "php/ai-token.php.tmpl",
        ["aspnet"] = "aspnet/AiTokenController.cs.tmpl",
        ["node"] = "node/ai-token.js.tmpl",
        ["python-flask"] = "python/ai_token_flask.py.tmpl",
        ["python-django"] = "python/ai_token_django.py.tmpl",
    };

    public static ChangeSet Plan(IntegrationAnswers a, ProjectScan scan, string coreUrl, string profilesDir)
    {
        var d = a.Detection;
        var root = Path.GetFullPath(scan.Root);
        var origin = ValidateCoreUrl(coreUrl);
        var aiSourced = d.ProfileName.StartsWith("tu-sinh-", StringComparison.Ordinal) || d.TemplateName == "ai";

        var endpointRel = NormalizeRel(d.EndpointPath, "duong dan file endpoint");
        var keyFileRel = KeyFileFor(d.Language);
        if (endpointRel.Equals(keyFileRel, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"File endpoint trung ten file khoa '{keyFileRel}'.");
        RefuseExisting(root, endpointRel, "file endpoint");
        RefuseExisting(root, keyFileRel, "file khoa");

        var siteKey = NewSiteKey();
        var files = new List<FileChange>();
        var notes = new List<string>();

        // 1. file endpoint (moi)
        string endpointCode;
        if (d.AiWrittenEndpoint is not null)
            endpointCode = d.AiWrittenEndpoint;
        else
        {
            var values = TemplateRenderer.BuildValues(a, KeyFileRelativeTo(endpointRel, keyFileRel, d.Language));
            endpointCode = TemplateRenderer.Render(LoadTemplate(profilesDir, d.TemplateName), values);
        }
        files.Add(new FileChange(endpointRel, null, endpointCode, d.AiWrittenEndpoint is not null || aiSourced));

        // 2. file khoa (moi) - khoa chi nam o day, ma nguon doc no luc chay
        files.Add(new FileChange(keyFileRel, null, KeyFileContent(d.Language, siteKey, a.SiteId), false));

        // 3. layout: chen the widget truoc </body> cuoi
        var edits = new Dictionary<string, (string Old, string New, bool Ai)>(StringComparer.OrdinalIgnoreCase);
        if (d.LayoutFile is null) throw new InvalidOperationException("Chua co file layout de chen widget.");
        var layoutRel = NormalizeRel(d.LayoutFile, "file layout");
        var layoutOld = ReadExisting(root, layoutRel, "file layout");
        if (layoutOld.Contains(WidgetPath, StringComparison.OrdinalIgnoreCase) == false)
        {
            var at = layoutOld.LastIndexOf("</body>", StringComparison.OrdinalIgnoreCase);
            if (at < 0) throw new InvalidOperationException($"File layout '{layoutRel}' khong co the </body> de chen widget.");
            edits[layoutRel] = (layoutOld, layoutOld[..at] + WidgetTag(origin, d.EndpointUrl) + layoutOld[at..], false);
        }

        // 4. dang ky route (neu ho so/AI co dong dang ky)
        if (d.Registration is { } reg)
        {
            var regRel = NormalizeRel(reg.File, "file dang ky route");
            var current = edits.TryGetValue(regRel, out var e) ? e.New : TryReadExisting(root, regRel);
            if (current is null)
                notes.Add($"Khong thay file '{regRel}' de dang ky route. " + ManualRegistration(d));
            else if (current.Contains(reg.Line.Trim(), StringComparison.Ordinal))
            {
                // da co dong dang ky: khong sua
            }
            else if (InsertAfterFirstMatch(current, reg.InsertAfterRegex, reg.Line) is { } inserted)
            {
                var original = edits.TryGetValue(regRel, out var prev) ? prev.Old : current;
                edits[regRel] = (original, inserted, aiSourced || (edits.TryGetValue(regRel, out var p2) && p2.Ai));
            }
            else
                notes.Add($"Khong tim thay dong khop trong '{regRel}' de chen dong dang ky. " + ManualRegistration(d));
        }
        else if (d.Language != "csharp" && d.Language != "php")
            notes.Add("Chua co dong dang ky route tu dong. " + ManualRegistration(d));

        if (d.Language is "node" or "python")
            notes.Add("Giu file khoa (.env.tro-ly-ai) ngoai thu muc web tinh; khong cho may chu web phuc vu file nay.");
        else if (d.Language == "php")
            notes.Add("Neu website dung front controller (moi request qua index.php), hay goi truc tiep file endpoint hoac them route.");

        foreach (var (rel, (oldText, newText, ai)) in edits)
            files.Add(new FileChange(rel, oldText, newText, ai));

        return new ChangeSet(files, new[] { keyFileRel, BackupIgnore }, siteKey) { ManualNotes = notes };
    }

    // ---------- khoa ----------

    private static string NewSiteKey()
        => Convert.ToBase64String(RandomNumberGenerator.GetBytes(SiteKeyBytes)).Replace('+', '-').Replace('/', '_');

    private static string KeyFileFor(string language) => language switch
    {
        "php" => "ai-tro-ly.config.php",
        "csharp" => "appsettings.TroLyAi.json",
        _ => ".env.tro-ly-ai",
    };

    private static string KeyFileContent(string language, string key, string kid) => language switch
    {
        "php" => "<?php\n// Khoa ky rieng cua website cho Tro ly AI. KHONG commit file nay.\nreturn ['key' => "
                 + TemplateRenderer.Literal("php", key) + ", 'kid' => " + TemplateRenderer.Literal("php", kid) + "];\n",
        "csharp" => System.Text.Json.JsonSerializer.Serialize(
            new Dictionary<string, object> { ["TroLyAi"] = new Dictionary<string, string> { ["Key"] = key, ["Kid"] = kid } },
            new System.Text.Json.JsonSerializerOptions { WriteIndented = true }) + "\n",
        _ => $"TRO_LY_AI_KEY={key}\nTRO_LY_AI_KID={kid}\n",
    };

    /// <summary>Duong dan file khoa nhin tu file endpoint (C#: tinh tu thu muc goc ung dung vi mau doc ContentRootPath).</summary>
    private static string KeyFileRelativeTo(string endpointRel, string keyFileRel, string language)
    {
        if (language == "csharp") return keyFileRel;
        var depth = endpointRel.Count(c => c == '/');
        return string.Concat(Enumerable.Repeat("../", depth)) + keyFileRel;
    }

    // ---------- duong dan va doc file ----------

    private static string NormalizeRel(string raw, string what)
    {
        var p = (raw ?? "").Trim().Replace('\\', '/');
        while (p.StartsWith("./", StringComparison.Ordinal)) p = p[2..];
        if (p.Length == 0 || p.StartsWith('/') || p.Contains(':') || Path.IsPathRooted(p)
            || p.Split('/').Any(s => s.Length == 0 || s == "." || s == "..") || p.Any(char.IsControl))
            throw new InvalidOperationException($"Khong chap nhan {what}: '{raw}' (phai la duong dan tuong doi, nam trong thu muc website).");
        return p;
    }

    private static string FullPath(string root, string rel)
    {
        var full = Path.GetFullPath(Path.Combine(root, rel));
        var prefix = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Duong dan '{rel}' nam ngoai thu muc website.");
        return full;
    }

    private static void RefuseExisting(string root, string rel, string what)
    {
        var full = FullPath(root, rel);
        if (File.Exists(full) || Directory.Exists(full))
            throw new InvalidOperationException($"Khong tao {what} '{rel}': da ton tai trong website, init khong ghi de file co san.");
    }

    private static string ReadExisting(string root, string rel, string what)
        => TryReadExisting(root, rel) ?? throw new InvalidOperationException($"Khong doc duoc {what} '{rel}'.");

    private static string? TryReadExisting(string root, string rel)
    {
        var full = FullPath(root, rel);
        var info = new FileInfo(full);
        if (!info.Exists) return null;
        if (info.Length > MaxEditableBytes) throw new InvalidOperationException($"File '{rel}' qua lon de sua tu dong.");
        return File.ReadAllText(full);
    }

    // ---------- widget va dang ky ----------

    private static string ValidateCoreUrl(string coreUrl)
    {
        if (!Uri.TryCreate(coreUrl?.Trim(), UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            throw new ArgumentException("Dia chi loi phai la URL http(s) day du.", nameof(coreUrl));
        return coreUrl!.Trim().TrimEnd('/');
    }

    private static string WidgetTag(string origin, string endpointUrl)
        => $"<script src=\"{Attr(origin)}{WidgetPath}\" data-api=\"{Attr(origin)}\" data-token-url=\"{Attr(endpointUrl)}\"></script>";

    private static string Attr(string value) => WebUtility.HtmlEncode(value);

    /// <summary>Chen line sau dong khop dau tien (khop tung dong, khong gom ky tu xuong dong); null neu khong dong nao khop.</summary>
    private static string? InsertAfterFirstMatch(string text, string pattern, string line)
    {
        Regex rx;
        try { rx = new Regex(pattern, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2)); }
        catch (ArgumentException) { return null; }

        try
        {
            var pos = 0;
            while (pos <= text.Length)
            {
                var nl = text.IndexOf('\n', pos);
                var lineEnd = nl < 0 ? text.Length : nl;
                var raw = text[pos..lineEnd];
                if (rx.IsMatch(raw.TrimEnd('\r')))
                {
                    var eol = raw.EndsWith('\r') ? "\r\n" : "\n";
                    return nl < 0
                        ? text + eol + line
                        : text[..(nl + 1)] + line + eol + text[(nl + 1)..];
                }
                if (nl < 0) break;
                pos = nl + 1;
            }
        }
        catch (RegexMatchTimeoutException) { }
        return null;
    }

    private static string ManualRegistration(DetectionResult d) => $"Endpoint moi '{d.EndpointPath}' (URL {d.EndpointUrl}) can duoc dang ky. " + ManualHint(d);

    private static string ManualHint(DetectionResult d) => d.TemplateName switch
    {
        "node" => $"Them vao file khoi dong (sau khi tao app): app.use('{d.EndpointUrl}', require('./{TrimExt(d.EndpointPath)}'));",
        "python-flask" => "Them vao file khoi dong sau khi tao app: app.register_blueprint(__import__(\"ai_token\").ai_token_bp)",
        "python-django" => "Them vao urlpatterns trong urls.py goc: path(\"api/ai-token\", __import__(\"ai_token\").ai_token_view),",
        _ => $"Dang ky file '{d.EndpointPath}' theo cach cua website de phuc vu URL '{d.EndpointUrl}'.",
    };

    private static string TrimExt(string path) => path.Replace('\\', '/') is var p && p.LastIndexOf('.') > p.LastIndexOf('/') ? p[..p.LastIndexOf('.')] : p;

    private static string LoadTemplate(string profilesDir, string templateName)
    {
        if (!TemplateFiles.TryGetValue(templateName, out var rel))
            throw new InvalidOperationException($"Khong co mau endpoint '{templateName}'.");
        var path = Path.Combine(profilesDir, "templates", rel.Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(path)) throw new InvalidOperationException($"Thieu file mau: {path}");
        return File.ReadAllText(path);
    }
}
