using InitTool;
using InitTool.Env;

namespace InitTool.Tests;

public class CliTests : IDisposable
{
    private const string MainKey = "main-signing-key-0123456789-abcdefghijklmnop";
    private const string CoreUrl = "http://localhost:5080";
    private const string Origin = "http://localhost:8081";

    private readonly string _tmp = Directory.CreateTempSubdirectory("cli").FullName;
    private readonly string _site;
    private readonly string _aiRepo;
    private readonly List<(string Cwd, string[] Argv)> _docker = new();
    private int _dockerExit;
    private Exception? _dockerThrows;
    private readonly List<string> _departmentPosts = new();
    private System.Net.HttpStatusCode _departmentStatus = System.Net.HttpStatusCode.OK;

    public CliTests()
    {
        // ten thu muc chinh la ma website (SafeName) nen dat dung ten
        _site = Path.Combine(_tmp, "is014-helpdesk");
        CopyDir(Path.Combine(AppContext.BaseDirectory, "fixtures", "php-session"), _site);
        _aiRepo = Path.Combine(_tmp, "ai-repo");
        Directory.CreateDirectory(_aiRepo);
        File.WriteAllText(Path.Combine(_aiRepo, "docker-compose.yml"), "services: {}\n");
        WriteEnv("JWT_SIGNING_KEY=" + MainKey + "\r\n# chu thich\r\nALLOWED_ORIGINS=http://localhost:5090\r\nJWT_SITE_KEYS=\r\n");
    }

    public void Dispose()
    {
        foreach (var f in Directory.EnumerateFiles(_tmp, "*", SearchOption.AllDirectories))
            File.SetAttributes(f, FileAttributes.Normal); // .git co file chi doc
        Directory.Delete(_tmp, true);
    }

    private string EnvPath => Path.Combine(_aiRepo, ".env");
    private void WriteEnv(string content) => File.WriteAllText(EnvPath, content);
    private string ReadEnv() => File.ReadAllText(EnvPath);

    private static void CopyDir(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)));
        foreach (var d in Directory.GetDirectories(from)) CopyDir(d, Path.Combine(to, Path.GetFileName(d)));
    }

    private void GitInit()
    {
        Git("init", "-q");
        Git("add", "-A");
        Git("-c", "user.name=t", "-c", "user.email=t@t", "commit", "-q", "-m", "init");
    }

    private string Git(params string[] args) => SystemProcess.Run(_site, new[] { "git" }.Concat(args).ToArray()).Output;

    /// <summary>git chay that (de status that), docker chi ghi lai lenh, khong goi docker that.</summary>
    private (int, string) Runner(string cwd, IReadOnlyList<string> argv)
    {
        if (argv[0] == "git") return SystemProcess.Run(cwd, argv);
        _docker.Add((cwd, argv.ToArray()));
        if (_dockerThrows is not null) throw _dockerThrows;
        return (_dockerExit, _dockerExit == 0 ? "" : "docker: loi gia lap");
    }

    private HttpClient Http() => new(new CoreHandler(this));

    private sealed class CoreHandler(CliTests t) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            if (r.Method == HttpMethod.Post)
            {
                t._departmentPosts.Add(r.Content is null ? "" : await r.Content.ReadAsStringAsync(ct));
                return new HttpResponseMessage(t._departmentStatus) { Content = new StringContent("{\"error\":\"Phong ban da co.\"}") };
            }
            return new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent("{}") };
        }
    }

    private Task<int> Run(ScriptedConsoleIO io, params string[] args)
        => Program.RunAsync(args, io, Http, Runner, PlanTestData.ProfilesDir);

    private string[] Cai(params string[] extra)
        => new[] { "cai", _site, "--ai-repo", _aiRepo, "--core-url", CoreUrl }.Concat(extra).ToArray();

    /// <summary>Kich ban tang 3 cho php-session: user->guest, it->staff, admin->guest; phong ban cua 'it'.</summary>
    private static ScriptedConsoleIO Script(bool co = true)
        => new ScriptedConsoleIO(co).Pick(0, 1, 0).Answer("ky-thuat", "Ky thuat", Origin);

    private string SiteKeyInEnv()
    {
        var item = EnvFile.Load(EnvPath).Get("JWT_SITE_KEYS")!.Split(',').Single(x => x.StartsWith("is014-helpdesk:"));
        return item["is014-helpdesk:".Length..];
    }

    [RuntimeFact("git")]
    public async Task Cli_cai_without_co_writes_nothing()
    {
        GitInit();
        var envBefore = ReadEnv();
        var io = Script(co: false);

        var code = await Run(io, Cai());

        Assert.Equal(2, code);
        Assert.Equal("", Git("status", "--porcelain").Trim());
        Assert.Equal(envBefore, ReadEnv());
        Assert.Empty(_docker);
        Assert.Empty(_departmentPosts);
    }

    [RuntimeFact("git")]
    public async Task Cli_cai_full_flow_updates_env_and_calls_compose()
    {
        GitInit();
        var io = Script();

        var code = await Run(io, Cai());

        Assert.Equal(0, code);
        var env = EnvFile.Load(EnvPath);
        Assert.Contains(Origin, env.Get("ALLOWED_ORIGINS")!.Split(','));
        Assert.Contains("http://localhost:5090", env.Get("ALLOWED_ORIGINS")!.Split(','));
        Assert.Contains("is014-helpdesk:", env.Get("JWT_SITE_KEYS"));
        Assert.True(SiteKeyInEnv().Length >= 32);
        Assert.Contains("# chu thich", ReadEnv()); // dong khac giu nguyen
        Assert.Contains("\r\n", ReadEnv());

        var call = Assert.Single(_docker);
        Assert.Equal(new[] { "docker", "compose", "up", "-d", "core-api" }, call.Argv);
        Assert.Equal(Path.GetFullPath(_aiRepo), Path.GetFullPath(call.Cwd));

        Assert.Single(_departmentPosts);
        Assert.Contains("ky-thuat", _departmentPosts[0]);
        Assert.NotEmpty(Directory.GetDirectories(Path.Combine(_site, ".tro-ly-ai-backup")));

        // link admin in dung mot lan, kem canh bao; khoa khong bao gio duoc in
        Assert.Single(io.Output, l => l.Contains("#token="));
        Assert.Contains(io.Output, l => l.Contains("Link nay co quyen admin trong 8 gio, dung chia se."));
        var all = string.Join("\n", io.Output.Concat(io.Warnings).Concat(io.Questions));
        Assert.DoesNotContain(MainKey, all);
        Assert.DoesNotContain(SiteKeyInEnv(), all);
    }

    [RuntimeFact("git")]
    public async Task Cli_cai_dirty_repo_declined_exits_2_and_writes_nothing()
    {
        GitInit();
        File.AppendAllText(Path.Combine(_site, "index.php"), "\n<!-- dang sua do -->\n");
        var before = Git("status", "--porcelain");
        var io = Script(co: false);

        var code = await Run(io, Cai());

        Assert.Equal(2, code);
        Assert.Contains(io.Output, l => l.Contains("index.php") || l.Contains("sua do"));
        Assert.Equal(before, Git("status", "--porcelain"));
        Assert.Empty(_docker);
    }

    [Fact]
    public async Task Cli_cai_refuses_when_already_installed_and_suggests_go()
    {
        var backup = Path.Combine(_site, ".tro-ly-ai-backup", "20260101-000000");
        Directory.CreateDirectory(backup);
        File.WriteAllText(Path.Combine(backup, "manifest.json"), "{}");
        var io = Script();

        var code = await Run(io, Cai());

        Assert.Equal(2, code);
        Assert.Contains(io.Output, l => l.Contains("go-cai-dat.bat"));
        Assert.Empty(_docker);
    }

    [Theory]
    [InlineData("")]
    [InlineData("JWT_SIGNING_KEY=ngan\r\n")]
    public async Task Cli_cai_missing_or_short_main_key_exits_1_before_touching_site(string env)
    {
        WriteEnv(env);
        var io = Script();

        var code = await Run(io, Cai());

        Assert.Equal(1, code);
        Assert.Contains(io.Warnings, w => w.Contains("JWT_SIGNING_KEY"));
        Assert.False(Directory.Exists(Path.Combine(_site, ".tro-ly-ai-backup")));
        Assert.Empty(_docker);
    }

    [Fact]
    public async Task Cli_ai_repo_without_compose_file_exits_2()
    {
        File.Delete(Path.Combine(_aiRepo, "docker-compose.yml"));

        var code = await Run(Script(), Cai());

        Assert.Equal(2, code);
    }

    [Fact]
    public async Task Cli_cai_planner_error_exits_1_without_stack_trace_or_env_change()
    {
        // file endpoint da ton tai -> ChangePlanner nem InvalidOperationException
        PlanTestData.Write(_site, "api/ai-token.php", "<?php // da co");
        var envBefore = ReadEnv();
        var io = Script();

        var code = await Run(io, Cai());

        Assert.Equal(1, code);
        Assert.Equal(envBefore, ReadEnv());
        Assert.Empty(_docker);
        Assert.DoesNotContain(io.Output.Concat(io.Warnings), l => l.Contains(" at InitTool.") || l.Contains("Exception"));
        Assert.Contains(io.Warnings, w => w.Contains("api/ai-token.php"));
    }

    [Fact]
    public async Task Cli_cai_docker_failure_after_apply_reports_installed_files_and_exits_1()
    {
        _dockerExit = 1;
        var io = Script();

        var code = await Run(io, Cai());

        Assert.Equal(1, code);
        // website da duoc cai, env da cap nhat -> phai noi ro va chi cach go
        Assert.True(Directory.Exists(Path.Combine(_site, ".tro-ly-ai-backup")));
        Assert.Contains(io.Warnings, w => w.Contains("go-cai-dat.bat"));
        Assert.Contains(io.Output.Concat(io.Warnings), l => l.Contains("api/ai-token.php"));
        Assert.Empty(_departmentPosts);
        Assert.DoesNotContain(MainKey, string.Join("\n", io.Output.Concat(io.Warnings)));
    }

    [RuntimeFact("git")]
    public async Task Cli_go_undoes_install_and_restarts_core()
    {
        GitInit();
        Assert.Equal(0, await Run(Script(), Cai()));
        _docker.Clear();
        var io = new ScriptedConsoleIO(true);

        var code = await Run(io, "go", _site, "--ai-repo", _aiRepo);

        Assert.Equal(0, code);
        Assert.False(File.Exists(Path.Combine(_site, "api", "ai-token.php")));
        var env = EnvFile.Load(EnvPath);
        Assert.DoesNotContain(Origin, env.Get("ALLOWED_ORIGINS")!);
        Assert.DoesNotContain("is014-helpdesk:", env.Get("JWT_SITE_KEYS")!);
        var call = Assert.Single(_docker);
        Assert.Equal(new[] { "docker", "compose", "up", "-d", "core-api" }, call.Argv);
    }

    [RuntimeFact("git")]
    public async Task Cli_cai_warns_when_department_already_exists_before_summary()
    {
        GitInit();
        _departmentStatus = System.Net.HttpStatusCode.Conflict; // phong ky-thuat da co (vd cua web demo)
        var io = Script();

        Assert.Equal(0, await Run(io, Cai()));

        var warn = io.Warnings.FindIndex(l => l.Contains("ky-thuat") && l.Contains("tai lieu noi bo"));
        Assert.True(warn >= 0, string.Join("\n", io.Warnings));
        Assert.True(warn >= 0 && io.Output.IndexOf(io.Warnings[warn]) < io.Output.FindIndex(l => l.StartsWith("HOAN TAT")));
    }

    [RuntimeFact("git")]
    public async Task Cli_cai_new_department_prints_no_sharing_warning()
    {
        GitInit();
        var io = Script();

        Assert.Equal(0, await Run(io, Cai()));

        Assert.DoesNotContain(io.Warnings, l => l.Contains("tai lieu noi bo"));
    }

    [RuntimeFact("git")]
    public async Task Cli_cai_go_project_with_other_language_writes_no_endpoint_code()
    {
        // website Go, khong co AI: chon "Khac (tu viet endpoint)" => chi chen widget + file khoa + huong dan JWT
        Directory.Delete(_site, true);
        CopyDir(Path.Combine(AppContext.BaseDirectory, "fixtures", "unknown-go"), _site);
        GitInit();
        var io = new ScriptedConsoleIO(true).Pick(4, 0, 1)
            .Answer("templates/base.html", "", "user, nv", "ky-thuat", "Ky thuat", Origin);

        Assert.Equal(0, await Run(io, Cai()));

        var status = Git("status", "--porcelain", "--untracked-files=all");
        Assert.Contains("templates/base.html", status);
        Assert.True(File.Exists(Path.Combine(_site, ".env.tro-ly-ai"))); // file khoa (da gitignore)
        Assert.Equal(new[] { "M templates/base.html", "?? .gitignore" }, status.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        Assert.False(Directory.Exists(Path.Combine(_site, "routes")));
        Assert.Contains(io.Output, l => l.Contains("HS256") && l.Contains("Cache-Control: no-store"));
        Assert.DoesNotContain(io.Warnings, l => l.Contains("CODE DO AI"));
    }

    [RuntimeFact("git")]
    public async Task Cli_cai_uses_jwt_issuer_and_audience_from_env()
    {
        WriteEnv("JWT_SIGNING_KEY=" + MainKey + "\r\nJWT_ISSUER=\"iss-rieng\"\r\nJWT_AUDIENCE=aud-rieng\r\nALLOWED_ORIGINS=\r\nJWT_SITE_KEYS=\r\n");
        GitInit();

        Assert.Equal(0, await Run(Script(), Cai()));

        var ep = File.ReadAllText(Path.Combine(_site, "api", "ai-token.php"));
        Assert.Contains("'iss-rieng'", ep);
        Assert.Contains("'aud-rieng'", ep);
        Assert.DoesNotContain("web-chu", ep);
    }

    [RuntimeFact("git")]
    public async Task Cli_go_keeps_origin_that_was_allowed_before_install()
    {
        WriteEnv("JWT_SIGNING_KEY=" + MainKey + "\r\nALLOWED_ORIGINS=http://localhost:5090," + Origin + "\r\nJWT_SITE_KEYS=\r\n");
        GitInit();
        Assert.Equal(0, await Run(Script(), Cai()));

        Assert.Equal(0, await Run(new ScriptedConsoleIO(true), "go", _site, "--ai-repo", _aiRepo));

        var env = EnvFile.Load(EnvPath);
        Assert.Equal("http://localhost:5090," + Origin, env.Get("ALLOWED_ORIGINS"));
        Assert.DoesNotContain("is014-helpdesk:", env.Get("JWT_SITE_KEYS")!);
    }

    [Fact]
    public async Task Cli_go_with_nothing_installed_exits_2()
    {
        var code = await Run(new ScriptedConsoleIO(true), "go", _site, "--ai-repo", _aiRepo);

        Assert.Equal(2, code);
        Assert.Empty(_docker);
    }

    [Fact]
    public async Task Cli_link_admin_prints_link_once_with_warning()
    {
        var io = new ScriptedConsoleIO();

        var code = await Run(io, "link-admin", "--ai-repo", _aiRepo, "--hours", "2", "--core-url", CoreUrl);

        Assert.Equal(0, code);
        var link = Assert.Single(io.Output, l => l.Contains("#token="));
        Assert.Contains(CoreUrl + "/ai-admin/index.html#token=", link);
        Assert.Contains(io.Output, l => l.Contains("Link nay co quyen admin trong 2 gio, dung chia se."));
        Assert.DoesNotContain(MainKey, string.Join("\n", io.Output));
    }

    [Theory]
    [InlineData("khong-co-lenh")]
    [InlineData("")]
    public async Task Cli_unknown_command_exits_2(string cmd)
    {
        var code = await Run(new ScriptedConsoleIO(), cmd.Length == 0 ? Array.Empty<string>() : new[] { cmd });

        Assert.Equal(2, code);
    }

    private const string OtherKey = "AbCdEfGhIjKlMnOpQrStUvWxYz0123456789abcdefghijkl"; // 48 ky tu cua website khac

    [RuntimeFact("git")]
    public async Task Cli_cai_refuses_when_site_id_already_registered_by_another_site()
    {
        WriteEnv("JWT_SIGNING_KEY=" + MainKey + "\r\nALLOWED_ORIGINS=http://localhost:5090\r\nJWT_SITE_KEYS=is014-helpdesk:" + OtherKey + "\r\n");
        GitInit();
        var envBefore = ReadEnv();
        var io = Script();

        var code = await Run(io, Cai());

        Assert.Equal(2, code);
        Assert.Equal(envBefore, ReadEnv());
        Assert.Equal("", Git("status", "--porcelain").Trim());
        Assert.Empty(_docker);
        Assert.Contains(io.Warnings, w => w.Contains("is014-helpdesk") && w.Contains("go-cai-dat.bat") && w.Contains("--site-id"));
        Assert.DoesNotContain(OtherKey, string.Join("\n", io.Output.Concat(io.Warnings)));
    }

    [RuntimeFact("git")]
    public async Task Cli_cai_with_site_id_option_keeps_other_sites_key()
    {
        WriteEnv("JWT_SIGNING_KEY=" + MainKey + "\r\nALLOWED_ORIGINS=http://localhost:5090\r\nJWT_SITE_KEYS=is014-helpdesk:" + OtherKey + "\r\n");
        GitInit();

        var code = await Run(Script(), Cai("--site-id", "is014-b"));

        Assert.Equal(0, code);
        var items = EnvFile.Load(EnvPath).Get("JWT_SITE_KEYS")!.Split(',');
        Assert.Contains("is014-helpdesk:" + OtherKey, items);
        Assert.Single(items, x => x.StartsWith("is014-b:"));
        Assert.Contains(Directory.EnumerateFiles(_site, "*", SearchOption.AllDirectories), f => File.ReadAllText(f).Contains("is014-b"));
    }

    [Theory]
    [InlineData("Is014")]
    [InlineData("a b")]
    [InlineData("../x")]
    [InlineData("")]
    public async Task Cli_cai_invalid_site_id_exits_2(string id)
    {
        var envBefore = ReadEnv();

        var code = await Run(Script(), Cai("--site-id", id));

        Assert.Equal(2, code);
        Assert.Equal(envBefore, ReadEnv());
        Assert.False(Directory.Exists(Path.Combine(_site, ".tro-ly-ai-backup")));
    }

    [Fact]
    public async Task Cli_cai_unexpected_exception_after_apply_still_lists_files_and_undo()
    {
        _dockerThrows = new ArgumentException("loi la sau khi cai");
        var io = Script();

        var code = await Run(io, Cai());

        Assert.Equal(1, code);
        Assert.True(Directory.Exists(Path.Combine(_site, ".tro-ly-ai-backup")));
        Assert.Contains(io.Warnings, w => w.Contains("go-cai-dat.bat"));
        Assert.Contains(io.Output.Concat(io.Warnings), l => l.Contains("api/ai-token.php"));
        Assert.DoesNotContain(io.Warnings, w => w.Contains("Khong co thay doi nao"));
        Assert.DoesNotContain(MainKey, string.Join("\n", io.Output.Concat(io.Warnings)));
    }

    [Fact]
    public async Task Cli_cai_unknown_exception_type_after_apply_prints_type_name_only()
    {
        _dockerThrows = new FormatException("chua " + MainKey);
        var io = Script();

        Assert.Equal(1, await Run(io, Cai()));
        var all = string.Join("\n", io.Output.Concat(io.Warnings));
        Assert.Contains("FormatException", all);
        Assert.DoesNotContain(MainKey, all);
        Assert.Contains("go-cai-dat.bat", all);
    }

    [Theory]
    [InlineData("\"")]
    [InlineData("'")]
    public async Task Cli_link_admin_accepts_quoted_main_key(string quote)
    {
        WriteEnv("JWT_SIGNING_KEY=" + quote + MainKey + quote + "\r\n");
        var io = new ScriptedConsoleIO();

        var code = await Run(io, "link-admin", "--ai-repo", _aiRepo, "--core-url", CoreUrl);

        Assert.Equal(0, code);
        var link = Assert.Single(io.Output, l => l.Contains("#token="));
        var jwt = link[(link.IndexOf("#token=", StringComparison.Ordinal) + 7)..];
        new System.IdentityModel.Tokens.Jwt.JwtSecurityTokenHandler().ValidateToken(jwt, new Microsoft.IdentityModel.Tokens.TokenValidationParameters
        {
            ValidIssuer = "web-chu", ValidAudience = "tro-ly-ai",
            IssuerSigningKey = new Microsoft.IdentityModel.Tokens.SymmetricSecurityKey(System.Text.Encoding.UTF8.GetBytes(MainKey)),
        }, out _);
    }

    [Fact]
    public async Task Cli_cai_without_ai_settings_prints_cai_ai_hint_and_skips_tier2()
    {
        var unknown = Path.Combine(_tmp, "unknown-site");
        CopyDir(Path.Combine(AppContext.BaseDirectory, "fixtures", "unknown-go"), unknown);
        var io = new ScriptedConsoleIO(true); // het kich ban: tang 3 se that bai, khong sao

        await Run(io, "cai", unknown, "--ai-repo", _aiRepo, "--core-url", CoreUrl);

        Assert.Contains(io.Output, l => l.Contains("cai-ai.bat"));
        Assert.DoesNotContain(io.Output, l => l.Contains("Co the nho AI"));
        Assert.Empty(_docker);
    }
}
