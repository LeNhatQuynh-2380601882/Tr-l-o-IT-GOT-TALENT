using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace CoreApi.Services;

/// <summary>
/// Cổng ra AI theo chuẩn OpenAI (POST {AI_BASE_URL}/chat/completions): Groq, OpenRouter, Ollama, Gemini bản OpenAI...
/// BR09 như GeminiClient: chỉ nhận prompt đã che PII + đoạn tài liệu đã lọc quyền. Mọi lỗi => null (chế độ không AI).
/// </summary>
public sealed class OpenAiCompatibleClient : IAiClient
{
    private readonly HttpClient _http;
    private readonly CoreOptions _options;
    private readonly ILogger<OpenAiCompatibleClient> _logger;

    public OpenAiCompatibleClient(HttpClient http, CoreOptions options, ILogger<OpenAiCompatibleClient> logger)
    {
        _http = http;
        _options = options;
        _logger = logger;
    }

    public bool IsEnabled => _options.AiCompatEnabled;

    // Ollama chạy model cục bộ nên chậm hơn nhà cung cấp mạng
    private TimeSpan Timeout => TimeSpan.FromSeconds(LocalAiUrl.IsLocal(_options.AiBaseUrl) ? 90 : 25);

    public async Task<JsonNode?> GenerateJsonAsync(string systemInstruction, string userPrompt, CancellationToken ct)
    {
        if (!IsEnabled) return null;
        try
        {
            var messages = new JsonArray
            {
                new JsonObject { ["role"] = "system", ["content"] = systemInstruction },
                new JsonObject { ["role"] = "user", ["content"] = userPrompt },
            };
            var body = NewBody(messages);
            body["response_format"] = new JsonObject { ["type"] = "json_object" };
            var json = await PostAsync(body, ct, retryWithoutResponseFormat: true);
            var text = json?["choices"]?[0]?["message"]?["content"]?.GetValue<string>();
            return string.IsNullOrWhiteSpace(text) ? null : JsonNode.Parse(GeminiClient.StripFence(text));
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            _logger.LogWarning("Gọi AI (OpenAI) thất bại: {Message}. Chuyển sang chế độ không AI.", ex.Message);
            return null;
        }
    }

    public async Task<string?> GenerateWithToolsAsync(string systemInstruction, string userPrompt, IReadOnlyList<AiTool> tools,
        Func<string, JsonObject, Task<JsonObject>> invoke, CancellationToken ct)
    {
        if (!IsEnabled) return null;
        var declarations = new JsonArray();
        foreach (var t in tools)
        {
            var props = new JsonObject();
            foreach (var p in t.Parameters) props[p] = new JsonObject { ["type"] = "string", ["description"] = $"Lọc theo {p} (chứa chuỗi)" };
            declarations.Add(new JsonObject
            {
                ["type"] = "function",
                ["function"] = new JsonObject
                {
                    ["name"] = t.Name,
                    ["description"] = t.Description,
                    ["parameters"] = new JsonObject { ["type"] = "object", ["properties"] = props },
                }
            });
        }
        var messages = new JsonArray
        {
            new JsonObject { ["role"] = "system", ["content"] = systemInstruction },
            new JsonObject { ["role"] = "user", ["content"] = userPrompt },
        };
        try
        {
            for (var round = 0; round <= GeminiClient.MaxToolRounds; round++)
            {
                var body = NewBody(messages.DeepClone().AsArray());
                // Hết lượt gọi hàm thì không khai báo tool nữa để buộc AI trả lời
                if (round < GeminiClient.MaxToolRounds && declarations.Count > 0) body["tools"] = declarations.DeepClone();

                var json = await PostAsync(body, ct, retryWithoutResponseFormat: false);
                var message = json?["choices"]?[0]?["message"] as JsonObject;
                if (message is null) return null;

                var calls = message["tool_calls"] as JsonArray;
                if (calls is null || calls.Count == 0)
                {
                    var text = message["content"]?.GetValue<string>();
                    return string.IsNullOrWhiteSpace(text) ? null : GeminiClient.StripFence(text);
                }

                // Chỉ gửi lại role/content/tool_calls: trường riêng của nhà cung cấp (reasoning, refusal...) có thể bị từ chối
                messages.Add(new JsonObject
                {
                    ["role"] = "assistant",
                    ["content"] = message["content"]?.DeepClone(),
                    ["tool_calls"] = calls.DeepClone(),
                });
                foreach (var call in calls)
                {
                    var id = call?["id"]?.GetValue<string>() ?? "";
                    var name = call?["function"]?["name"]?.GetValue<string>() ?? "";
                    var result = await invoke(name, ParseArguments(call?["function"]?["arguments"]));
                    messages.Add(new JsonObject { ["role"] = "tool", ["tool_call_id"] = id, ["content"] = result.ToJsonString() });
                }
            }
            return null;
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            _logger.LogWarning("Gọi AI (OpenAI, tools) thất bại: {Message}. Chuyển sang chế độ không AI.", ex.Message);
            return null;
        }
    }

    private JsonObject NewBody(JsonArray messages) => new()
    {
        ["model"] = _options.AiModel,
        ["temperature"] = 0.2,
        ["messages"] = messages,
    };

    /// <summary>Gửi 1 yêu cầu; trả null nếu mã HTTP lỗi. Một số nhà cung cấp/model không hỗ trợ response_format: 400 => thử lại không có.</summary>
    private async Task<JsonNode?> PostAsync(JsonObject body, CancellationToken ct, bool retryWithoutResponseFormat)
    {
        var (status, json) = await SendOnceAsync(body, ct);
        if (status == HttpStatusCode.BadRequest && retryWithoutResponseFormat && body.ContainsKey("response_format"))
        {
            _logger.LogWarning("AI (OpenAI) trả 400, thử lại không có response_format");
            body.Remove("response_format");
            (status, json) = await SendOnceAsync(body, ct);
        }
        if ((int)status is < 200 or > 299)
        {
            _logger.LogWarning("AI (OpenAI) trả mã {Status}", (int)status);
            return null;
        }
        return json;
    }

    private async Task<(HttpStatusCode Status, JsonNode? Json)> SendOnceAsync(JsonObject body, CancellationToken ct)
    {
        // Hạn chờ áp từng yêu cầu (không đặt HttpClient.Timeout vì client dùng chung)
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(Timeout);
        var url = (_options.AiBaseUrl ?? "").TrimEnd('/') + "/chat/completions";
        using var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(body) };
        // Khóa đi qua header, không nằm trong URL/log; Ollama không cần khóa
        if (!string.IsNullOrWhiteSpace(_options.AiApiKey))
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.AiApiKey);
        using var res = await _http.SendAsync(req, cts.Token);
        if (!res.IsSuccessStatusCode) return (res.StatusCode, null);
        var json = await res.Content.ReadFromJsonAsync<JsonNode>(cancellationToken: cts.Token);
        return (res.StatusCode, json);
    }

    /// <summary>OpenAI trả arguments là CHUỖI JSON; hỏng/trống thì coi như không có tham số.</summary>
    private static JsonObject ParseArguments(JsonNode? arguments)
    {
        try
        {
            var raw = arguments is JsonValue v && v.TryGetValue<string>(out var s) ? s : arguments?.ToJsonString();
            return string.IsNullOrWhiteSpace(raw) ? new JsonObject() : JsonNode.Parse(raw) as JsonObject ?? new JsonObject();
        }
        catch (JsonException)
        {
            return new JsonObject();
        }
    }

    private static bool IsExpected(Exception ex) =>
        ex is HttpRequestException or OperationCanceledException or JsonException or InvalidOperationException;
}
