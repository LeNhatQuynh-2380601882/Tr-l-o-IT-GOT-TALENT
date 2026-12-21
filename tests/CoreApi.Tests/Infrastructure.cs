using System.IdentityModel.Tokens.Jwt;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json.Nodes;
using CoreApi.Data;
using CoreApi.Models;
using CoreApi.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Time.Testing;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using Testcontainers.PostgreSql;

namespace CoreApi.Tests;

/// <summary>
/// 1 PostgreSQL 16 dùng chung cho cả lần chạy test (Testcontainers).
/// Có biến TEST_DB_CONNECTION thì dùng PostgreSQL có sẵn thay vì Docker.
/// Mỗi lớp test tạo 1 database RIÊNG chạy init.sql => test không giẫm dữ liệu của nhau.
/// </summary>
public static class PostgresServer
{
    private static readonly SemaphoreSlim Lock = new(1, 1);
    private static string? _adminConnection;
    private static PostgreSqlContainer? _container;

    private static async Task EnsureServerAsync()
    {
        await Lock.WaitAsync();
        try
        {
            if (_adminConnection is null)
            {
                var external = Environment.GetEnvironmentVariable("TEST_DB_CONNECTION");
                if (!string.IsNullOrWhiteSpace(external)) _adminConnection = external;
                else
                {
                    _container = new PostgreSqlBuilder().WithImage("postgres:16-alpine").Build();
                    await _container.StartAsync();
                    _adminConnection = _container.GetConnectionString();
                }
            }
        }
        finally { Lock.Release(); }
    }

    public static async Task<string> CreateDatabaseAsync()
    {
        await EnsureServerAsync();
        var name = "t_" + Guid.NewGuid().ToString("N")[..16];
        await using (var admin = new NpgsqlConnection(_adminConnection))
        {
            await admin.OpenAsync();
            await using var create = new NpgsqlCommand($"CREATE DATABASE {name}", admin);
            await create.ExecuteNonQueryAsync();
        }
        var cs = new NpgsqlConnectionStringBuilder(_adminConnection) { Database = name, Pooling = false }.ConnectionString;
        await using (var conn = new NpgsqlConnection(cs))
        {
            await conn.OpenAsync();
            await using var init = new NpgsqlCommand(await File.ReadAllTextAsync(Paths.InitSql), conn);
            await init.ExecuteNonQueryAsync();
        }
        return cs;
    }

    /// <summary>
    /// DB web chủ giả lập (sample-data/host-demo/web-chu-demo.sql) + tài khoản CHỈ ĐỌC riêng cho DB này,
    /// giống script docker/postgres-init/20-web-chu-demo.sh. Trả về chuỗi kết nối bằng tài khoản chỉ đọc.
    /// </summary>
    public static async Task<string> CreateHostDatabaseAsync()
    {
        await EnsureServerAsync();
        var suffix = Guid.NewGuid().ToString("N")[..12];
        var db = "h_" + suffix;
        var role = "ro_" + suffix;
        var password = "pw_" + Guid.NewGuid().ToString("N");
        await using (var admin = new NpgsqlConnection(_adminConnection))
        {
            await admin.OpenAsync();
            await using var create = new NpgsqlCommand($"CREATE DATABASE {db}", admin);
            await create.ExecuteNonQueryAsync();
        }
        var ownerCs = new NpgsqlConnectionStringBuilder(_adminConnection) { Database = db, Pooling = false }.ConnectionString;
        await using (var conn = new NpgsqlConnection(ownerCs))
        {
            await conn.OpenAsync();
            await using (var init = new NpgsqlCommand(await File.ReadAllTextAsync(Paths.HostDemoSql), conn))
                await init.ExecuteNonQueryAsync();
            await using var grants = new NpgsqlCommand($"""
                CREATE ROLE {role} WITH LOGIN PASSWORD '{password}';
                ALTER ROLE {role} SET default_transaction_read_only = on;
                GRANT CONNECT ON DATABASE {db} TO {role};
                GRANT USAGE ON SCHEMA public TO {role};
                GRANT SELECT ON ALL TABLES IN SCHEMA public TO {role};
                """, conn);
            await grants.ExecuteNonQueryAsync();
        }
        return new NpgsqlConnectionStringBuilder(_adminConnection)
        {
            Database = db, Username = role, Password = password, Pooling = false
        }.ConnectionString;
    }

    /// <summary>Chuỗi kết nối chủ DB (toàn quyền) của DB web chủ, để test kiểm tra dữ liệu không bị đổi.</summary>
    public static string OwnerOf(string readOnlyConnection)
    {
        var ro = new NpgsqlConnectionStringBuilder(readOnlyConnection);
        return new NpgsqlConnectionStringBuilder(_adminConnection) { Database = ro.Database, Pooling = false }.ConnectionString;
    }
}

public static class Paths
{
    public static readonly string RepoRoot = FindRoot();
    public static string InitSql => Path.Combine(RepoRoot, "src", "CoreApi", "Data", "init.sql");
    public static string SampleData => Path.Combine(RepoRoot, "sample-data");
    public static string SelfTestCsv => Path.Combine(SampleData, "test-cases", "bo-40-cau-test.csv");
    public static string HostDemoSql => Path.Combine(SampleData, "host-demo", "web-chu-demo.sql");

    private static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "EnterpriseAi.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Không tìm thấy thư mục gốc repo");
    }
}

/// <summary>AI giả: mặc định TẮT (lõi chạy chế độ trích nguyên văn). Bật thì ghi lại mọi prompt gửi đi (kiểm BR09).</summary>
public sealed class FakeAi : IAiClient
{
    public bool IsEnabled { get; set; }
    public List<string> Prompts { get; } = new();
    public Func<string, string, JsonNode?> Responder { get; set; } = (_, _) => null;

    /// <summary>Kịch bản function calling giả: nhận (prompt, tools, invoke) và trả văn bản cuối như Gemini.</summary>
    public Func<string, IReadOnlyList<AiTool>, Func<string, JsonObject, Task<JsonObject>>, Task<string?>> ToolResponder { get; set; }
        = (_, _, _) => Task.FromResult<string?>(null);
    public List<IReadOnlyList<AiTool>> ToolDeclarations { get; } = new();

    public Task<JsonNode?> GenerateJsonAsync(string systemInstruction, string userPrompt, CancellationToken ct)
    {
        lock (Prompts) Prompts.Add(systemInstruction + "\n" + userPrompt);
        return Task.FromResult(Responder(systemInstruction, userPrompt));
    }

    public Task<string?> GenerateWithToolsAsync(string systemInstruction, string userPrompt, IReadOnlyList<AiTool> tools,
        Func<string, JsonObject, Task<JsonObject>> invoke, CancellationToken ct)
    {
        lock (Prompts) { Prompts.Add(systemInstruction + "\n" + userPrompt); ToolDeclarations.Add(tools); }
        return ToolResponder(userPrompt, tools, invoke);
    }
}

/// <summary>Lõi chạy thật trên DB riêng, AI giả, đồng hồ giả, không chạy job nền (test gọi trực tiếp).</summary>
public sealed class TestApp : WebApplicationFactory<Program>
{
    public const string SigningKey = "test_signing_key_for_unit_tests_only_0123456789";
    public const string HostOrigin = "http://localhost:5090";
    public string ConnectionString { get; }
    /// <summary>Chuỗi kết nối DB web chủ bằng tài khoản chỉ đọc (null = không bật dữ liệu sống).</summary>
    public string? HostConnectionString { get; private init; }
    /// <summary>Giá trị JWT_SITE_KEYS cho lần chạy này (null/rỗng = không có khóa website).</summary>
    public string? SiteKeys { get; private init; }
    public FakeAi Ai { get; } = new();
    // Bắt đầu từ giờ thật để token JWT (hạn theo giờ thật) vẫn hợp lệ; test tự tua giờ khi cần
    public FakeTimeProvider Clock { get; } = new(DateTimeOffset.UtcNow);

    private TestApp(string cs) => ConnectionString = cs;

    public static async Task<TestApp> StartAsync(bool enableAssistant = true, bool withHostDb = false, string? siteKeys = null)
    {
        var app = new TestApp(await PostgresServer.CreateDatabaseAsync())
        {
            HostConnectionString = withHostDb ? await PostgresServer.CreateHostDatabaseAsync() : null,
            SiteKeys = siteKeys
        };
        _ = app.Server; // khởi động host => seed dữ liệu mẫu
        if (enableAssistant) await app.ForceEnableAssistantAsync();
        return app;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("DB_CONNECTION", ConnectionString);
        builder.UseSetting("JWT_SIGNING_KEY", SigningKey);
        builder.UseSetting("JWT_SITE_KEYS", SiteKeys ?? "");
        builder.UseSetting("ALLOWED_ORIGINS", HostOrigin);
        builder.UseSetting("SEED_SAMPLE_DATA", "true");
        builder.UseSetting("SAMPLE_DATA_PATH", Paths.SampleData);
        builder.UseSetting("SELF_TEST_CSV", Paths.SelfTestCsv);
        builder.UseSetting("GEMINI_API_KEY", "");
        builder.UseSetting("HOST_DB_CONNECTION", HostConnectionString ?? "");
        builder.ConfigureServices(s =>
        {
            s.RemoveAll<IHostedService>();
            s.RemoveAll<IAiClient>();
            s.AddSingleton<IAiClient>(Ai);
            s.RemoveAll<TimeProvider>();
            s.AddSingleton<TimeProvider>(Clock);
        });
    }

    /// <summary>Giả lập đã có 1 lần tự kiểm tra đạt + bật công tắc (để test luồng hỏi đáp).</summary>
    public async Task ForceEnableAssistantAsync()
    {
        await using var db = NewDb();
        db.SelfTestRuns.Add(new SelfTestRun
        {
            Id = Guid.NewGuid(), RunAt = Clock.GetUtcNow().AddMinutes(-1), TotalCount = 1, CorrectCount = 1, LeakCount = 0, Passed = true
        });
        var s = await db.AssistantSettings.FirstAsync();
        s.Enabled = true;
        await db.SaveChangesAsync();
    }

    public AppDbContext NewDb() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(ConnectionString).Options);

    public T Service<T>(out IServiceScope scope) where T : notnull
    {
        scope = Services.CreateScope();
        return scope.ServiceProvider.GetRequiredService<T>();
    }

    // ===== Token như web chủ ký =====
    public static string Token(string sub, string role, string? dept, string key = SigningKey,
        string issuer = "web-chu", string audience = "tro-ly-ai", DateTime? expires = null,
        string? kid = null, Dictionary<string, string>? extra = null)
    {
        var claims = new List<Claim> { new("sub", sub), new("role", role) };
        if (dept is not null) claims.Add(new Claim("department_code", dept));
        if (extra is not null) claims.AddRange(extra.Select(e => new Claim(e.Key, e.Value)));
        var creds = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key)), SecurityAlgorithms.HmacSha256);
        var exp = expires ?? DateTime.UtcNow.AddHours(1);
        var jwt = new JwtSecurityToken(issuer, audience, claims, notBefore: exp.AddHours(-2), expires: exp, signingCredentials: creds);
        if (kid is not null) jwt.Header["kid"] = kid; // khóa riêng của website: kid = mã website
        return new JwtSecurityTokenHandler().WriteToken(jwt);
    }

    public HttpClient Client(string? token = null)
    {
        var c = CreateClient();
        if (token is not null) c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return c;
    }

    public HttpClient Guest() => Client();
    public HttpClient Staff(string dept, string sub = "") => Client(Token(sub == "" ? $"nv-{dept}" : sub, "staff", dept));
    public HttpClient Manager(string dept, string sub = "") => Client(Token(sub == "" ? $"tp-{dept}" : sub, "manager", dept));
    public HttpClient Admin() => Client(Token("admin", "admin", null));

    public static string NewSession() => "s_" + Guid.NewGuid().ToString("N");

    public static async Task<JsonObject> AskAsync(HttpClient client, string question, string? session = null)
    {
        var res = await client.PostAsJsonAsync("/api/chat/ask", new { sessionId = session ?? NewSession(), message = question });
        var body = await res.Content.ReadAsStringAsync();
        if (!res.IsSuccessStatusCode) throw new HttpRequestException($"{(int)res.StatusCode}: {body}");
        return JsonNode.Parse(body)!.AsObject();
    }

    public async Task<Guid> DocumentIdAsync(string title)
    {
        await using var db = NewDb();
        return await db.Documents.Where(d => d.Title == title).Select(d => d.Id).SingleAsync();
    }
}

public static class JsonExt
{
    public static bool IsFallback(this JsonObject o) => o["isFallback"]!.GetValue<bool>();
    public static List<string> SourceTitles(this JsonObject o) =>
        o["sources"]!.AsArray().Select(s => s!["documentTitle"]!.GetValue<string>()).ToList();
    public static string Answer(this JsonObject o) => o["answer"]!.GetValue<string>();
}
