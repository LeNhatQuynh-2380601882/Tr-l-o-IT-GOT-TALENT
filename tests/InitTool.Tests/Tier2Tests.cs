using InitTool.Ai;
using InitTool.Detect;
using InitTool.Profiles;
using InitTool.Scan;

namespace InitTool.Tests;

public class Tier2Tests : IDisposable
{
    private readonly string _tmp = Directory.CreateTempSubdirectory("tier2").FullName;
    public void Dispose() => Directory.Delete(_tmp, true);

    private sealed class FakeChatAi(string? reply) : IChatAi
    {
        public int Calls { get; private set; }
        public List<string> Prompts { get; } = new();

        public Task<string?> CompleteJsonAsync(string system, string user, CancellationToken ct)
        {
            Calls++;
            Prompts.Add(system + "\n" + user);
            return Task.FromResult(reply);
        }
    }

    private static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "fixtures", name);
    private string ProfilesDir => Path.Combine(_tmp, "profiles");

    private Tier2AiProposer Proposer(FakeChatAi ai, ScriptedConsoleIO? io = null) => new(ai, io ?? new ScriptedConsoleIO(), ProfilesDir);

    private const string GoJson = """
        {"language":"go","layout_file":"templates/base.html","user_id_expr":"r.Context().Value(\"uid\")",
         "role_expr":null,"department_expr":null,"roles":["user","admin"],"department_values":[],
         "endpoint_path":"aitoken.go","endpoint_url":"/api/ai-token","registration":null,
         "endpoint_code":"package main\n// token endpoint"}
        """;

    private string MakeSite(Dictionary<string, string> files)
    {
        var root = Path.Combine(_tmp, "site");
        foreach (var (rel, content) in files)
        {
            var full = Path.Combine(root, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, content);
        }
        return root;
    }

    [Fact]
    public async Task Forbidden_files_are_never_sent()
    {
        var root = MakeSite(new()
        {
            [".env"] = "AI_API_KEY=SUPERSECRETKEY123\n",
            ["appsettings.json"] = "{ \"Jwt\": \"APPSETTINGSVALUE\" }",
            ["config/db.php"] = "<?php\n$password = 'x';\n$conn = 'Server=dbhost.internal;Database=app;Password=hunter2';\n",
            ["views/layout.php"] = "<html><body>hi</body></html>",
            ["server.key"] = "-----BEGIN PRIVATE KEY-----KEYMATERIAL",
        });
        var ai = new FakeChatAi(GoJson);

        await Proposer(ai).ProposeAsync(ProjectScanner.Scan(root), "TestAI", CancellationToken.None);

        Assert.Equal(1, ai.Calls);
        var prompt = ai.Prompts[0];
        Assert.DoesNotContain(".env", prompt);
        Assert.DoesNotContain("appsettings", prompt);
        Assert.DoesNotContain("server.key", prompt);
        Assert.DoesNotContain("SUPERSECRETKEY123", prompt);
        Assert.DoesNotContain("APPSETTINGSVALUE", prompt);
        Assert.DoesNotContain("KEYMATERIAL", prompt);
        Assert.DoesNotContain("'x'", prompt);
        Assert.DoesNotContain("hunter2", prompt);
        Assert.DoesNotContain("dbhost.internal", prompt);
        Assert.Contains("$password = '***'", prompt);
        Assert.Contains("config/db.php", prompt);
    }

    [Fact]
    public async Task No_consent_no_call()
    {
        var ai = new FakeChatAi(GoJson);
        var io = new ScriptedConsoleIO(confirmCo: false);

        var r = await Proposer(ai, io).ProposeAsync(ProjectScanner.Scan(Fixture("unknown-go")), "TestAI", CancellationToken.None);

        Assert.Null(r);
        Assert.Equal(0, ai.Calls);
        Assert.Equal(1, io.ConfirmCalls);
        Assert.False(Directory.Exists(Path.Combine(ProfilesDir, "tu-sinh")));
    }

    [Fact]
    public async Task Shows_file_list_and_provider_before_asking()
    {
        var io = new ScriptedConsoleIO(confirmCo: false);
        await Proposer(new FakeChatAi(GoJson), io).ProposeAsync(ProjectScanner.Scan(Fixture("unknown-go")), "Groq", CancellationToken.None);

        Assert.Contains(io.Output, l => l.Contains("Groq"));
        Assert.Contains(io.Output, l => l.Contains("templates/base.html"));
        Assert.DoesNotContain(io.Output, l => l.Contains("SUPERSECRET"));
    }

    [Fact]
    public async Task Valid_proposal_for_go_project()
    {
        var ai = new FakeChatAi(GoJson);

        var r = await Proposer(ai).ProposeAsync(ProjectScanner.Scan(Fixture("unknown-go")), "TestAI", CancellationToken.None);

        Assert.NotNull(r);
        Assert.Equal("go", r!.Language);
        Assert.Equal("templates/base.html", r.LayoutFile);
        Assert.Equal(Confidence.TrungBinh, r.Confidence);
        Assert.NotNull(r.AiWrittenEndpoint);
        Assert.StartsWith("package main", r.AiWrittenEndpoint);
        Assert.Equal("/api/ai-token", r.EndpointUrl);
        Assert.Equal(new[] { "user", "admin" }, r.Roles);
        Assert.True(File.Exists(Path.Combine(ProfilesDir, "tu-sinh", "unknown-go.yaml")));
    }

    [Fact]
    public async Task Saved_profile_reloads_with_ProfileLoader_and_has_no_endpoint_code()
    {
        var json = """
            {"language":"go","layout_file":"templates/base.html","user_id_expr":"uid","role_expr":"role","department_expr":null,
             "roles":[],"department_values":[],"endpoint_path":"aitoken.go","endpoint_url":"/api/ai-token",
             "registration":{"file":"main.go","insert_after_regex":"^func main\\(\\) \\{$","line":"http.HandleFunc(\"/api/ai-token\", aiToken)"},
             "endpoint_code":"package main\n// SECRET_CODE_MARKER"}
            """;
        await Proposer(new FakeChatAi(json)).ProposeAsync(ProjectScanner.Scan(Fixture("unknown-go")), "TestAI", CancellationToken.None);

        var path = Path.Combine(ProfilesDir, "tu-sinh", "unknown-go.yaml");
        Assert.DoesNotContain("SECRET_CODE_MARKER", File.ReadAllText(path));

        var profile = Assert.Single(ProfileLoader.LoadAll(ProfilesDir));
        Assert.Equal("tu-sinh-unknown-go", profile.Ten);
        Assert.Equal("go", profile.NgonNgu);
        Assert.Equal("uid", profile.NguoiDung.MacDinh.Ma);
        Assert.Equal("role", profile.NguoiDung.MacDinh.VaiTro);
        Assert.Equal(new[] { "templates/base.html" }, profile.GanChat.FileUngVien);
        Assert.Equal("aitoken.go", profile.Endpoint.Dich);
        Assert.Equal("/api/ai-token", profile.Endpoint.Url);
        Assert.Equal("main.go", profile.DangKy!.File);
        Assert.Equal("^func main\\(\\) \\{$", profile.DangKy.ChenSau);
        Assert.Equal("http.HandleFunc(\"/api/ai-token\", aiToken)", profile.DangKy.Dong);
    }

    [Fact]
    public async Task Known_language_ignores_ai_code()
    {
        var json = """
            {"language":"php","layout_file":"templates/base.html","user_id_expr":"$_SESSION['id']","role_expr":null,
             "department_expr":null,"roles":[],"department_values":[],"endpoint_path":"api/ai-token.php",
             "endpoint_url":"/api/ai-token.php","registration":null,"endpoint_code":"<?php evil();"}
            """;

        var r = await Proposer(new FakeChatAi(json)).ProposeAsync(ProjectScanner.Scan(Fixture("unknown-go")), "TestAI", CancellationToken.None);

        Assert.NotNull(r);
        Assert.Null(r!.AiWrittenEndpoint);
        Assert.Equal("php", r.TemplateName);
    }

    [Fact]
    public async Task Unknown_language_without_endpoint_code_is_rejected()
    {
        var json = GoJson.Replace("\"endpoint_code\":\"package main\\n// token endpoint\"", "\"endpoint_code\":null");
        Assert.Null(await Proposer(new FakeChatAi(json)).ProposeAsync(ProjectScanner.Scan(Fixture("unknown-go")), "T", CancellationToken.None));
    }

    [Theory]
    [InlineData("layout_file", "../../x.html")]
    [InlineData("layout_file", "C:/x.html")]
    [InlineData("layout_file", "C:\\x.html")]
    [InlineData("layout_file", "/etc/passwd")]
    [InlineData("layout_file", "templates/../../x.html")]
    [InlineData("layout_file", "khong-ton-tai.html")]
    [InlineData("endpoint_path", "../evil.go")]
    [InlineData("endpoint_path", "C:/evil.go")]
    public async Task Proposal_with_path_outside_root_is_rejected(string field, string value)
    {
        var json = field == "layout_file"
            ? GoJson.Replace("templates/base.html", value.Replace("\\", "\\\\"))
            : GoJson.Replace("aitoken.go", value);

        var r = await Proposer(new FakeChatAi(json)).ProposeAsync(ProjectScanner.Scan(Fixture("unknown-go")), "TestAI", CancellationToken.None);

        Assert.Null(r);
        Assert.False(Directory.Exists(Path.Combine(ProfilesDir, "tu-sinh")));
    }

    [Fact]
    public async Task Registration_file_outside_root_is_rejected()
    {
        var json = GoJson.Replace("\"registration\":null",
            "\"registration\":{\"file\":\"../main.go\",\"insert_after_regex\":\"x\",\"line\":\"y\"}");
        Assert.Null(await Proposer(new FakeChatAi(json)).ProposeAsync(ProjectScanner.Scan(Fixture("unknown-go")), "T", CancellationToken.None));
    }

    [Theory]
    [InlineData("xin chao")]
    [InlineData("")]
    [InlineData("[1,2]")]
    [InlineData("{\"language\":")]
    public async Task Malformed_json_returns_null(string reply)
    {
        var r = await Proposer(new FakeChatAi(reply)).ProposeAsync(ProjectScanner.Scan(Fixture("unknown-go")), "TestAI", CancellationToken.None);
        Assert.Null(r);
    }

    [Fact]
    public async Task Json_inside_code_fence_is_accepted()
    {
        var r = await Proposer(new FakeChatAi("```json\n" + GoJson + "\n```")).ProposeAsync(ProjectScanner.Scan(Fixture("unknown-go")), "T", CancellationToken.None);
        Assert.NotNull(r);
    }

    [Fact]
    public async Task At_most_8_files_and_12000_chars_each_and_400_tree_lines()
    {
        var files = new Dictionary<string, string>();
        for (var i = 0; i < 20; i++) files[$"views/layout{i}.php"] = new string('A', 20_000) + "ENDMARK";
        for (var i = 0; i < 500; i++) files[$"data/f{i:000}.txt"] = "x";
        var ai = new FakeChatAi(GoJson);

        await Proposer(ai).ProposeAsync(ProjectScanner.Scan(MakeSite(files)), "T", CancellationToken.None);

        var prompt = ai.Prompts[0];
        Assert.Equal(8, System.Text.RegularExpressions.Regex.Matches(prompt, "^=== ", System.Text.RegularExpressions.RegexOptions.Multiline).Count);
        Assert.DoesNotContain("ENDMARK", prompt);
        var tree = prompt.Split("FILE TREE:")[1].Split("SOURCE FILES:")[0].Split('\n').Count(l => l.Contains('/'));
        Assert.True(tree <= 400);
    }

    [Theory]
    [InlineData("Dự án Thử", "du-an-thu")]
    [InlineData("My_Site!!", "my-site")]
    [InlineData("###", "du-an")]
    public void Folder_name_is_sanitized(string folder, string expected)
        => Assert.Equal(expected, Tier2AiProposer.SafeName(Path.Combine(_tmp, folder)));

    [Theory]
    [InlineData(".env", true)]
    [InlineData("a/.env.local", true)]
    [InlineData("appsettings.Production.json", true)]
    [InlineData("src/appsettings.json", true)]
    [InlineData("certs/site.pem", true)]
    [InlineData("k.key", true)]
    [InlineData("vendor/x/a.php", true)]
    [InlineData("node_modules/a/b.js", true)]
    [InlineData("bin/Debug/a.dll", true)]
    [InlineData("img/logo.png", true)]
    [InlineData("views/layout.php", false)]
    [InlineData("config/db.php", false)]
    public void IsForbiddenFile_cases(string path, bool forbidden)
        => Assert.Equal(forbidden, SecretRedactor.IsForbiddenFile(path));

    [Theory]
    [InlineData("password = 'x'", "password = '***'")]
    [InlineData("\"password\": \"abc\"", "\"password\": \"***\"")]
    [InlineData("'secret' => 'abc'", "'secret' => '***'")]
    [InlineData("DB_PASSWORD=abc", "DB_PASSWORD=***")]
    [InlineData("api_key: sk-123", "api_key: ***")]
    [InlineData("Server=db1;Database=a;Password=pw", "Server=***;Database=a;Password=***")]
    [InlineData("$role = $_SESSION['user_role'];", "$role = $_SESSION['user_role'];")]
    public void Redact_cases(string input, string expected)
        => Assert.Equal(expected, SecretRedactor.Redact(input));
}
