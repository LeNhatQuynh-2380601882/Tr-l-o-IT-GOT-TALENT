using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace CoreApi.Services;

/// <summary>
/// Cổng ra Gemini. BR09: chỉ nhận chuỗi prompt đã ghép từ câu hỏi (đã che PII) + đoạn tài liệu đã lọc quyền.
/// Interface tách riêng để test thay bằng bản giả (không gọi mạng).
/// </summary>
public interface IAiClient
{
    bool IsEnabled { get; }
    /// <summary>Gửi prompt, nhận JSON (responseMimeType application/json). Trả null nếu lỗi.</summary>
    Task<JsonNode?> GenerateJsonAsync(string systemInstruction, string userPrompt, CancellationToken ct);
}

public sealed class GeminiClient : IAiClient
{
    private readonly HttpClient _http;
    private readonly CoreOptions _options;
    private readonly ILogger<GeminiClient> _logger;

    public GeminiClient(HttpClient http, CoreOptions options, ILogger<GeminiClient> logger)
    {
        _http = http;
        _options = options;
        _logger = logger;
        _http.Timeout = TimeSpan.FromSeconds(25);
    }

    public bool IsEnabled => _options.GeminiEnabled;

    public async Task<JsonNode?> GenerateJsonAsync(string systemInstruction, string userPrompt, CancellationToken ct)
    {
        if (!IsEnabled) return null;
        // Model đọc từ biến môi trường GEMINI_MODEL; key đi qua header, không nằm trong URL/log
        var url = $"https://generativelanguage.googleapis.com/v1beta/models/{Uri.EscapeDataString(_options.GeminiModel)}:generateContent";
        var body = new
        {
            systemInstruction = new { parts = new[] { new { text = systemInstruction } } },
            contents = new[] { new { role = "user", parts = new[] { new { text = userPrompt } } } },
            generationConfig = new { temperature = 0.2, responseMimeType = "application/json" }
        };
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(body) };
            req.Headers.Add("x-goog-api-key", _options.GeminiApiKey);
            using var res = await _http.SendAsync(req, ct);
            if (!res.IsSuccessStatusCode)
            {
                _logger.LogWarning("Gemini trả mã {Status}", (int)res.StatusCode);
                return null;
            }
            var json = await res.Content.ReadFromJsonAsync<JsonNode>(cancellationToken: ct);
            var text = json?["candidates"]?[0]?["content"]?["parts"]?[0]?["text"]?.GetValue<string>();
            return string.IsNullOrWhiteSpace(text) ? null : JsonNode.Parse(StripFence(text));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
        {
            _logger.LogWarning("Gọi Gemini thất bại: {Message}. Chuyển sang chế độ không AI.", ex.Message);
            return null;
        }
    }

    private static string StripFence(string s)
    {
        s = s.Trim();
        if (s.StartsWith("```"))
        {
            var first = s.IndexOf('\n');
            var last = s.LastIndexOf("```", StringComparison.Ordinal);
            if (first > 0 && last > first) s = s[(first + 1)..last];
        }
        return s.Trim();
    }
}
