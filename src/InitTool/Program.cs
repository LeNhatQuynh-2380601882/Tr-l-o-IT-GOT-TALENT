using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using InitTool.Ai;
using InitTool.Apply;
using InitTool.Core;
using InitTool.Detect;
using InitTool.Env;
using InitTool.Io;
using InitTool.Plan;
using InitTool.Profiles;
using InitTool.Scan;

namespace InitTool;

/// <summary>Chay mot lenh ngoai (git, docker) tai thu muc cwd; Output = stdout + stderr. Test thay bang ban gia lap.</summary>
public delegate (int ExitCode, string Output) ProcessRunner(string workDir, IReadOnlyList<string> argv);

/// <summary>Chay tien trinh that: ProcessStartInfo + ArgumentList (khong noi chuoi lenh qua shell).</summary>
public static class SystemProcess
{
    private static readonly TimeSpan Limit = TimeSpan.FromMinutes(15);

    public static (int ExitCode, string Output) Run(string workDir, IReadOnlyList<string> argv)
    {
        var psi = new ProcessStartInfo(argv[0])
        {
            WorkingDirectory = workDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var a in argv.Skip(1)) psi.ArgumentList.Add(a);

        try
        {
            using var p = Process.Start(psi)!;
            var err = p.StandardError.ReadToEndAsync();
            var outp = p.StandardOutput.ReadToEndAsync();
            if (!p.WaitForExit(Limit))
            {
                try { p.Kill(true); } catch (InvalidOperationException) { }
                return (124, $"{argv[0]} chay qua {Limit.TotalMinutes:0} phut, da dung.");
            }
            Task.WaitAll(err, outp);
            return (p.ExitCode, outp.Result + err.Result);
        }
        catch (Win32Exception e)
        {
            return (127, $"Khong chay duoc '{argv[0]}': {e.Message}");
        }
    }
}

public static class Program
{
    private const int Ok = 0, Failed = 1, Cancelled = 2;
    private const string DefaultCoreUrl = "http://localhost:5080";
    private const string ComposeFile = "docker-compose.yml";
    private static readonly string[] ComposeUp = { "docker", "compose", "up", "-d", "core-api" };
    private static readonly TimeSpan CoreWait = TimeSpan.FromSeconds(90);

    public static async Task<int> Main(string[] args)
    {
        var io = new SystemConsoleIO();
        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };
        return await RunAsync(args, io, () => new HttpClient(), SystemProcess.Run, null, cts.Token);
    }

    /// <param name="http">Tao HttpClient (test tra ve may chu gia).</param>
    /// <param name="runProcess">Chay git/docker (test khong goi docker that).</param>
    /// <param name="profilesDir">Thu muc ho so; mac dinh ho so trong repo AI, neu khong co thi canh init.exe.</param>
    public static async Task<int> RunAsync(string[] args, IConsoleIO io, Func<HttpClient> http, ProcessRunner runProcess,
        string? profilesDir = null, CancellationToken ct = default)
    {
        io.Info("==============================================");
        io.Info("  Tro ly AI - init (tu nhan dien website)");
        io.Info("==============================================");

        var opts = Options.Parse(args);
        if (opts.Error is not null) return Usage(io, opts.Error);

        try
        {
            return opts.Command switch
            {
                "cai" => await InstallAsync(opts, io, http, runProcess, profilesDir, ct),
                "go" => await UninstallAsync(opts, io, runProcess),
                "link-admin" => LinkAdmin(opts, io, http),
                _ => Usage(io, string.IsNullOrEmpty(opts.Command) ? "Thieu lenh." : $"Lenh khong biet: '{opts.Command}'."),
            };
        }
        catch (OperationCanceledException)
        {
            io.Warn("Da huy.");
            return Cancelled;
        }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException or IOException or UnauthorizedAccessException)
        {
            // loi du kien: chi in thong diep tieng Viet, khong stack trace
            io.Warn("Loi: " + e.Message);
            return Failed;
        }
        catch (Exception e)
        {
            // khong in e.Message: loi la khong luong truoc, khong dam bao khong chua khoa
            io.Warn($"Loi khong mong doi ({e.GetType().Name}). Kiem tra website bang 'git status'; neu da cai, go-cai-dat.bat se go sach.");
            return Failed;
        }
    }

    // ------------------------------------------------------------------ cai

    private static async Task<int> InstallAsync(Options o, IConsoleIO io, Func<HttpClient> http, ProcessRunner run,
        string? profilesDirOverride, CancellationToken ct)
    {
        if (o.SiteDir is null) return Usage(io, "Thieu thu muc website: init cai <thu-muc-website> --ai-repo <thu-muc-repo-AI>");
        if (!Directory.Exists(o.SiteDir)) { io.Warn($"Khong tim thay thu muc website: {o.SiteDir}"); return Cancelled; }
        var siteDir = Path.GetFullPath(o.SiteDir);

        var aiRepo = ResolveAiRepo(o, io);
        if (aiRepo is null) return Cancelled;
        var env = EnvFile.Load(Path.Combine(aiRepo, ".env"));
        var mainKey = ReadMainKey(env, aiRepo, io);
        if (mainKey is null) return Failed;

        if (!CheckGit(siteDir, io, run)) return Cancelled;

        if (Installer.FindExistingBackup(siteDir) is not null)
        {
            io.Warn("Website nay da duoc cai Tro ly AI truoc do. Hay chay go-cai-dat.bat de go truoc, roi cai lai.");
            return Cancelled;
        }

        var profilesDir = profilesDirOverride ?? DefaultProfilesDir(aiRepo);
        io.Info("Dang quet website...");
        var scan = ProjectScanner.Scan(siteDir);
        if (scan.Truncated)
            io.Warn($"Da dung quet o gioi han {ProjectScanner.MaxFiles} file: viec nhan dien co the chua day du.");

        // tang 1 -> tang 2 (chi khi cau hinh AI) -> tang 3
        var detected = Tier1Detector.Detect(scan, ProfileLoader.LoadAll(profilesDir));
        if (detected is null || detected.Confidence == Confidence.Thap)
        {
            var settings = AiSettings.FromEnv(env);
            if (settings is null)
                io.Info("Chua cau hinh AI nen bo qua buoc nho AI de xuat. Muon dung AI: chay cai-ai.bat de chon nha cung cap, roi chay lai.");
            else
            {
                var proposed = await new Tier2AiProposer(new OpenAiChat(http(), settings), io, profilesDir)
                    .ProposeAsync(scan, settings.ProviderName, ct);
                detected = proposed ?? detected;
            }
        }

        var answers = Tier3Questions.Complete(detected, scan, io);
        if (o.SiteId is not null) answers = answers with { SiteId = o.SiteId };

        // Ma website trung (vd hai thu muc cung ten 'web') se de len khoa cua website khac: tu choi truoc khi ghi bat cu gi.
        var prefix = answers.SiteId + ":";
        if (env.GetList("JWT_SITE_KEYS").Any(x => x.StartsWith(prefix, StringComparison.Ordinal)))
        {
            io.Warn($"Ma website '{answers.SiteId}' da duoc dung cho mot website khac trong .env cua repo AI. "
                    + "Neu day la ban cai cu cua chinh website nay hoac website da bo, chay go-cai-dat.bat cho website cu; "
                    + "con khong, dat ten khac bang --site-id <ten-khac> (chu thuong, so, gach noi).");
            return Cancelled;
        }
        // iss/aud phai khop gia tri loi dang kiem (JWT_ISSUER/JWT_AUDIENCE trong .env), khong phai hang so mac dinh
        var (issuer, audience) = IssuerAudience(env);
        var cs = ChangePlanner.Plan(answers, scan, o.CoreUrl, profilesDir, issuer, audience);

        DiffPrinter.Print(cs, io);
        PrintNotes(io, cs.ManualNotes);
        if (!io.ConfirmCo("Ap dung cac thay doi tren vao website? Go CO de dong y"))
        {
            io.Info("Khong thay doi gi.");
            return Cancelled;
        }

        // Origin da co tu truoc (vd web demo) thi go cai dat khong duoc go no
        var originAdded = !env.ListContains("ALLOWED_ORIGINS", answers.SiteOrigin);
        var manifest = Installer.Apply(siteDir, cs, answers.SiteId, answers.SiteOrigin, originAdded);
        io.Info($"Da cai vao website: {manifest.Added.Count} file moi, {manifest.Modified.Count} file duoc sua. Ban sao luu nam trong {Installer.BackupDirName}/.");

        // Tu day website da bi sua: moi loi phai noi ro da cai gi va cach go.
        var admin = new CoreAdminClient(http(), o.CoreUrl, mainKey, issuer, audience);
        IReadOnlyList<string> sharedDepartments;
        try
        {
            env.AddToList("ALLOWED_ORIGINS", answers.SiteOrigin);
            env.AddToList("JWT_SITE_KEYS", answers.SiteId + ":" + cs.SiteKey);
            env.Save();

            var (exit, output) = run(aiRepo, ComposeUp);
            if (exit != 0) throw new InvalidOperationException("docker compose up -d core-api that bai (ma " + exit + "): " + Tail(output));

            if (!await WaitForCoreAsync(admin, ct))
                throw new InvalidOperationException($"Loi chua len sau {CoreWait.TotalSeconds:0} giay tai {o.CoreUrl}.");

            sharedDepartments = await admin.EnsureDepartmentsAsync(answers.Departments, ct);
        }
        catch (Exception e)
        {
            // e.Message chi in cho loai loi da biet; loai la chi in ten loai (khong dam bao khong chua khoa)
            var known = e is InvalidOperationException or IOException or UnauthorizedAccessException or HttpRequestException or ArgumentException;
            io.Warn("Buoc noi voi loi that bai: " + (known ? e.Message : e is OperationCanceledException ? "da bi huy." : $"loi khong mong doi ({e.GetType().Name})."));
            io.Warn("Website DA duoc cai Tro ly AI (cac file sau da duoc tao/sua):");
            foreach (var f in manifest.Added) io.Warn("  moi:  " + f);
            foreach (var f in manifest.Modified) io.Warn("  sua:  " + f);
            io.Warn("Chay go-cai-dat.bat (hoac 'init go') de go sach, hoac sua loi roi chay 'init link-admin' / khoi dong lai loi thu cong.");
            PrintNotes(io, cs.ManualNotes);
            return Failed;
        }

        // Phong ban da co tu truoc trong loi = dung chung tai lieu noi bo voi web demo/website khac
        foreach (var code in sharedDepartments)
            io.Warn($"CANH BAO: phong ban '{code}' da co san trong loi (cua web demo hoac website khac). "
                    + $"Nhan vien cua website nay duoc quy doi vao phong '{code}' se xem duoc tai lieu noi bo va du lieu cua phong '{code}'. "
                    + "Neu khong muon dung chung, go cai dat roi cai lai voi ma phong ban khac.");

        // ---- tong ket ----
        io.Info("");
        io.Info("HOAN TAT. Cac buoc con lai:");
        io.Info($"  1. Chay website cua ban tai {answers.SiteOrigin} va thu mo mot trang co khung chat.");
        io.Info("  2. Mo link quan tri duoi day: nap tai lieu, bam 'Chay tu kiem tra', roi 'Bat tro ly'.");
        io.Info("  3. Muon go: chay go-cai-dat.bat.");
        PrintNotes(io, cs.ManualNotes);
        if (!LooksLikePostgres(scan))
            io.Info("Luu y: khong thay dau hieu website dung PostgreSQL nen tro ly se khong co du lieu song cua website (chi tra loi theo tai lieu).");
        PrintAdminLink(io, admin, CoreAdminClient.DefaultLinkLife);
        return Ok;
    }

    // ------------------------------------------------------------------ go

    private static Task<int> UninstallAsync(Options o, IConsoleIO io, ProcessRunner run)
    {
        if (o.SiteDir is null) return Task.FromResult(Usage(io, "Thieu thu muc website: init go <thu-muc-website> --ai-repo <thu-muc-repo-AI>"));
        if (!Directory.Exists(o.SiteDir)) { io.Warn($"Khong tim thay thu muc website: {o.SiteDir}"); return Task.FromResult(Cancelled); }
        var aiRepo = ResolveAiRepo(o, io);
        if (aiRepo is null) return Task.FromResult(Cancelled);

        var env = EnvFile.Load(Path.Combine(aiRepo, ".env"));
        if (!Uninstaller.Run(Path.GetFullPath(o.SiteDir), env, io)) return Task.FromResult(Cancelled);

        var (exit, output) = run(aiRepo, ComposeUp);
        if (exit != 0)
        {
            io.Warn("Da go khoi website va .env, nhung khong khoi dong lai duoc loi: " + Tail(output));
            io.Warn("Hay chay 'docker compose up -d core-api' trong thu muc repo AI.");
            return Task.FromResult(Failed);
        }
        io.Info("Da khoi dong lai loi voi cau hinh moi.");
        return Task.FromResult(Ok);
    }

    // ------------------------------------------------------------------ link-admin

    private static int LinkAdmin(Options o, IConsoleIO io, Func<HttpClient> http)
    {
        if (o.Hours is < 1 or > 168) return Usage(io, "--hours phai tu 1 den 168.");
        var aiRepo = ResolveAiRepo(o, io);
        if (aiRepo is null) return Cancelled;
        var env = EnvFile.Load(Path.Combine(aiRepo, ".env"));
        var mainKey = ReadMainKey(env, aiRepo, io);
        if (mainKey is null) return Failed;

        var (issuer, audience) = IssuerAudience(env);
        var admin = new CoreAdminClient(http(), o.CoreUrl, mainKey, issuer, audience);
        PrintAdminLink(io, admin, TimeSpan.FromHours(o.Hours));
        return Ok;
    }

    // ------------------------------------------------------------------ dung chung

    private static string? ResolveAiRepo(Options o, IConsoleIO io)
    {
        if (string.IsNullOrWhiteSpace(o.AiRepo))
        {
            io.Warn("Thieu --ai-repo <thu-muc-repo-AI> (thu muc co docker-compose.yml).");
            return null;
        }
        var full = Path.GetFullPath(o.AiRepo);
        if (!File.Exists(Path.Combine(full, ComposeFile)))
        {
            io.Warn($"'{full}' khong phai repo AI: khong co {ComposeFile}.");
            return null;
        }
        return full;
    }

    /// <summary>iss/aud loi dang kiem: JWT_ISSUER/JWT_AUDIENCE trong .env, thieu thi mac dinh nhu CoreOptions.</summary>
    private static (string Issuer, string Audience) IssuerAudience(EnvFile env)
        => (env.GetValue("JWT_ISSUER").NullIfEmpty() ?? TemplateRenderer.Issuer,
            env.GetValue("JWT_AUDIENCE").NullIfEmpty() ?? TemplateRenderer.Audience);

    /// <summary>JWT_SIGNING_KEY (khoa chinh) tu .env cua repo AI; thieu/ngan/mau thi bao loi, khong bao gio in gia tri.</summary>
    private static string? ReadMainKey(EnvFile env, string aiRepo, IConsoleIO io)
    {
        var key = env.GetValue("JWT_SIGNING_KEY");
        if (string.IsNullOrEmpty(key)
            || Encoding.UTF8.GetByteCount(key) < 32
            || key.StartsWith("change_this", StringComparison.OrdinalIgnoreCase))
        {
            io.Warn($"Thieu JWT_SIGNING_KEY hop le (it nhat 32 ky tu, khong phai gia tri mau) trong {Path.Combine(aiRepo, ".env")}. "
                    + "Hay chay start.bat de tao .env, roi chay lai.");
            return null;
        }
        return key;
    }

    /// <summary>false = nguoi dung khong dong y tiep tuc. Khong phai repo git thi chi canh bao (van hoi tiep tuc).</summary>
    private static bool CheckGit(string siteDir, IConsoleIO io, ProcessRunner run)
    {
        var (exit, output) = run(siteDir, new[] { "git", "rev-parse", "--is-inside-work-tree" });
        if (exit != 0 || !output.Trim().StartsWith("true", StringComparison.Ordinal))
        {
            io.Warn("Thu muc website khong phai kho git (hoac may chua cai git): se khong co cach hoan tac bang git ngoai ban sao luu cua init.");
            return io.ConfirmCo("Van tiep tuc? Go CO de dong y");
        }

        (exit, output) = run(siteDir, new[] { "git", "status", "--porcelain" });
        if (exit == 0 && output.Trim().Length > 0)
        {
            io.Warn("Website co file dang sua do chua commit:");
            foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Take(15))
                io.Warn("  " + line);
            return io.ConfirmCo("Van tiep tuc? Nen commit truoc de de hoan tac. Go CO de dong y");
        }
        return true;
    }

    private static async Task<bool> WaitForCoreAsync(CoreAdminClient admin, CancellationToken ct)
    {
        var deadline = DateTime.UtcNow + CoreWait;
        while (true)
        {
            if (await admin.IsUpAsync(ct)) return true;
            if (DateTime.UtcNow >= deadline) return false;
            await Task.Delay(TimeSpan.FromSeconds(2), ct);
        }
    }

    private static void PrintAdminLink(IConsoleIO io, CoreAdminClient admin, TimeSpan life)
    {
        io.Info("Link quan tri /ai-admin:");
        io.Info(admin.AdminLink(life));
        io.Warn($"Link nay co quyen admin trong {life.TotalHours:0.##} gio, dung chia se.");
    }

    private static void PrintNotes(IConsoleIO io, IReadOnlyList<string> notes)
    {
        if (notes.Count == 0) return;
        io.Info("Viec ban can tu lam:");
        foreach (var n in notes) io.Info("  - " + n);
    }

    private static string DefaultProfilesDir(string aiRepo)
    {
        var inRepo = Path.Combine(aiRepo, "profiles");
        return Directory.Exists(inRepo) ? inRepo : Path.Combine(AppContext.BaseDirectory, "profiles");
    }

    private static string Tail(string output)
    {
        var t = output.Trim();
        return t.Length <= 400 ? t : "..." + t[^400..];
    }

    private static readonly Regex PostgresHint = new(@"pgsql|postgres|npgsql|psycopg|node-postgres|\bpg_connect", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly string[] HintExtensions = { ".php", ".cs", ".csproj", ".js", ".py", ".json", ".sql", ".txt", ".yml", ".yaml" };

    /// <summary>Doc vai file nho tren may (khong gui di dau) tim dau hieu PostgreSQL.</summary>
    private static bool LooksLikePostgres(ProjectScan scan)
    {
        foreach (var rel in scan.Files.Where(f => HintExtensions.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase)).Take(400))
        {
            try
            {
                var info = new FileInfo(Path.Combine(scan.Root, rel));
                if (info.Length > 256 * 1024) continue;
                if (PostgresHint.IsMatch(File.ReadAllText(info.FullName))) return true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return false;
    }

    private static int Usage(IConsoleIO io, string error)
    {
        io.Warn(error);
        io.Info("Cach dung:");
        io.Info("  init cai <thu-muc-website> --ai-repo <thu-muc-repo-AI> [--core-url http://localhost:5080] [--site-id <ma>]");
        io.Info("  init go <thu-muc-website> --ai-repo <thu-muc-repo-AI>");
        io.Info("  init link-admin --ai-repo <thu-muc-repo-AI> [--hours 8] [--core-url http://localhost:5080]");
        return Cancelled;
    }

    private static string? NullIfEmpty(this string? s) => string.IsNullOrEmpty(s) ? null : s;

    private static readonly Regex SiteIdRx = new("^[a-z0-9-]+$", RegexOptions.CultureInvariant);

    private sealed record Options(string Command, string? SiteDir, string? AiRepo, string CoreUrl, int Hours, string? SiteId, string? Error)
    {
        public static Options Parse(string[] args)
        {
            var command = args.Length > 0 ? args[0] : "";
            string? site = null, repo = null, siteId = null;
            var core = DefaultCoreUrl;
            var hours = 8;
            for (var i = 1; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "--ai-repo" or "--core-url" or "--hours" or "--site-id":
                        if (i + 1 >= args.Length) return Bad(command, $"Thieu gia tri sau {args[i]}.");
                        var v = args[++i];
                        if (args[i - 1] == "--ai-repo") repo = v;
                        else if (args[i - 1] == "--site-id")
                        {
                            if (!SiteIdRx.IsMatch(v)) return Bad(command, "--site-id chi gom chu thuong khong dau, so va gach noi (vi du is014-b).");
                            siteId = v;
                        }
                        else if (args[i - 1] == "--core-url") core = v;
                        else if (!int.TryParse(v, out hours)) return Bad(command, "--hours phai la so nguyen.");
                        break;
                    case var s when s.StartsWith("--", StringComparison.Ordinal):
                        return Bad(command, $"Tuy chon khong biet: {s}");
                    default:
                        if (site is not null) return Bad(command, $"Thua doi so: {args[i]}");
                        site = args[i];
                        break;
                }
            }
            if (!Uri.TryCreate(core, UriKind.Absolute, out var u) || (u.Scheme != Uri.UriSchemeHttp && u.Scheme != Uri.UriSchemeHttps))
                return Bad(command, "--core-url phai la dia chi http(s) day du.");
            return new Options(command, site, repo, core.TrimEnd('/'), hours, siteId, null);
        }

        private static Options Bad(string command, string error) => new(command, null, null, DefaultCoreUrl, 8, null, error);
    }
}
