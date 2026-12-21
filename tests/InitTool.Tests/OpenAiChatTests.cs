using System.Net;
using System.Text;
using InitTool.Ai;

namespace InitTool.Tests;

public class OpenAiChatTests
{
    private sealed class FakeHandler(Func<HttpRequestMessage, string?, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<(HttpRequestMessage Req, string? Body)> Seen { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
            Seen.Add((request, body));
            return respond(request, body);
        }
    }

    private static HttpResponseMessage Ok(string content) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(
            System.Text.Json.JsonSerializer.Serialize(new { choices = new[] { new { message = new { content } } } }),
            Encoding.UTF8, "application/json"),
    };

    private static readonly AiSettings Settings = new("https://example.test/v1/", "khoa-bi-mat", "m", "example.test");

    [Fact]
    public async Task Returns_content_and_sends_bearer_header_not_in_url()
    {
        var handler = new FakeHandler((_, _) => Ok("{\"a\":1}"));
        var ai = new OpenAiChat(new HttpClient(handler), Settings);

        var reply = await ai.CompleteJsonAsync("sys", "usr", CancellationToken.None);

        Assert.Equal("{\"a\":1}", reply);
        var (req, body) = Assert.Single(handler.Seen);
        Assert.Equal("https://example.test/v1/chat/completions", req.RequestUri!.ToString());
        Assert.Equal("Bearer khoa-bi-mat", req.Headers.Authorization!.ToString());
        Assert.DoesNotContain("khoa-bi-mat", req.RequestUri.ToString());
        Assert.Contains("json_object", body);
    }

    [Fact]
    public async Task Retries_without_response_format_on_400()
    {
        var handler = new FakeHandler((_, body) =>
            body!.Contains("response_format") ? new HttpResponseMessage(HttpStatusCode.BadRequest) : Ok("{}"));
        var ai = new OpenAiChat(new HttpClient(handler), Settings);

        Assert.Equal("{}", await ai.CompleteJsonAsync("s", "u", CancellationToken.None));
        Assert.Equal(2, handler.Seen.Count);
        Assert.DoesNotContain("response_format", handler.Seen[1].Body);
    }

    [Fact]
    public async Task Server_error_and_network_error_return_null()
    {
        var err = new OpenAiChat(new HttpClient(new FakeHandler((_, _) => new HttpResponseMessage(HttpStatusCode.InternalServerError))), Settings);
        Assert.Null(await err.CompleteJsonAsync("s", "u", CancellationToken.None));

        var boom = new OpenAiChat(new HttpClient(new FakeHandler((_, _) => throw new HttpRequestException("down"))), Settings);
        Assert.Null(await boom.CompleteJsonAsync("s", "u", CancellationToken.None));
    }

    [Fact]
    public async Task No_authorization_header_when_no_key()
    {
        var handler = new FakeHandler((_, _) => Ok("{}"));
        var ai = new OpenAiChat(new HttpClient(handler), Settings with { ApiKey = null });
        await ai.CompleteJsonAsync("s", "u", CancellationToken.None);
        Assert.Null(handler.Seen[0].Req.Headers.Authorization);
    }
}
