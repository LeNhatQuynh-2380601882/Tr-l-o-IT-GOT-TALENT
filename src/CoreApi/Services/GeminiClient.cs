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

    /// <summary>
    /// Function calling (BR11): khai báo các hàm NGƯỜI DÙNG ĐƯỢC GỌI, AI có thể yêu cầu gọi tối đa vài lượt;
    /// lõi tự chạy hàm qua <paramref name="invoke"/> (đã kiểm quyền) rồi gửi kết quả lại.
    /// Trả về văn bản cuối của AI (mong đợi JSON), null nếu lỗi.
    /// </summary>
    Task<string?> GenerateWithToolsAsync(string systemInstruction, string userPrompt, IReadOnlyList<AiTool> tools,
        Func<string, JsonObject, Task<JsonObject>> invoke, CancellationToken ct);
}

/// <summary>Khai báo 1 hàm cho AI: tên, mô tả, các tham số lọc (đều là chuỗi, đều không bắt buộc).</summary>
public sealed record AiTool(string Name, string Description, IReadOnlyList<string> Parameters);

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

    public const int MaxToolRounds = 3;

    public async Task<string?> GenerateWithToolsAsync(string systemInstruction, string userPrompt, IReadOnlyList<AiTool> tools,
        Func<string, JsonObject, Task<JsonObject>> invoke, CancellationToken ct)
    {
        if (!IsEnabled) return null;
        var url = $"https://generativelanguage.googleapis.com/v1beta/models/{Uri.EscapeDataString(_options.GeminiModel)}:generateContent";
        // Khai báo hàm theo định dạng functionDeclarations của Gemini; không có tham số người dùng (lấy từ token ở lõi)
        var declarations = new JsonArray();
        foreach (var t in tools)
        {
            var props = new JsonObject();
            foreach (var p in t.Parameters) props[p] = new JsonObject { ["type"] = "string", ["description"] = $"Lọc theo {p} (chứa chuỗi)" };
            var decl = new JsonObject { ["name"] = t.Name, ["description"] = t.Description };
            if (t.Parameters.Count > 0) decl["parameters"] = new JsonObject { ["type"] = "object", ["properties"] = props };
            declarations.Add(decl);
        }
        var contents = new JsonArray
        {
            new JsonObject { ["role"] = "user", ["parts"] = new JsonArray { new JsonObject { ["text"] = userPrompt } } }
        };
        try
        {
            for (var round = 0; round <= MaxToolRounds; round++)
            {
                var body = new JsonObject
                {
                    ["systemInstruction"] = new JsonObject { ["parts"] = new JsonArray { new JsonObject { ["text"] = systemInstruction } } },
                    ["contents"] = contents.DeepClone(),
                    ["generationConfig"] = new JsonObject { ["temperature"] = 0.2 },
                };
                // Hết lượt gọi hàm thì không khai báo tool nữa để buộc AI trả lời
                if (round < MaxToolRounds) body["tools"] = new JsonArray { new JsonObject { ["functionDeclarations"] = declarations.DeepClone() } };

                using var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(body) };
                req.Headers.Add("x-goog-api-key", _options.GeminiApiKey);
                using var res = await _http.SendAsync(req, ct);
                if (!res.IsSuccessStatusCode)
                {
                    _logger.LogWarning("Gemini (tools) trả mã {Status}", (int)res.StatusCode);
                    return null;
                }
                var json = await res.Content.ReadFromJsonAsync<JsonNode>(cancellationToken: ct);
                var parts = json?["candidates"]?[0]?["content"]?["parts"] as JsonArray;
                if (parts is null || parts.Count == 0) return null;

                var calls = parts.Select(p => p?["functionCall"]).Where(c => c is not null).ToList();
                if (calls.Count == 0)
                {
                    var text = string.Concat(parts.Select(p => p?["text"]?.GetValue<string>() ?? ""));
                    return string.IsNullOrWhiteSpace(text) ? null : StripFence(text);
                }

                contents.Add(new JsonObject { ["role"] = "model", ["parts"] = parts.DeepClone() });
                var responses = new JsonArray();
                foreach (var call in calls)
                {
                    var name = call!["name"]?.GetValue<string>() ?? "";
                    var args = call["args"] as JsonObject ?? new JsonObject();
                    var result = await invoke(name, (JsonObject)args.DeepClone());
                    responses.Add(new JsonObject { ["functionResponse"] = new JsonObject { ["name"] = name, ["response"] = result } });
                }
                contents.Add(new JsonObject { ["role"] = "user", ["parts"] = responses });
            }
            return null;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
        {
            _logger.LogWarning("Gọi Gemini (tools) thất bại: {Message}. Chuyển sang chế độ không AI.", ex.Message);
            return null;
        }
    }

    internal static string StripFence(string s)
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
