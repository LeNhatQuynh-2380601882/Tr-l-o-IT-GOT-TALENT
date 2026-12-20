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

    private const RegexOptions Opts = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(2);

    private const string Keys = @"(?:password|passwd|pwd|secret|api[_-]?key|token|connectionstring)";

    // password = 'x' | "password": "x" | 'secret' => 'x'  (gia tri trong dau nhay)
    private static readonly Regex Quoted = new(
        "(?<k>" + Keys + @"[A-Za-z0-9_\-]*[""'\]]*\s*(?:=>|:|=)\s*)(?<q>[""'])(?<v>.*?)\k<q>",
        Opts, Timeout);

    // PASSWORD=x | token: x  (gia tri khong nhay)
    private static readonly Regex Bare = new(
        "(?<k>" + Keys + @"[A-Za-z0-9_\-]*[""'\]]*\s*(?:=>|:|=(?!>))\s*)(?<v>[^\s""';,>]+)",
        Opts, Timeout);

    // Server=...;  Host=...;  (chuoi ket noi)
    private static readonly Regex Endpoint = new(
        @"(?<k>\b(?:Server|Host)\s*=\s*)(?<v>[^;""'\r\n]+)",
        Opts, Timeout);

    public static bool IsForbiddenFile(string relPath)
    {
        var parts = relPath.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return true;
        if (parts[..^1].Any(p => ForbiddenDirs.Contains(p, StringComparer.OrdinalIgnoreCase))) return true;

        var name = parts[^1];
        if (name.StartsWith(".env", StringComparison.OrdinalIgnoreCase)) return true;
        if (name.StartsWith("appsettings", StringComparison.OrdinalIgnoreCase)
            && name.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) return true;
        return ForbiddenExtensions.Contains(Path.GetExtension(name));
    }

    /// <summary>Thay gia tri sau password/secret/token/api key/connection string/Server=/Host= bang ***.</summary>
    public static string Redact(string content)
    {
        try
        {
            var text = Quoted.Replace(content, m => m.Groups["k"].Value + m.Groups["q"].Value + "***" + m.Groups["q"].Value);
            text = Bare.Replace(text, m => m.Groups["k"].Value + "***");
            return Endpoint.Replace(text, m => m.Groups["k"].Value + "***");
        }
        catch (RegexMatchTimeoutException)
        {
            return "[noi dung bi an vi khong che duoc bi mat an toan]";
        }
    }
}
