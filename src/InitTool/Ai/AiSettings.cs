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
        var baseUrl = Clean(env.GetValue("AI_BASE_URL"));
        var model = Clean(env.GetValue("AI_MODEL"));
        if (baseUrl is not null && model is not null)
        {
            baseUrl = baseUrl.Replace("host.docker.internal", "localhost", StringComparison.OrdinalIgnoreCase);
            return new AiSettings(baseUrl, Clean(env.GetValue("AI_API_KEY")), model, ProviderOf(baseUrl));
        }

        var geminiKey = Clean(env.GetValue("GEMINI_API_KEY"));
        if (geminiKey is not null)
            return new AiSettings(GeminiOpenAiBase, geminiKey, Clean(env.GetValue("GEMINI_MODEL")) ?? "gemini-flash-lite-latest", "Google Gemini");

        return null;
    }

    /// <summary>
    /// Ollama tren may: cong 11434 VA may chu la localhost/127.0.0.1/::1/host.docker.internal/IP noi bo.
    /// Khong so chuoi "11434" (https://11434.example.com hay ?port=11434 la dich vu ngoai).
    /// </summary>
    public static bool IsLocalUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)) return false;
        if (uri.Port != 11434) return false;
        var host = uri.Host.Trim('[', ']').ToLowerInvariant();
        if (host is "localhost" or "host.docker.internal") return true;
        if (!System.Net.IPAddress.TryParse(host, out var ip)) return false;
        if (System.Net.IPAddress.IsLoopback(ip)) return true;
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6)
            return ip.IsIPv6SiteLocal || ip.IsIPv6LinkLocal || (ip.GetAddressBytes()[0] & 0xFE) == 0xFC;
        var b = ip.GetAddressBytes();
        return b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168);
    }

    private static string? Clean(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string ProviderOf(string url)
    {
        if (IsLocalUrl(url)) return "Ollama (chạy trên máy)";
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
