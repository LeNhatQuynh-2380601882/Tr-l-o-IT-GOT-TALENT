namespace CoreApi;

/// <summary>
/// Cấu hình đọc từ biến môi trường (.env -> docker compose). Bí mật KHÔNG có giá trị mặc định.
/// </summary>
public sealed class CoreOptions
{
    public string DbConnection { get; init; } = "";
    public string JwtSigningKey { get; init; } = "";
    /// <summary>JWT_SITE_KEYS: khóa ký riêng từng website (mã website -> khóa), chọn theo header kid. Khóa này không cấp được admin.</summary>
    public IReadOnlyDictionary<string, string> JwtSiteKeys { get; init; } = new Dictionary<string, string>();
    public string JwtIssuer { get; init; } = "web-chu";
    public string JwtAudience { get; init; } = "tro-ly-ai";
    public string[] AllowedOrigins { get; init; } = Array.Empty<string>();
    public string? GeminiApiKey { get; init; }
    public string GeminiModel { get; init; } = "";
    /// <summary>AI_BASE_URL/AI_API_KEY/AI_MODEL: nguồn AI chuẩn OpenAI (Groq, OpenRouter, Ollama, Gemini bản OpenAI...). Khóa có thể để trống (Ollama).</summary>
    public string? AiBaseUrl { get; init; }
    public string? AiApiKey { get; init; }
    public string AiModel { get; init; } = "";
    public string? SampleDataPath { get; init; }
    public bool SeedSampleData { get; init; }
    public string? SelfTestCsvPath { get; init; }
    /// <summary>BR04: chuỗi kết nối DB web chủ bằng TÀI KHOẢN CHỈ ĐỌC. Để trống => tắt dữ liệu sống.</summary>
    public string? HostDbConnection { get; init; }
    /// <summary>File JSON whitelist mẫu nạp khi seed (sample-data/host-demo/ham-du-lieu-song.json).</summary>
    public string? FunctionSeedPath { get; init; }

    public bool LiveDataEnabled => !string.IsNullOrWhiteSpace(HostDbConnection);

    public bool GeminiEnabled => !string.IsNullOrWhiteSpace(GeminiApiKey) && !string.IsNullOrWhiteSpace(GeminiModel);

    public bool AiCompatEnabled => !string.IsNullOrWhiteSpace(AiBaseUrl) && !string.IsNullOrWhiteSpace(AiModel);

    /// <summary>Tên nguồn AI đang dùng để báo cho người dùng cuối; null khi chạy ngoại tuyến.</summary>
    public string? AiProviderName
    {
        get
        {
            if (!AiCompatEnabled) return GeminiEnabled ? "Google Gemini" : null;
            var url = AiBaseUrl!.Trim();
            if (LocalAiUrl.IsLocal(url)) return "Ollama (chạy trên máy)";
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return "dịch vụ AI bên ngoài";
            var host = uri.Host.ToLowerInvariant();
            return host switch
            {
                "api.groq.com" => "Groq",
                "openrouter.ai" => "OpenRouter",
                "generativelanguage.googleapis.com" => "Google Gemini",
                _ => host,
            };
        }
    }

    /// <summary>AI chạy trên máy chủ nội bộ (Ollama): câu hỏi không rời khỏi máy.</summary>
    public bool AiRunsLocally => AiCompatEnabled && LocalAiUrl.IsLocal(AiBaseUrl);

    public static CoreOptions FromConfiguration(IConfiguration c)
    {
        var o = new CoreOptions
        {
            DbConnection = c["DB_CONNECTION"] ?? c.GetConnectionString("DefaultConnection") ?? "",
            JwtSigningKey = c["JWT_SIGNING_KEY"] ?? "",
            JwtSiteKeys = CoreApi.Auth.SiteKeyPolicy.Parse(c["JWT_SITE_KEYS"]),
            JwtIssuer = c["JWT_ISSUER"] ?? "web-chu",
            JwtAudience = c["JWT_AUDIENCE"] ?? "tro-ly-ai",
            AllowedOrigins = (c["ALLOWED_ORIGINS"] ?? "")
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            GeminiApiKey = c["GEMINI_API_KEY"],
            GeminiModel = c["GEMINI_MODEL"] ?? "",
            AiBaseUrl = c["AI_BASE_URL"],
            AiApiKey = c["AI_API_KEY"],
            AiModel = c["AI_MODEL"] ?? "",
            SampleDataPath = c["SAMPLE_DATA_PATH"],
            SeedSampleData = string.Equals(c["SEED_SAMPLE_DATA"], "true", StringComparison.OrdinalIgnoreCase),
            SelfTestCsvPath = c["SELF_TEST_CSV"],
            HostDbConnection = c["HOST_DB_CONNECTION"],
            FunctionSeedPath = c["FUNCTION_SEED_JSON"],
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
        // Khóa website: mã không rỗng, khóa >= 32 byte (mã trùng đã bị chặn khi phân tích JWT_SITE_KEYS).
        foreach (var (id, key) in JwtSiteKeys)
        {
            if (string.IsNullOrWhiteSpace(id))
                throw new InvalidOperationException("JWT_SITE_KEYS có mã website rỗng.");
            if (System.Text.Encoding.UTF8.GetByteCount(key) < CoreApi.Auth.SiteKeyPolicy.MinKeyBytes)
                throw new InvalidOperationException($"JWT_SITE_KEYS: khóa của website '{id}' ngắn hơn 32 ký tự.");
        }
    }
}
