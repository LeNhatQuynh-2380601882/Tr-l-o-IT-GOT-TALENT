using InitTool.Env;

namespace InitTool.Ai;

public sealed record AiSettings(string BaseUrl, string? ApiKey, string Model, string ProviderName)
{
    public const string GeminiOpenAiBase = "https://generativelanguage.googleapis.com/v1beta/openai/";

    /// <summary>
    /// Uu tien AI_BASE_URL/AI_MODEL/AI_API_KEY; neu chi co GEMINI_API_KEY thi dung dia chi OpenAI cua Gemini.
    /// init chay tren may nen host.docker.internal (dia chi trong container) doi thanh localhost.
    /// </summary>
    public static AiSettings? FromEnv(EnvFile env)
    {
        var baseUrl = Clean(env.Get("AI_BASE_URL"));
        var model = Clean(env.Get("AI_MODEL"));
        if (baseUrl is not null && model is not null)
        {
            baseUrl = baseUrl.Replace("host.docker.internal", "localhost", StringComparison.OrdinalIgnoreCase);
            return new AiSettings(baseUrl, Clean(env.Get("AI_API_KEY")), model, ProviderOf(baseUrl));
        }

        var geminiKey = Clean(env.Get("GEMINI_API_KEY"));
        if (geminiKey is not null)
            return new AiSettings(GeminiOpenAiBase, geminiKey, Clean(env.Get("GEMINI_MODEL")) ?? "gemini-2.5-flash", "Google Gemini");

        return null;
    }

    private static string? Clean(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string ProviderOf(string url)
    {
        if (url.Contains("11434")) return "Ollama (chạy trên máy)";
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return "dịch vụ AI bên ngoài";
        return uri.Host.ToLowerInvariant() switch
        {
            "api.groq.com" => "Groq",
            "openrouter.ai" => "OpenRouter",
            "generativelanguage.googleapis.com" => "Google Gemini",
            var host => host,
        };
    }
}
