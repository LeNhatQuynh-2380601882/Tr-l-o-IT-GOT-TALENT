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
            ["controllers/login.php"] = "<?php\n$password = 'x';\n$conn = 'Server=dbhost.internal;Database=app;Password=hunter2';\n",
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
        Assert.Contains("// [tro-ly-ai: dong da an]", prompt);
        Assert.Contains("controllers/login.php", prompt);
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
        // khong bao gio dung code endpoint do AI viet: ngon ngu khac => nguoi dung tu viet theo huong dan
        Assert.Equal(Tier2AiProposer.ManualTemplate, r.TemplateName);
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
        Assert.Null(profile.DangKy); // ngon ngu khac: khong tu dang ky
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
        Assert.Equal("php", r!.TemplateName);
    }

    [Fact]
    public async Task Unknown_language_without_endpoint_code_is_accepted_as_manual()
    {
        var json = GoJson.Replace("\"endpoint_code\":\"package main\\n// token endpoint\"", "\"endpoint_code\":null");
        var r = await Proposer(new FakeChatAi(json)).ProposeAsync(ProjectScanner.Scan(Fixture("unknown-go")), "T", CancellationToken.None);
        Assert.NotNull(r);
        Assert.Equal(Tier2AiProposer.ManualTemplate, r!.TemplateName);
    }

    [Fact]
    public async Task Prompt_never_asks_ai_to_write_endpoint_code()
    {
        var ai = new FakeChatAi(GoJson);
        await Proposer(ai).ProposeAsync(ProjectScanner.Scan(Fixture("unknown-go")), "T", CancellationToken.None);
        Assert.DoesNotContain("endpoint_code", Assert.Single(ai.Prompts));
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

    private const string Marker = "// [tro-ly-ai: dong da an]";

    [Theory]
    [InlineData("password = 'x'")]
    [InlineData("\"password\": \"abc\"")]
    [InlineData("'secret' => 'abc'")]
    [InlineData("DB_PASSWORD=abc")]
    [InlineData("api_key: sk-123")]
    [InlineData("Server=db1;Database=a;Password=pw")]
    public void Redact_masks_whole_line(string input)
        => Assert.Equal(Marker, SecretRedactor.Redact(input));

    [Fact]
    public void Redact_keeps_normal_lines_and_line_count()
    {
        var input = "$role = $_SESSION['user_role'];\n$p = 'hunter2'; // password\n</body>\n";
        var output = SecretRedactor.Redact(input);
        Assert.Equal("$role = $_SESSION['user_role'];\n" + Marker + "\n</body>\n", output);
        Assert.Equal(input.Count(c => c == '\n'), output.Count(c => c == '\n'));
    }

    [Theory]
    [InlineData("define('DB_PASS','hunter2');", "hunter2")]
    [InlineData("define('DB_PASSWORD', 'hunter2');", "hunter2")]
    [InlineData("$pass = \"hunter2\";", "hunter2")]
    [InlineData("$db_pass = \"hunter2\";", "hunter2")]
    [InlineData("$cfg[\"db\"][\"pass\"] = \"hunter2\";", "hunter2")]
    [InlineData("$c = new PDO(\"mysql:host=dbhost;dbname=app\", \"root\", \"hunter2\");", "hunter2")]
    [InlineData("$c = mysqli_connect(\"dbhost\",\"root\",\"hunter2\",\"app\");", "hunter2")]
    [InlineData("$u = 'mongodb://admin:hunter2@dbhost';", "hunter2")]
    [InlineData("u = 'postgres://u:hunter2@dbhost/db'", "hunter2")]
    [InlineData("DATABASE_URL=postgres://u:hunter2@dbhost/db", "hunter2")]
    [InlineData("AWS_ACCESS_KEY_ID = \"AKIAIOSFODNN7EXAMPLE\"", "AKIAIOSFODNN7EXAMPLE")]
    [InlineData("x = \"AKIAIOSFODNN7EXAMPLE\"", "AKIAIOSFODNN7EXAMPLE")]
    [InlineData("const t = jwt.sign(p, \"literal-xyz\");", "literal-xyz")]
    [InlineData("'password' => env('DB_PASSWORD', 'hunter2'),", "hunter2")]
    [InlineData("password = \"a\\\"hunter2\"", "hunter2")]
    [InlineData("$conn = new mysqli(\"localhost\",\"root\",\"hunter2\",\"app\");", "hunter2")]
    [InlineData("mysql_connect(\"h\",\"root\",\"hunter2\");", "hunter2")]
    [InlineData("$c = oci_connect(\"scott\",\"hunter2\",\"//h/db\");", "hunter2")]
    [InlineData("$c = new PDO(\n  \"mysql:host=h\",\n  \"root\",\n  \"hunter2\"\n);\n$x = 1;", "hunter2")]
    [InlineData("$c = new mysqli(\n  'h',\n  'root',\n  'hunter2',\n  'app');", "hunter2")]
    [InlineData("$c = pg_connect(\n 'a',\n 'hunter2'\n);", "hunter2")]
    [InlineData("define('DB_PW','hunter2');", "hunter2")]
    [InlineData("$cfg[\"pw\"] = \"hunter2\";", "hunter2")]
    [InlineData("$a = 'sk_live_hunter2abcdefgh';", "hunter2")]
    [InlineData("$a = 'sk_test_hunter2abcdefgh';", "hunter2")]
    [InlineData("$a = 'ghp_hunter2abcdefghijkl';", "hunter2")]
    [InlineData("$a = 'github_pat_hunter2abc';", "hunter2")]
    [InlineData("$a = 'xoxb-hunter2-abc';", "hunter2")]
    [InlineData("$a = 'AIzaSyhunter2abcdefghijklmnop';", "hunter2")]
    [InlineData("cs = \"Data Source=h;User ID=sa;Initial Catalog=x;Hunter2\"", "Hunter2")]
    [InlineData("x = 'User Id=sa;hunter2'", "hunter2")]
    [InlineData("$db = new \\PDO(\n $dsn, 'u',\n 'hunter2');", "hunter2")]
    [InlineData("$db = new \\mysqli(\n 'h', 'u',\n 'hunter2');", "hunter2")]
    [InlineData("$db = new PDO\n(\n $dsn, 'u',\n 'hunter2');", "hunter2")]
    [InlineData("$db = new \\PDO\n(\n 'hunter2');", "hunter2")]
    [InlineData("$db = Db::connect(\n 'h',\n 'hunter2');", "hunter2")]
    [InlineData("c = pymysql.connect(host='h', user='u', x='hunter2')", "hunter2")]
    [InlineData("c = psycopg2.connect(\n  'h',\n  'hunter2')", "hunter2")]
    [InlineData("cs = \"Data Source = h;User ID = sa;Hunter2\"", "Hunter2")]
    [InlineData("cs = 'User Id = sa;hunter2'", "hunter2")]
    [InlineData("-----BEGIN RSA PRIVATE KEY-----\nMIIEBODYhunter2\nmore\n-----END RSA PRIVATE KEY-----", "hunter2")]
    public void Redact_never_leaks_secret(string input, string secret)
    {
        var output = SecretRedactor.Redact(input);
        Assert.DoesNotContain(secret, output);
        Assert.DoesNotContain("MIIEBODY", output);
        Assert.Equal(input.Count(c => c == '\n'), output.Count(c => c == '\n'));
    }

    [Theory]
    [InlineData("id_rsa")]
    [InlineData("home/id_rsa.pub")]
    [InlineData("deploy/id_ed25519")]
    [InlineData(".npmrc")]
    [InlineData("a/user.npmrc")]
    [InlineData(".htpasswd")]
    [InlineData(".git-credentials")]
    [InlineData("credentials.json")]
    [InlineData("secrets.yml")]
    [InlineData("config/secrets.yaml")]
    [InlineData("web.config")]
    [InlineData("prod.env")]
    [InlineData("certs/a.pfx")]
    [InlineData("certs/a.p12")]
    public void IsForbiddenFile_extra_names(string path) => Assert.True(SecretRedactor.IsForbiddenFile(path));

    [Fact]
    public async Task Redaction_happens_before_truncation()
    {
        var text = new string('a', 11_997) + "$pass = 'hunter2';\n";
        var root = MakeSite(new() { ["views/layout.php"] = text });
        var ai = new FakeChatAi(GoJson);
        await Proposer(ai).ProposeAsync(ProjectScanner.Scan(root), "T", CancellationToken.None);
        Assert.Contains("// [tro-ly-ai", ai.Prompts[0]);
        Assert.DoesNotContain("$pa", ai.Prompts[0]);
    }

    [Theory]
    [InlineData("a/.netrc")]
    [InlineData(".pgpass")]
    [InlineData("wp-config.php")]
    public void IsForbiddenFile_more_names(string path) => Assert.True(SecretRedactor.IsForbiddenFile(path));

    [Theory]
    [InlineData("api/com0.go")]
    [InlineData("api/LPT0.go")]
    [InlineData("api/CONIN$.go")]
    [InlineData("api/conout$.go")]
    public async Task Endpoint_path_more_reserved_names_rejected(string path)
    {
        var json = GoJson.Replace("aitoken.go", path);
        Assert.Null(await Proposer(new FakeChatAi(json)).ProposeAsync(ProjectScanner.Scan(Fixture("unknown-go")), "T", CancellationToken.None));
    }

    [Theory]
    [InlineData("python", "current_user.__init__.__globals__")]
    [InlineData("python", "request.user.__class__")]
    [InlineData("php", "$_ENV['x']")]
    [InlineData("php", "$_SERVER")]
    [InlineData("php", "$GLOBALS")]
    [InlineData("php", "$_GET")]
    [InlineData("php", "$_POST")]
    [InlineData("php", "$_COOKIE")]
    [InlineData("php", "$_REQUEST")]
    [InlineData("php", "$_FILES")]
    [InlineData("php", "$__x")]
    [InlineData("csharp", "User.__x")]
    [InlineData("node", "req.session.__proto__")]
    public async Task Dunder_and_php_superglobals_rejected(string language, string expr)
    {
        var r = await Proposer(new FakeChatAi(KnownJson(language, user: expr))).ProposeAsync(ProjectScanner.Scan(Fixture("unknown-go")), "T", CancellationToken.None);
        Assert.NotNull(r);
        Assert.Null(r!.UserIdExpr);
    }

    [Fact]
    public async Task Unknown_language_registration_is_dropped_with_note()
    {
        var json = GoJson.Replace("\"registration\":null", "\"registration\":" + Reg("http.HandleFunc(\"/x\", f)"));
        var r = await Proposer(new FakeChatAi(json)).ProposeAsync(ProjectScanner.Scan(Fixture("unknown-go")), "T", CancellationToken.None);
        Assert.NotNull(r);
        Assert.Null(r!.Registration);
        Assert.Contains(r.Notes, n => n.Contains("Ngon ngu khac: tu dang ky endpoint theo huong dan"));
    }

    [Fact]
    public async Task Known_language_registration_is_saved_in_profile()
    {
        var r = await Proposer(new FakeChatAi(KnownJson("php", reg: Reg("require_once 'api/ai-token.php';")))).ProposeAsync(ProjectScanner.Scan(Fixture("unknown-go")), "T", CancellationToken.None);
        Assert.NotNull(r!.Registration);
        var profile = Assert.Single(ProfileLoader.LoadAll(ProfilesDir));
        Assert.Equal("require_once 'api/ai-token.php';", profile.DangKy!.Dong);
    }

    [Fact]
    public async Task Config_like_files_are_not_sent_but_listed_in_tree()
    {
        var root = MakeSite(new()
        {
            ["config/db.php"] = "<?php CONFIGBODYMARK",
            ["lib/database.php"] = "DATABASEBODYMARK",
            ["app/settings.py"] = "SETTINGSBODYMARK",
            ["lib/Connection.php"] = "CONNBODYMARK",
            ["views/layout.php"] = "<html><body>LAYOUTMARK</body></html>",
        });
        var ai = new FakeChatAi(GoJson);
        var io = new ScriptedConsoleIO();

        await Proposer(ai, io).ProposeAsync(ProjectScanner.Scan(root), "T", CancellationToken.None);

        var prompt = ai.Prompts[0];
        Assert.Contains("LAYOUTMARK", prompt);
        foreach (var m in new[] { "CONFIGBODYMARK", "DATABASEBODYMARK", "SETTINGSBODYMARK", "CONNBODYMARK" })
            Assert.DoesNotContain(m, prompt);
        Assert.Contains("config/db.php", prompt); // ten van nam trong cay
        Assert.DoesNotContain(io.Output, l => l.Contains("- config/db.php"));
    }

    [Fact]
    public async Task Consent_prompt_tells_lines_are_masked()
    {
        var io = new ScriptedConsoleIO(confirmCo: false);
        await Proposer(new FakeChatAi(GoJson), io).ProposeAsync(ProjectScanner.Scan(Fixture("unknown-go")), "T", CancellationToken.None);
        Assert.Contains(io.Output.Concat(io.Questions), l => l.Contains("Cac dong chua mat khau/khoa/chuoi ket noi se duoc an truoc khi gui."));
    }

    // ---- endpoint_path ----
    [Theory]
    [InlineData("php", "main.go")]            // da ton tai
    [InlineData("php", "MAIN.GO")]            // da ton tai (khac hoa thuong)
    [InlineData("go", "main.go")]
    [InlineData("go", ".git/hooks/post-checkout.go")]
    [InlineData("go", ".htaccess")]
    [InlineData("go", ".env")]
    [InlineData("go", "appsettings.json")]
    [InlineData("go", "node_modules/x/a.go")]
    [InlineData("go", ".tro-ly-ai-backup/a.go")]
    [InlineData("go", "web.config")]
    [InlineData("go", "api/CON.go")]
    [InlineData("go", "api/nul.txt")]
    [InlineData("go", "com1.go")]
    [InlineData("go", "api/lpt9")]
    [InlineData("go", "api/x.go.")]
    [InlineData("go", "api/noext")]
    [InlineData("php", "api/ai-token.js")]
    [InlineData("csharp", "api/ai-token.php")]
    [InlineData("python", "api/t.php")]
    [InlineData("node", "api/t.py")]
    public async Task Endpoint_path_dangerous_or_wrong_extension_is_rejected(string language, string path)
    {
        var json = GoJson.Replace("\"language\":\"go\"", $"\"language\":\"{language}\"").Replace("aitoken.go", path);
        var r = await Proposer(new FakeChatAi(json)).ProposeAsync(ProjectScanner.Scan(Fixture("unknown-go")), "T", CancellationToken.None);
        Assert.Null(r);
    }

    [Theory]
    [InlineData("php", "api/ai-token.php")]
    [InlineData("csharp", "Controllers/AiTokenController.cs")]
    [InlineData("node", "routes/ai-token.js")]
    [InlineData("node", "routes/ai-token.mjs")]
    [InlineData("python", "ai_token.py")]
    [InlineData("go", "aitoken.go")]
    public async Task Endpoint_path_valid_cases_accepted(string language, string path)
    {
        var json = GoJson.Replace("\"language\":\"go\"", $"\"language\":\"{language}\"").Replace("aitoken.go", path);
        var r = await Proposer(new FakeChatAi(json)).ProposeAsync(ProjectScanner.Scan(Fixture("unknown-go")), "T", CancellationToken.None);
        Assert.NotNull(r);
    }

    // ---- layout/registration file khong duoc la file cam ----
    [Theory]
    [InlineData(".env")]
    [InlineData("appsettings.json")]
    [InlineData("config/secrets.yml")]
    public async Task Layout_file_that_is_forbidden_is_rejected(string forbidden)
    {
        var root = MakeSite(new() { [forbidden] = "x", ["views/layout.php"] = "<body></body>" });
        var json = GoJson.Replace("templates/base.html", forbidden);
        Assert.Null(await Proposer(new FakeChatAi(json)).ProposeAsync(ProjectScanner.Scan(root), "T", CancellationToken.None));
    }

    [Fact]
    public async Task Registration_file_that_is_forbidden_is_rejected()
    {
        var root = MakeSite(new() { [".env"] = "x", ["templates/base.html"] = "<body></body>" });
        var json = GoJson.Replace("\"registration\":null", "\"registration\":{\"file\":\".env\",\"insert_after_regex\":\"x\",\"line\":\"y\"}");
        Assert.Null(await Proposer(new FakeChatAi(json)).ProposeAsync(ProjectScanner.Scan(root), "T", CancellationToken.None));
    }

    // ---- bieu thuc ----
    private static string KnownJson(string language, string? user = null, string? role = null, string? reg = null)
    {
        static string J(string? v) => v is null ? "null" : System.Text.Json.JsonSerializer.Serialize(v);
        var ext = language switch { "php" => "php", "csharp" => "cs", "node" => "js", _ => "py" };
        return "{\"language\":\"" + language + "\",\"layout_file\":\"templates/base.html\",\"user_id_expr\":" + J(user)
            + ",\"role_expr\":" + J(role) + ",\"department_expr\":null,\"roles\":[],\"department_values\":[],"
            + "\"endpoint_path\":\"api/ai-token." + ext + "\",\"endpoint_url\":\"/api/ai-token\",\"registration\":" + (reg ?? "null") + ",\"endpoint_code\":null}";
    }

    [Theory]
    [InlineData("php", "$_SESSION['id']; system($_GET['c'])")]
    [InlineData("php", "$_SESSION['id'] . `ls`")]
    [InlineData("php", "system($_GET['c'])")]
    [InlineData("php", "$_SESSION['id']\nsystem('x')")]
    [InlineData("csharp", "User.Identity.Name; Process.Start(\"x\")")]
    [InlineData("csharp", "Environment.Exit(1)")]
    [InlineData("python", "__import__('os').system('x')")]
    [InlineData("python", "session['id']; x")]
    [InlineData("node", "require('child_process').exec('x')")]
    [InlineData("node", "req.session.id; x")]
    public async Task Unsafe_expression_for_known_language_becomes_null(string language, string expr)
    {
        var r = await Proposer(new FakeChatAi(KnownJson(language, user: expr, role: expr))).ProposeAsync(ProjectScanner.Scan(Fixture("unknown-go")), "T", CancellationToken.None);
        Assert.NotNull(r);
        Assert.Null(r!.UserIdExpr);
        Assert.Null(r.RoleExpr);
        Assert.Contains(r.Notes, n => n.Contains("user_id_expr") || n.Contains("bieu thuc"));
    }

    [Theory]
    [InlineData("php", "$_SESSION['user_id']")]
    [InlineData("php", "$_SESSION[\"id\"][\"x\"]")]
    [InlineData("php", "$user->id")]
    [InlineData("csharp", "User.Identity.Name")]
    [InlineData("csharp", "HttpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)")]
    [InlineData("python", "session['user_id']")]
    [InlineData("python", "current_user.id")]
    [InlineData("python", "request.user.username")]
    [InlineData("node", "req.session.userId")]
    [InlineData("node", "req.user.id")]
    public async Task Safe_expression_for_known_language_is_kept(string language, string expr)
    {
        var r = await Proposer(new FakeChatAi(KnownJson(language, user: expr))).ProposeAsync(ProjectScanner.Scan(Fixture("unknown-go")), "T", CancellationToken.None);
        Assert.NotNull(r);
        Assert.Equal(expr, r!.UserIdExpr);
    }

    [Fact]
    public async Task Unknown_language_expression_with_semicolon_backtick_newline_becomes_null()
    {
        foreach (var bad in new[] { "a; b", "a`b`", "a\nb" })
        {
            var json = GoJson.Replace("r.Context().Value(\\\"uid\\\")", System.Text.Json.JsonSerializer.Serialize(bad)[1..^1]);
            var r = await Proposer(new FakeChatAi(json)).ProposeAsync(ProjectScanner.Scan(Fixture("unknown-go")), "T", CancellationToken.None);
            Assert.NotNull(r);
            Assert.Null(r!.UserIdExpr);
        }
    }

    // ---- registration.line ----
    private static string Reg(string line)
        => "{\"file\":\"main.go\",\"insert_after_regex\":\"^func main\",\"line\":" + System.Text.Json.JsonSerializer.Serialize(line) + "}";

    [Theory]
    [InlineData("php", "system($_GET['c']);")]
    [InlineData("php", "require 'other.php'; system('x');")]
    [InlineData("node", "require('child_process').exec('x')")]
    [InlineData("node", "app.use(evil())")]
    [InlineData("python", "__import__('os').system('x')")]
    [InlineData("python", "os.system('x')")]
    [InlineData("python", "path('a', __import__('os').system('x'))")]
    public async Task Unsafe_registration_line_for_known_language_is_dropped(string language, string line)
    {
        var r = await Proposer(new FakeChatAi(KnownJson(language, reg: Reg(line)))).ProposeAsync(ProjectScanner.Scan(Fixture("unknown-go")), "T", CancellationToken.None);
        Assert.NotNull(r);
        Assert.Null(r!.Registration);
    }

    [Theory]
    [InlineData("php", "require __DIR__ . '/api/ai-token.php';", false)] // noi chuoi: khong theo hinh dang don gian
    [InlineData("php", "require_once 'api/ai-token.php';", true)]
    [InlineData("node", "app.use(require('./routes/ai-token'));", true)]
    [InlineData("node", "app.use('/api/ai-token', require('./routes/ai-token'));", true)]
    [InlineData("python", "from ai_token import ai_token", true)]
    [InlineData("python", "path('api/ai-token', ai_token),", true)]
    [InlineData("python", "app.register_blueprint(ai_bp)", true)]
    public async Task Simple_registration_line_for_known_language_is_kept(string language, string line, bool kept)
    {
        var r = await Proposer(new FakeChatAi(KnownJson(language, reg: Reg(line)))).ProposeAsync(ProjectScanner.Scan(Fixture("unknown-go")), "T", CancellationToken.None);
        Assert.NotNull(r);
        Assert.Equal(kept, r!.Registration is not null);
    }

    [Fact]
    public async Task Csharp_registration_is_always_null()
    {
        var r = await Proposer(new FakeChatAi(KnownJson("csharp", reg: Reg("services.AddX();")))).ProposeAsync(ProjectScanner.Scan(Fixture("unknown-go")), "T", CancellationToken.None);
        Assert.NotNull(r);
        Assert.Null(r!.Registration);
    }
}
