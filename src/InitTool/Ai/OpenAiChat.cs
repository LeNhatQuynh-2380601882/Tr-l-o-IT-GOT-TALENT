using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace InitTool.Ai;

/// <summary>Goi POST {BaseUrl}/chat/completions theo chuan OpenAI. Khoa chi nam trong header Authorization, khong in ra.</summary>
public sealed class OpenAiChat(HttpClient http, AiSettings settings) : IChatAi
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(90);

    public async Task<string?> CompleteJsonAsync(string system, string user, CancellationToken ct)
    {
        var body = new JsonObject
        {
            ["model"] = settings.Model,
            ["temperature"] = 0.2,
            ["messages"] = new JsonArray
            {
                new JsonObject { ["role"] = "system", ["content"] = system },
                new JsonObject { ["role"] = "user", ["content"] = user },
            },
            ["response_format"] = new JsonObject { ["type"] = "json_object" },
        };

        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(Timeout);

            var (status, json) = await SendOnceAsync(body, cts.Token);
            if (status == HttpStatusCode.BadRequest)
            {
                // mot so nha cung cap/model khong ho tro response_format: thu lai khong co
                body.Remove("response_format");
                (status, json) = await SendOnceAsync(body, cts.Token);
            }
            if ((int)status is < 200 or > 299) return null;

            var text = json?["choices"]?[0]?["message"]?["content"]?.GetValue<string>();
            return string.IsNullOrWhiteSpace(text) ? null : text;
        }
        catch (Exception e) when (!ct.IsCancellationRequested
                                   && e is HttpRequestException or JsonException or InvalidOperationException or OperationCanceledException)
        {
            return null;
        }
    }

    private async Task<(HttpStatusCode Status, JsonNode? Json)> SendOnceAsync(JsonObject body, CancellationToken ct)
    {
        var url = settings.BaseUrl.TrimEnd('/') + "/chat/completions";
        using var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(body) };
        if (!string.IsNullOrWhiteSpace(settings.ApiKey))
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", settings.ApiKey);
        using var res = await http.SendAsync(req, ct);
        if (!res.IsSuccessStatusCode) return (res.StatusCode, null);
        return (res.StatusCode, await res.Content.ReadFromJsonAsync<JsonNode>(cancellationToken: ct));
    }
}
