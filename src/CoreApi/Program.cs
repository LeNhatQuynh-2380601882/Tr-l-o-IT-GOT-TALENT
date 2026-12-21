using System.Text;
using CoreApi;
using CoreApi.Auth;
using CoreApi.Data;
using CoreApi.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);

// Cấu hình chỉ lấy từ biến môi trường / .env. Thiếu JWT_SIGNING_KEY => dừng ngay, không có khóa mặc định.
var options = CoreOptions.FromConfiguration(builder.Configuration);
builder.Services.AddSingleton(options);
builder.Services.AddSingleton(TimeProvider.System);

builder.Services.AddDbContext<AppDbContext>(o => o.UseNpgsql(options.DbConnection));

// ===== Xác thực: JWT do web chủ ký (HS256). Không có token => Khách. Token sai/hết hạn => 401. =====
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(o =>
    {
        o.MapInboundClaims = false; // giữ nguyên tên claim: sub, role, department_code
        o.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true, ValidIssuer = options.JwtIssuer,
            ValidateAudience = true, ValidAudience = options.JwtAudience,
            ValidateLifetime = true, ClockSkew = TimeSpan.FromSeconds(30),
            ValidateIssuerSigningKey = true,
            // Chọn khóa theo kid: không kid => khóa chính; kid của website => khóa website; kid lạ => 401
            IssuerSigningKeyResolver = (_, _, kid, _) => SiteKeyPolicy.ResolveKeys(kid, options),
            ValidAlgorithms = new[] { SecurityAlgorithms.HmacSha256 },
            NameClaimType = "sub", RoleClaimType = "role",
        };
        // Khóa website không bao giờ cấp được admin: role=admin từ token có kid => Khách
        o.Events = new JwtBearerEvents
        {
            OnTokenValidated = ctx =>
            {
                SiteKeyPolicy.DemoteSiteAdmin(ctx);
                // sub của website trùng nhau giữa các website => "{kid}:{sub}" + đánh dấu website
                SiteKeyPolicy.ApplySiteIdentity(ctx);
                return Task.CompletedTask;
            }
        };
    });
builder.Services.AddAuthorization();

// ===== CORS: chỉ origin của web chủ (ALLOWED_ORIGINS) =====
builder.Services.AddCors(o => o.AddPolicy("HostOnly", p =>
{
    if (options.AllowedOrigins.Length > 0)
        p.WithOrigins(options.AllowedOrigins).WithHeaders("Authorization", "Content-Type").WithMethods("GET", "POST");
}));

builder.Services.AddHttpClient<GeminiClient>();
builder.Services.AddHttpClient<OpenAiCompatibleClient>();
// Nguồn AI chọn theo .env: AI_BASE_URL + AI_MODEL (chuẩn OpenAI) ưu tiên hơn GEMINI_* kiểu cũ.
if (options.AiCompatEnabled)
    builder.Services.AddScoped<IAiClient>(sp => sp.GetRequiredService<OpenAiCompatibleClient>());
else
    builder.Services.AddScoped<IAiClient>(sp => sp.GetRequiredService<GeminiClient>());
builder.Services.AddScoped<QuestionAnalyzer>();
builder.Services.AddScoped<DocumentSearchService>();
builder.Services.AddScoped<LiveDataService>();
builder.Services.AddScoped<AdminOverviewService>();
builder.Services.AddScoped<AssistantSwitch>();
builder.Services.AddScoped<ChatService>();
builder.Services.AddScoped<DocumentWorkflowService>();
builder.Services.AddScoped<HandoffService>();
builder.Services.AddScoped<UnansweredQuestionService>();
builder.Services.AddScoped<RetentionService>();
builder.Services.AddScoped<SelfTestService>();
builder.Services.AddHostedService<MaintenanceJob>();
builder.Services.AddControllers();

var app = builder.Build();

// Lỗi nghiệp vụ -> mã HTTP. Không trả stack trace ra ngoài.
app.UseExceptionHandler(errApp => errApp.Run(async ctx =>
{
    var ex = ctx.Features.Get<IExceptionHandlerFeature>()?.Error;
    var (status, rule) = ex switch
    {
        ForbiddenRuleException f => (StatusCodes.Status403Forbidden, f.Rule),
        DocumentRuleException d => (StatusCodes.Status400BadRequest, d.Rule),
        NotFoundException => (StatusCodes.Status404NotFound, null),
        InvalidTransitionException => (StatusCodes.Status409Conflict, null),
        AssistantDisabledException => (StatusCodes.Status503ServiceUnavailable, "BR13"),
        BadHttpRequestException => (StatusCodes.Status400BadRequest, null),
        _ => (StatusCodes.Status500InternalServerError, null),
    };
    ctx.Response.StatusCode = status;
    var message = status == 500 ? "Lỗi hệ thống." : ex!.Message;
    await ctx.Response.WriteAsJsonAsync(new { error = message, rule });
}));

// Seed dữ liệu mẫu (chỉ khi bật SEED_SAMPLE_DATA và DB chưa có tài liệu)
if (options.SeedSampleData && !string.IsNullOrEmpty(options.SampleDataPath))
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    for (var attempt = 1; ; attempt++)
    {
        try
        {
            var n = await DbSeeder.SeedAsync(db, options.SampleDataPath, TimeProvider.System);
            if (n > 0) app.Logger.LogInformation("Đã nạp {Count} tài liệu mẫu", n);
            // BR11: whitelist hàm dữ liệu sống mẫu (chỉ khi đã cấu hình DB web chủ chỉ đọc)
            var live = scope.ServiceProvider.GetRequiredService<LiveDataService>();
            var fnPath = options.FunctionSeedPath ?? Path.Combine(options.SampleDataPath, "host-demo", "ham-du-lieu-song.json");
            try
            {
                var f = await live.SeedFromJsonAsync(fnPath, CancellationToken.None);
                if (f > 0) app.Logger.LogInformation("Đã nạp {Count} hàm dữ liệu sống mẫu", f);
            }
            catch (Npgsql.NpgsqlException ex)
            {
                app.Logger.LogWarning("Chưa kết nối được DB web chủ ({Message}); bỏ qua whitelist mẫu.", ex.Message);
            }
            break;
        }
        catch (Exception ex) when (attempt < 10 && ex is Npgsql.NpgsqlException or InvalidOperationException)
        {
            await Task.Delay(2000);
        }
    }
}

// Widget (JS thuần) phục vụ ở /widget, trang quản trị ở /ai-admin (file tĩnh, không chứa bí mật).
// Thư mục lấy từ WIDGET_DIR / ADMIN_UI_DIR; mặc định là src/ChatWidget và src/AdminUi khi chạy từ mã nguồn.
void MountStatic(string requestPath, string? configured, string fallback)
{
    var dir = configured ?? Path.GetFullPath(Path.Combine(app.Environment.ContentRootPath, fallback));
    if (!Directory.Exists(dir)) return;
    app.UseStaticFiles(new StaticFileOptions
    {
        RequestPath = requestPath,
        FileProvider = new Microsoft.Extensions.FileProviders.PhysicalFileProvider(dir),
        OnPrepareResponse = c => c.Context.Response.Headers["Cache-Control"] = "no-cache"
    });
}
MountStatic("/widget", app.Configuration["WIDGET_DIR"], "../ChatWidget");
MountStatic("/ai-admin", app.Configuration["ADMIN_UI_DIR"], "../AdminUi");

app.UseCors("HostOnly");
app.UseAuthentication();
// Có gửi token mà token sai chữ ký / hết hạn / sai issuer => 401 (không âm thầm hạ xuống Khách)
app.Use(async (ctx, next) =>
{
    if (ctx.Request.Headers.Authorization.Count > 0 && ctx.User.Identity?.IsAuthenticated != true)
    {
        ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
        await ctx.Response.WriteAsJsonAsync(new { error = "Token không hợp lệ hoặc đã hết hạn." });
        return;
    }
    await next();
});
app.UseAuthorization();
app.MapControllers();
app.MapGet("/ai-admin", () => Results.Redirect("/ai-admin/index.html"));

app.Run();

public partial class Program { }
