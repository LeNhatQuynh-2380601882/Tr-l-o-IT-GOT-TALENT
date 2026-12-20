using System.Text.RegularExpressions;

namespace InitTool.Ai;

public static class SecretRedactor
{
    private static readonly string[] ForbiddenDirs =
        { ".git", "node_modules", "vendor", "bin", "obj", ".tro-ly-ai-backup" };

    private static readonly HashSet<string> ForbiddenExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".pem", ".key", ".pfx", ".p12", ".crt", ".cer", ".der",
        ".exe", ".dll", ".pdb", ".so", ".dylib", ".class", ".jar", ".o", ".obj", ".bin", ".dat",
        ".zip", ".gz", ".tar", ".7z", ".rar", ".pdf", ".doc", ".docx", ".xls", ".xlsx", ".pptx",
        ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".ico", ".webp", ".svg", ".psd",
        ".woff", ".woff2", ".ttf", ".eot", ".otf", ".mp3", ".mp4", ".avi", ".mov",
        ".db", ".sqlite", ".sqlite3", ".mdf", ".ldf", ".bak", ".pyc",
    };

    private static readonly HashSet<string> ForbiddenNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ".htpasswd", ".git-credentials", "credentials.json", "secrets.yml", "secrets.yaml", "web.config",
    };

    private const RegexOptions Opts = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(2);

    public const string Marker = "// [tro-ly-ai: dong da an]";

    // Mot dong khop bat ky mau nay se bi an ca dong (thua con hon sot).
    private static readonly Regex SensitiveLine = new(
        @"pass|pwd|secret|key|token|credential|auth|dsn|connection|database_url|mysqli_connect|new\s+PDO"
        + @"|mysql:|sqlsrv:|pgsql:|jwt\.sign|AKIA[0-9A-Z]{12,}|\w+://[^/\s:@]+:[^@\s]+@|\b(?:Server|Host)\s*=",
        Opts, Timeout);

    private static readonly Regex PemBegin = new(@"-----BEGIN [A-Z0-9 ]*PRIVATE KEY", Opts, Timeout);
    private static readonly Regex PemEnd = new(@"-----END [A-Z0-9 ]*PRIVATE KEY", Opts, Timeout);

    public static bool IsForbiddenFile(string relPath)
    {
        var parts = relPath.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return true;
        if (parts[..^1].Any(p => ForbiddenDirs.Contains(p, StringComparer.OrdinalIgnoreCase))) return true;

        var name = parts[^1];
        if (name.StartsWith(".env", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".env", StringComparison.OrdinalIgnoreCase)) return true;
        if (ForbiddenNames.Contains(name)) return true;
        if (name.EndsWith(".npmrc", StringComparison.OrdinalIgnoreCase)) return true;
        if (name.StartsWith("id_rsa", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("id_dsa", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("id_ecdsa", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("id_ed25519", StringComparison.OrdinalIgnoreCase)) return true;
        if (name.StartsWith("appsettings", StringComparison.OrdinalIgnoreCase)
            && name.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) return true;
        return ForbiddenExtensions.Contains(Path.GetExtension(name));
    }

    /// <summary>
    /// An nguyen ca dong chua mat khau/khoa/token/chuoi ket noi (thay bang dong chu thich, giu nguyen so dong);
    /// khoi khoa rieng PEM bi an het.
    /// </summary>
    public static string Redact(string content)
    {
        try
        {
            var parts = content.Split('\n');
            var inPem = false;
            for (var i = 0; i < parts.Length; i++)
            {
                var cr = parts[i].EndsWith('\r') ? "\r" : "";
                var line = parts[i];
                if (inPem)
                {
                    if (PemEnd.IsMatch(line)) inPem = false;
                    parts[i] = Marker + cr;
                }
                else if (PemBegin.IsMatch(line))
                {
                    inPem = !PemEnd.IsMatch(line);
                    parts[i] = Marker + cr;
                }
                else if (SensitiveLine.IsMatch(line))
                {
                    parts[i] = Marker + cr;
                }
            }
            return string.Join('\n', parts);
        }
        catch (RegexMatchTimeoutException)
        {
            return Marker;
        }
    }
}
