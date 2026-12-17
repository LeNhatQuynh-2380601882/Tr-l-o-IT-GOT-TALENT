namespace CoreApi;

/// <summary>
/// Cấu hình đọc từ biến môi trường (.env -> docker compose). Bí mật KHÔNG có giá trị mặc định.
/// </summary>
public sealed class CoreOptions
{
    public string DbConnection { get; init; } = "";
    public string JwtSigningKey { get; init; } = "";
    public string JwtIssuer { get; init; } = "web-chu";
    public string JwtAudience { get; init; } = "tro-ly-ai";
    public string[] AllowedOrigins { get; init; } = Array.Empty<string>();
    public string? GeminiApiKey { get; init; }
    public string GeminiModel { get; init; } = "";
    public string? SampleDataPath { get; init; }
    public bool SeedSampleData { get; init; }
    public string? SelfTestCsvPath { get; init; }

    public bool GeminiEnabled => !string.IsNullOrWhiteSpace(GeminiApiKey) && !string.IsNullOrWhiteSpace(GeminiModel);

    public static CoreOptions FromConfiguration(IConfiguration c)
    {
        var o = new CoreOptions
        {
            DbConnection = c["DB_CONNECTION"] ?? c.GetConnectionString("DefaultConnection") ?? "",
            JwtSigningKey = c["JWT_SIGNING_KEY"] ?? "",
            JwtIssuer = c["JWT_ISSUER"] ?? "web-chu",
            JwtAudience = c["JWT_AUDIENCE"] ?? "tro-ly-ai",
            AllowedOrigins = (c["ALLOWED_ORIGINS"] ?? "")
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            GeminiApiKey = c["GEMINI_API_KEY"],
            GeminiModel = c["GEMINI_MODEL"] ?? "",
            SampleDataPath = c["SAMPLE_DATA_PATH"],
            SeedSampleData = string.Equals(c["SEED_SAMPLE_DATA"], "true", StringComparison.OrdinalIgnoreCase),
            SelfTestCsvPath = c["SELF_TEST_CSV"],
        };
        o.Validate();
        return o;
    }

    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(DbConnection))
            throw new InvalidOperationException("Thiếu DB_CONNECTION (chuỗi kết nối PostgreSQL của lõi).");
        // Khóa ký JWT bắt buộc, tối thiểu 32 byte (HS256). Không có giá trị mặc định.
        if (string.IsNullOrWhiteSpace(JwtSigningKey) || System.Text.Encoding.UTF8.GetByteCount(JwtSigningKey) < 32)
            throw new InvalidOperationException("Thiếu JWT_SIGNING_KEY hoặc ngắn hơn 32 ký tự. Điền vào file .env.");
        if (JwtSigningKey.StartsWith("change_this", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("JWT_SIGNING_KEY vẫn là giá trị mẫu của .env.example. Hãy đổi thành chuỗi ngẫu nhiên.");
    }
}
