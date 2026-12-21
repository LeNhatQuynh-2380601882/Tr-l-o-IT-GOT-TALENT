using System.Diagnostics;
using System.Text;
using InitTool.Detect;
using InitTool.Plan;
using InitTool.Scan;

namespace InitTool.Tests;

/// <summary>Du lieu dung chung cho test lap thay doi / mau endpoint.</summary>
internal static class PlanTestData
{
    public const string CoreUrl = "http://localhost:8080";
    public const string LayoutPath = "layout.html";
    public const string Layout = "<html><body>\n<p>xin chao</p>\n</body></html>\n";

    public static string ProfilesDir => Path.Combine(AppContext.BaseDirectory, "profiles");

    public static DirectoryInfo NewDir()
        => Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "init-t8-" + Guid.NewGuid().ToString("N")));

    public static DirectoryInfo NewProject(string layout = Layout, params (string Rel, string Content)[] extra)
    {
        var dir = NewDir();
        Write(dir.FullName, LayoutPath, layout);
        foreach (var (rel, content) in extra) Write(dir.FullName, rel, content);
        return dir;
    }

    public static void Write(string root, string rel, string content)
    {
        var full = Path.Combine(root, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content, new UTF8Encoding(false));
    }

    /// <summary>Detection chuan cho tung mau (php | aspnet | node | python-flask | python-django).</summary>
    public static DetectionResult Detection(string template, bool withRoleDept = true, Registration? registration = null,
        string profileName = "test")
    {
        var (lang, path, url, user, role, dept) = template switch
        {
            "php" => ("php", "api/ai-token.php", "/api/ai-token.php", "$_SESSION['user_id']", "$_SESSION['role']", "$_SESSION['department']"),
            "aspnet" => ("csharp", "Controllers/AiTokenController.cs", "/api/ai-token", "User.FindFirstValue(ClaimTypes.NameIdentifier)",
                "User.FindFirstValue(ClaimTypes.Role)", "User.FindFirstValue(\"Department\")"),
            "node" => ("node", "routes/ai-token.js", "/api/ai-token", "req.session.user.id", "req.session.user.role", "req.session.user.department"),
            "python-flask" => ("python", "ai_token.py", "/api/ai-token", "session['user_id']", "session['role']", "session['department']"),
            "python-django" => ("python", "ai_token.py", "/api/ai-token", "request.user.id", "request.user.role", "request.user.department"),
            _ => ("go", "ai_token.go", "/api/ai-token", "x", "y", "z"),
        };
        return new DetectionResult(profileName, lang, Confidence.Cao, LayoutPath, user,
            withRoleDept ? role : null, withRoleDept ? dept : null,
            new[] { "it", "user" }, new[] { "IT" }, path, url, template, registration, Array.Empty<string>());
    }

    public static IntegrationAnswers Answers(DetectionResult d, bool perUser = false,
        IReadOnlyDictionary<string, RoleMapping>? roleMap = null, IReadOnlyDictionary<string, string>? deptMap = null)
    {
        roleMap ??= perUser
            ? new Dictionary<string, RoleMapping> { [""] = new("guest", null), ["it"] = new("staff", null), ["user"] = new("guest", null) }
            : new Dictionary<string, RoleMapping> { [""] = new("guest", null), ["it"] = new("staff", "ky-thuat"), ["user"] = new("guest", null) };
        deptMap ??= perUser ? new Dictionary<string, string> { ["IT"] = "ky-thuat" } : new Dictionary<string, string>();
        return new IntegrationAnswers(d, roleMap, deptMap, perUser, CoreUrl, "site-1",
            new[] { ("ky-thuat", "Ky thuat") });
    }

    public static ChangeSet PlanOf(DirectoryInfo root, IntegrationAnswers a,
        string issuer = TemplateRenderer.Issuer, string audience = TemplateRenderer.Audience)
        => ChangePlanner.Plan(a, ProjectScanner.Scan(root.FullName), CoreUrl, ProfilesDir, issuer, audience);

    /// <summary>Ghi moi FileChange cua ChangeSet vao thu muc (giong buoc ap dung that).</summary>
    public static void Apply(DirectoryInfo root, ChangeSet cs)
    {
        foreach (var f in cs.Files) Write(root.FullName, f.RelPath, f.NewContent);
    }

    public static bool HasTool(string exe, string arg = "--version", int timeoutMs = 20000)
    {
        try
        {
            var psi = new ProcessStartInfo(exe, arg) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
            using var p = Process.Start(psi)!;
            if (!p.WaitForExit(timeoutMs)) { try { p.Kill(true); } catch { } return false; }
            return p.ExitCode == 0;
        }
        catch { return false; }
    }

    public static string Run(string exe, string args, string workDir, int timeoutMs = 90000)
    {
        var psi = new ProcessStartInfo(exe, args)
        {
            WorkingDirectory = workDir, RedirectStandardOutput = true, RedirectStandardError = true,
            UseShellExecute = false, CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
        };
        using var p = Process.Start(psi)!;
        var err = p.StandardError.ReadToEndAsync();
        var outp = p.StandardOutput.ReadToEndAsync();
        if (!p.WaitForExit(timeoutMs)) { try { p.Kill(true); } catch { } throw new TimeoutException($"{exe} {args} qua {timeoutMs}ms"); }
        Task.WaitAll(err, outp);
        if (p.ExitCode != 0) throw new InvalidOperationException($"{exe} {args} -> exit {p.ExitCode}\n{err.Result}\n{outp.Result}");
        return outp.Result;
    }
}

/// <summary>Fact tu bo qua khi may khong co cong cu (xUnit 2 khong co Assert.Skip).</summary>
public sealed class RuntimeFactAttribute : FactAttribute
{
    public RuntimeFactAttribute(string exe, string arg = "--version")
    {
        if (!PlanTestData.HasTool(exe, arg)) Skip = $"Khong co '{exe}' tren may nay.";
    }
}
