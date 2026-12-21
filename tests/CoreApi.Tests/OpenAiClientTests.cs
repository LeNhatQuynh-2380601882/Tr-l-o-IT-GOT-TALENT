using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using CoreApi;
using CoreApi.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace CoreApi.Tests;

/// <summary>OpenAiCompatibleClient: không cần DB, HttpClient chạy trên handler giả.</summary>
public class OpenAiClientTests
{
    private sealed record Recorded(HttpRequestMessage Request, JsonNode? Body);

    private sealed class FakeHandler : HttpMessageHandler
    {
        private readonly Queue<Func<HttpResponseMessage>> _replies = new();
        public List<Recorded> Requests { get; } = new();

        public FakeHandler Reply(HttpStatusCode status, string body)
        {
            _replies.Enqueue(() => new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
            return this;
        }

        public FakeHandler Throw(Exception ex)
        {
            _replies.Enqueue(() => throw ex);
            return this;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var text = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Add(new Recorded(request, text is null ? null : JsonNode.Parse(text)));
            return _replies.Dequeue()();
        }
    }

    private static OpenAiCompatibleClient Make(FakeHandler handler, string baseUrl = "https://api.example.test/v1/", string? key = "k")
    {
        var options = new CoreOptions { AiBaseUrl = baseUrl, AiApiKey = key, AiModel = "m1" };
        return new OpenAiCompatibleClient(new HttpClient(handler), options, NullLogger<OpenAiCompatibleClient>.Instance);
    }

    private static string Content(string content) =>
        new JsonObject { ["choices"] = new JsonArray { new JsonObject { ["message"] = new JsonObject { ["content"] = content } } } }.ToJsonString();

    private static string ToolCall(string id, string name, string args) =>
        new JsonObject
        {
            ["choices"] = new JsonArray
            {
                new JsonObject
                {
                    ["message"] = new JsonObject
                    {
                        ["role"] = "assistant",
                        ["content"] = null,
                        ["tool_calls"] = new JsonArray
                        {
                            new JsonObject
                            {
                                ["id"] = id, ["type"] = "function",
                                ["function"] = new JsonObject { ["name"] = name, ["arguments"] = args }
                            }
                        }
                    }
                }
            }
        }.ToJsonString();

    [Fact]
    public void IsEnabled_needs_base_url_and_model()
    {
        Assert.True(new CoreOptions { AiBaseUrl = "http://x/v1", AiModel = "m" }.AiCompatEnabled);
        Assert.False(new CoreOptions { AiBaseUrl = "http://x/v1", AiModel = "" }.AiCompatEnabled);
        Assert.False(new CoreOptions { AiBaseUrl = " ", AiModel = "m" }.AiCompatEnabled);
    }

    [Fact]
    public async Task Json_reply_is_parsed()
    {
        var h = new FakeHandler().Reply(HttpStatusCode.OK, Content("{\"a\":1}"));
        var result = await Make(h).GenerateJsonAsync("sys", "usr", CancellationToken.None);

        Assert.Equal(1, result!["a"]!.GetValue<int>());
        var r = Assert.Single(h.Requests);
        Assert.Equal("https://api.example.test/v1/chat/completions", r.Request.RequestUri!.ToString());
        Assert.Equal("Bearer k", r.Request.Headers.Authorization!.ToString());
        Assert.Equal("m1", r.Body!["model"]!.GetValue<string>());
        Assert.Equal("json_object", r.Body["response_format"]!["type"]!.GetValue<string>());
        var msgs = r.Body["messages"]!.AsArray();
        Assert.Equal(2, msgs.Count);
        Assert.Equal("system", msgs[0]!["role"]!.GetValue<string>());
        Assert.Equal("sys", msgs[0]!["content"]!.GetValue<string>());
        Assert.Equal("user", msgs[1]!["role"]!.GetValue<string>());
        Assert.Equal("usr", msgs[1]!["content"]!.GetValue<string>());
    }

    [Fact]
    public async Task Fenced_json_is_parsed()
    {
        var h = new FakeHandler().Reply(HttpStatusCode.OK, Content("```json\n{\"a\":2}\n```"));
        var result = await Make(h).GenerateJsonAsync("s", "u", CancellationToken.None);
        Assert.Equal(2, result!["a"]!.GetValue<int>());
    }

    [Fact]
    public async Task Retries_without_response_format_on_400()
    {
        var h = new FakeHandler().Reply(HttpStatusCode.BadRequest, "{\"error\":\"response_format unsupported\"}")
            .Reply(HttpStatusCode.OK, Content("{\"a\":3}"));
        var result = await Make(h).GenerateJsonAsync("s", "u", CancellationToken.None);

        Assert.Equal(3, result!["a"]!.GetValue<int>());
        Assert.Equal(2, h.Requests.Count);
        Assert.NotNull(h.Requests[0].Body!["response_format"]);
        Assert.Null(h.Requests[1].Body!["response_format"]);
    }

    [Fact]
    public async Task No_key_sends_no_authorization_header()
    {
        var h = new FakeHandler().Reply(HttpStatusCode.OK, Content("{\"a\":1}"));
        await Make(h, "http://host.docker.internal:11434/v1", key: null).GenerateJsonAsync("s", "u", CancellationToken.None);
        Assert.Null(Assert.Single(h.Requests).Request.Headers.Authorization);
    }

    [Fact]
    public async Task Tool_loop_echoes_only_role_content_tool_calls()
    {
        // Nhà cung cấp trả thêm trường lạ (reasoning, refusal, annotations...) => không gửi lại nguyên văn
        var reply = JsonNode.Parse(ToolCall("c1", "f", "{}"))!;
        var msg = reply["choices"]![0]!["message"]!.AsObject();
        msg["reasoning_content"] = "suy nghi noi bo";
        msg["refusal"] = null;
        msg["annotations"] = new JsonArray();
        var h = new FakeHandler().Reply(HttpStatusCode.OK, reply.ToJsonString()).Reply(HttpStatusCode.OK, Content("ok"));
        var tools = new[] { new AiTool("f", "mo ta", new[] { "x" }) };

        await Make(h).GenerateWithToolsAsync("s", "u", tools, (_, _) => Task.FromResult(new JsonObject()), CancellationToken.None);

        var echoed = h.Requests[1].Body!["messages"]!.AsArray().Single(m => m!["role"]!.GetValue<string>() == "assistant")!.AsObject();
        Assert.Equal(new[] { "content", "role", "tool_calls" }, echoed.Select(p => p.Key).OrderBy(k => k, StringComparer.Ordinal));
        Assert.Equal("c1", echoed["tool_calls"]![0]!["id"]!.GetValue<string>());
    }

    [Fact]
    public async Task Tool_call_round_trip()
    {
        var h = new FakeHandler().Reply(HttpStatusCode.OK, ToolCall("c1", "f", "{\"x\":\"1\"}"))
            .Reply(HttpStatusCode.OK, Content("ok"));
        var calls = new List<(string Name, JsonObject Args)>();
        var tools = new[] { new AiTool("f", "mo ta", new[] { "x" }) };

        var text = await Make(h).GenerateWithToolsAsync("s", "u", tools, (n, a) =>
        {
            calls.Add((n, a));
            return Task.FromResult(new JsonObject { ["rows"] = 1 });
        }, CancellationToken.None);

        Assert.Equal("ok", text);
        var call = Assert.Single(calls);
        Assert.Equal("f", call.Name);
        Assert.Equal("1", call.Args["x"]!.GetValue<string>());

        var first = h.Requests[0].Body!;
        var fn = first["tools"]![0]!;
        Assert.Equal("function", fn["type"]!.GetValue<string>());
        Assert.Equal("f", fn["function"]!["name"]!.GetValue<string>());
        Assert.Equal("object", fn["function"]!["parameters"]!["type"]!.GetValue<string>());
        Assert.Equal("string", fn["function"]!["parameters"]!["properties"]!["x"]!["type"]!.GetValue<string>());

        var msgs = h.Requests[1].Body!["messages"]!.AsArray();
        var toolMsg = msgs.Last()!;
        Assert.Equal("tool", toolMsg["role"]!.GetValue<string>());
        Assert.Equal("c1", toolMsg["tool_call_id"]!.GetValue<string>());
        Assert.Contains("assistant", msgs.Select(m => m!["role"]!.GetValue<string>()));
    }

    [Fact]
    public async Task Stops_offering_tools_after_3_rounds()
    {
        var h = new FakeHandler();
        for (var i = 0; i < 3; i++) h.Reply(HttpStatusCode.OK, ToolCall($"c{i}", "f", "{}"));
        h.Reply(HttpStatusCode.OK, Content("done"));
        var tools = new[] { new AiTool("f", "d", Array.Empty<string>()) };

        var text = await Make(h).GenerateWithToolsAsync("s", "u", tools, (_, _) => Task.FromResult(new JsonObject()), CancellationToken.None);

        Assert.Equal("done", text);
        Assert.Equal(4, h.Requests.Count);
        for (var i = 0; i < 3; i++) Assert.NotNull(h.Requests[i].Body!["tools"]);
        Assert.Null(h.Requests[3].Body!["tools"]);
    }

    [Theory]
    [InlineData("429")]
    [InlineData("500")]
    [InlineData("timeout")]
    [InlineData("notjson")]
    public async Task Errors_return_null(string kind)
    {
        var h = new FakeHandler();
        switch (kind)
        {
            case "429": h.Reply((HttpStatusCode)429, "{}"); break;
            case "500": h.Reply(HttpStatusCode.InternalServerError, "{}"); break;
            case "timeout": h.Throw(new TaskCanceledException("timeout")); break;
            default: h.Reply(HttpStatusCode.OK, "<html>not json</html>"); break;
        }
        var client = Make(h);
        Assert.Null(await client.GenerateJsonAsync("s", "u", CancellationToken.None));

        var h2 = new FakeHandler();
        switch (kind)
        {
            case "429": h2.Reply((HttpStatusCode)429, "{}"); break;
            case "500": h2.Reply(HttpStatusCode.InternalServerError, "{}"); break;
            case "timeout": h2.Throw(new TaskCanceledException("timeout")); break;
            default: h2.Reply(HttpStatusCode.OK, "<html>not json</html>"); break;
        }
        var tools = new[] { new AiTool("f", "d", Array.Empty<string>()) };
        Assert.Null(await Make(h2).GenerateWithToolsAsync("s", "u", tools, (_, _) => Task.FromResult(new JsonObject()), CancellationToken.None));
    }

    private static CoreOptions Opts(params (string, string)[] kv)
    {
        var d = new Dictionary<string, string?>
        {
            ["DB_CONNECTION"] = "Host=x;Database=x",
            ["JWT_SIGNING_KEY"] = new string('k', 40),
        };
        foreach (var (k, v) in kv) d[k] = v;
        return CoreOptions.FromConfiguration(new Microsoft.Extensions.Configuration.ConfigurationBuilder().AddInMemoryCollection(d).Build());
    }

    [Fact]
    public void Options_prefer_ai_compat_over_gemini()
    {
        var o = Opts(("AI_BASE_URL", "https://api.groq.com/openai/v1"), ("AI_MODEL", "llama-3.3-70b"),
            ("GEMINI_API_KEY", "g"), ("GEMINI_MODEL", "gemini-x"));
        Assert.True(o.AiCompatEnabled);
        Assert.Equal("Groq", o.AiProviderName);
        Assert.False(o.AiRunsLocally);
    }

    [Fact]
    public void Options_legacy_gemini_only()
    {
        var o = Opts(("GEMINI_API_KEY", "g"), ("GEMINI_MODEL", "gemini-x"));
        Assert.False(o.AiCompatEnabled);
        Assert.True(o.GeminiEnabled);
        Assert.Equal("Google Gemini", o.AiProviderName);
    }

    [Fact]
    public void Options_provider_names_by_host()
    {
        Assert.Equal("OpenRouter", Opts(("AI_BASE_URL", "https://openrouter.ai/api/v1"), ("AI_MODEL", "m")).AiProviderName);
        Assert.Equal("Google Gemini", Opts(("AI_BASE_URL", "https://generativelanguage.googleapis.com/v1beta/openai/"), ("AI_MODEL", "m")).AiProviderName);
        Assert.Equal("example.org", Opts(("AI_BASE_URL", "https://example.org/v1"), ("AI_MODEL", "m")).AiProviderName);
        var local = Opts(("AI_BASE_URL", "http://host.docker.internal:11434/v1"), ("AI_MODEL", "m"));
        Assert.Equal("Ollama (chạy trên máy)", local.AiProviderName);
        Assert.True(local.AiRunsLocally);
    }

    [Theory] // Ollama chỉ "trên máy" khi cổng 11434 VÀ máy chủ là máy này / mạng nội bộ
    [InlineData("http://localhost:11434/v1", true)]
    [InlineData("http://127.0.0.1:11434/v1", true)]
    [InlineData("http://[::1]:11434/v1", true)]
    [InlineData("http://host.docker.internal:11434/v1", true)]
    [InlineData("http://192.168.1.20:11434/v1", true)]
    [InlineData("http://10.0.0.5:11434/v1", true)]
    [InlineData("http://172.20.0.3:11434/v1", true)]
    [InlineData("https://api.example.com:11434/v1", false)]
    [InlineData("https://ai.example.com/v1?port=11434", false)]
    [InlineData("https://11434.example.com/v1", false)]
    [InlineData("http://8.8.8.8:11434/v1", false)]
    [InlineData("http://172.32.0.1:11434/v1", false)]
    [InlineData("http://localhost:8080/v1", false)]
    public void Options_local_ai_needs_port_11434_and_local_host(string url, bool local)
    {
        var o = Opts(("AI_BASE_URL", url), ("AI_MODEL", "m"));
        Assert.Equal(local, o.AiRunsLocally);
        Assert.Equal(local, o.AiProviderName == "Ollama (chạy trên máy)");
    }

    [Fact]
    public void Options_malformed_url_does_not_leak()
    {
        var name = Opts(("AI_BASE_URL", "not a url key=abc"), ("AI_MODEL", "m")).AiProviderName;
        Assert.Equal("dịch vụ AI bên ngoài", name);
        Assert.DoesNotContain("abc", name);
    }

    [Fact]
    public void Options_offline_has_no_provider()
    {
        Assert.Null(Opts().AiProviderName);
    }
}
