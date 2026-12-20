using System.Text.RegularExpressions;
using InitTool.Profiles;
using InitTool.Scan;

namespace InitTool.Detect;

/// <summary>Tang 1: doi chieu du an voi cac ho so YAML co san, khong goi AI.</summary>
public static class Tier1Detector
{
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromSeconds(2);
    private const long MaxReadBytes = 512 * 1024;
    private const RegexOptions Rx = RegexOptions.CultureInvariant | RegexOptions.Multiline;

    private static readonly HashSet<string> TextExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".php", ".cs", ".cshtml", ".csproj", ".js", ".ts", ".json", ".py", ".html", ".ejs", ".sql", ".txt",
    };

    private static readonly Regex PreferredName = new(@"layout|footer|base|_Layout", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static DetectionResult? Detect(ProjectScan scan, IReadOnlyList<Profile> profiles)
    {
        var content = new ContentCache(scan.Root);

        foreach (var profile in profiles)
        {
            try
            {
                if (!Matches(profile, scan, content)) continue;
                return Build(profile, scan, content);
            }
            catch (Exception e) when (e is ArgumentException or RegexMatchTimeoutException)
            {
                // ho so co regex hong/qua cham: bo qua ho so nay, thu ho so khac
            }
        }
        return null;
    }

    private static bool Matches(Profile profile, ProjectScan scan, ContentCache content)
    {
        var spec = profile.NhanDien;
        if (spec.File.Count == 0 && spec.NoiDung.Count == 0) return false;

        var candidates = spec.File.Count == 0
            ? scan.Files.Where(IsText).ToList()
            : scan.Files.Where(f => spec.File.Any(g => GlobMatch(g, f))).ToList();
        if (candidates.Count == 0) return false;
        if (spec.NoiDung.Count == 0) return true;

        var regexes = spec.NoiDung.Select(p => MakeRegex(p, Rx | RegexOptions.IgnoreCase)).ToList();
        return candidates.Any(f => content.Get(f) is { } text && regexes.Any(r => r.IsMatch(text)));
    }

    private static Regex MakeRegex(string pattern, RegexOptions options)
        => new(pattern, options, RegexTimeout);

    private static DetectionResult Build(Profile profile, ProjectScan scan, ContentCache content)
    {
        var notes = new List<string>();
        var layout = FindLayout(profile, scan, content);
        var userId = FindExpression(profile.NguoiDung.Ma, profile.NguoiDung.MacDinh.Ma, "ma nguoi dung", scan, content, notes);
        var role = FindExpression(profile.NguoiDung.VaiTro, profile.NguoiDung.MacDinh.VaiTro, "vai tro", scan, content, notes);
        var department = FindExpression(profile.NguoiDung.PhongBan, profile.NguoiDung.MacDinh.PhongBan, "phong ban", scan, content, notes);
        var roles = FindRoles(profile, scan, content);
        var registration = ResolveRegistration(profile, scan);

        if (layout is null) notes.Add("Khong tim thay file layout co </body>.");
        if (userId is null) notes.Add("Khong tim thay bieu thuc lay ma nguoi dung dang nhap.");
        if (role is null) notes.Add("Khong tim thay bieu thuc lay vai tro.");
        if (department is null) notes.Add("Khong tim thay bieu thuc lay phong ban.");

        var confidence = (layout, userId) switch
        {
            (not null, not null) => Confidence.Cao,
            (null, null) => Confidence.Thap,
            _ => Confidence.TrungBinh,
        };

        return new DetectionResult(
            ProfileName: profile.Ten,
            Language: profile.NgonNgu,
            Confidence: confidence,
            LayoutFile: layout,
            UserIdExpr: userId,
            RoleExpr: role,
            DepartmentExpr: department,
            Roles: roles,
            DepartmentValues: Array.Empty<string>(),
            EndpointPath: profile.Endpoint.Dich,
            EndpointUrl: profile.Endpoint.Url,
            TemplateName: profile.Endpoint.Mau,
            Registration: registration,
            AiWrittenEndpoint: null,
            Notes: notes);
    }

    private static string? FindLayout(Profile profile, ProjectScan scan, ContentCache content)
    {
        var withBody = scan.Files
            .Where(f => profile.GanChat.FileUngVien.Any(g => GlobMatch(g, f)))
            .Where(f => content.Get(f) is { } t && t.Contains("</body>", StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (withBody.Count == 0) return null;

        return withBody
            .OrderByDescending(f => PreferredName.IsMatch(Path.GetFileName(f)))
            .ThenBy(f => f.Count(c => c == '/'))
            .ThenBy(f => f, StringComparer.Ordinal)
            .First();
    }

    private static string? FindExpression(List<string> patterns, string? fallback, string label,
        ProjectScan scan, ContentCache content, List<string> notes)
    {
        var found = FindExpressionInSource(patterns, scan, content);
        if (found is null && !string.IsNullOrEmpty(fallback))
        {
            notes.Add($"Khong thay {label} trong ma nguon, dung bieu thuc mac dinh cua ho so: {fallback}");
            return fallback;
        }
        return found;
    }

    private static string? FindExpressionInSource(List<string> patterns, ProjectScan scan, ContentCache content)
    {
        foreach (var pattern in patterns)
        {
            var regex = MakeRegex(pattern, Rx);
            foreach (var file in scan.Files.Where(IsText))
            {
                if (content.Get(file) is not { } text) continue;
                var m = regex.Match(text);
                if (m.Success && m.Groups.Count > 1 && m.Groups[1].Success) return m.Groups[1].Value;
            }
        }
        return null;
    }

    private static IReadOnlyList<string> FindRoles(Profile profile, ProjectScan scan, ContentCache content)
    {
        var roles = new List<string>();
        foreach (var source in profile.VaiTroNguon)
        {
            var regex = MakeRegex(source.Regex, Rx | RegexOptions.IgnoreCase);
            foreach (var file in scan.Files.Where(f => GlobMatch(source.File, f)))
            {
                if (content.Get(file) is not { } text) continue;
                foreach (Match m in regex.Matches(text))
                {
                    if (!m.Groups[1].Success) continue;
                    foreach (var value in ParseValues(m.Groups[1].Value))
                        if (!roles.Contains(value, StringComparer.Ordinal)) roles.Add(value);
                }
            }
        }
        return roles;
    }

    // "'user','it','admin'" -> user, it, admin ; "Admin,Staff" -> Admin, Staff
    private static IEnumerable<string> ParseValues(string raw)
    {
        var quoted = Regex.Matches(raw, @"['""]([^'""]+)['""]");
        if (quoted.Count > 0)
            return quoted.Select(q => q.Groups[1].Value.Trim());
        return raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    private static Registration? ResolveRegistration(Profile profile, ProjectScan scan)
    {
        var spec = profile.DangKy;
        if (spec is null || spec.File.Length == 0) return null;

        var file = scan.Files
            .Where(f => GlobMatch(spec.File, f))
            .OrderByDescending(f => HasProjectSibling(f, scan))
            .ThenBy(f => f.Count(c => c == '/'))
            .ThenBy(f => f, StringComparer.Ordinal)
            .FirstOrDefault();
        return file is null ? null : new Registration(file, spec.ChenSau, spec.Dong);
    }

    // Django: urls.py goc nam canh settings.py/wsgi.py cua du an, khong phai urls.py cua app con.
    private static bool HasProjectSibling(string file, ProjectScan scan)
    {
        var slash = file.LastIndexOf('/');
        var dir = slash < 0 ? "" : file[..(slash + 1)];
        return scan.Files.Contains(dir + "settings.py") || scan.Files.Contains(dir + "wsgi.py");
    }

    private static bool IsText(string path) => TextExtensions.Contains(Path.GetExtension(path));

    /// <summary>Glob: * (trong mot thu muc), ** (nhieu cap), ? ; mau khong co '/' khop ten file o moi cap.</summary>
    internal static bool GlobMatch(string glob, string path)
    {
        var regex = new System.Text.StringBuilder("^");
        if (!glob.Contains('/')) regex.Append("(?:.*/)?");
        for (var i = 0; i < glob.Length; i++)
        {
            var c = glob[i];
            if (c == '*' && i + 1 < glob.Length && glob[i + 1] == '*')
            {
                var slash = i + 2 < glob.Length && glob[i + 2] == '/';
                regex.Append(slash ? "(?:.*/)?" : ".*");
                i += slash ? 2 : 1;
            }
            else if (c == '*') regex.Append("[^/]*");
            else if (c == '?') regex.Append("[^/]");
            else regex.Append(Regex.Escape(c.ToString()));
        }
        regex.Append('$');
        return Regex.IsMatch(path, regex.ToString(), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    private sealed class ContentCache(string root)
    {
        private readonly Dictionary<string, string?> _cache = new(StringComparer.Ordinal);

        public string? Get(string relative)
        {
            if (_cache.TryGetValue(relative, out var cached)) return cached;

            string? text = null;
            var full = Path.Combine(root, relative);
            if (IsText(relative) && new FileInfo(full) is { Exists: true } info && info.Length <= MaxReadBytes)
                text = File.ReadAllText(full);
            _cache[relative] = text;
            return text;
        }
    }
}
