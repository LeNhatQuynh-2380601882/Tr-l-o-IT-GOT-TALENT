using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Text;
using System.Text.Json;
using InitTool.Core;

namespace InitTool.Tests;

public class CoreAdminClientTests
{
    private const string Key = "main-key-main-key-main-key-main-key-0123";
    private const string Url = "http://localhost:5080";

    /// <summary>May chu gia: ghi lai request, tra loi theo ham do test cung cap.</summary>
    private sealed class FakeHandler(Func<HttpRequestMessage, string, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<(HttpMethod Method, string Url, string? Auth, string Body)> Requests { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            Requests.Add((request.Method, request.RequestUri!.ToString(), request.Headers.Authorization?.ToString(), body));
            return respond(request, body);
        }
    }

    private static HttpResponseMessage Json(HttpStatusCode code, string json)
        => new(code) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static CoreAdminClient Client(FakeHandler h) => new(new HttpClient(h), Url, Key, "web-chu", "tro-ly-ai");

    [Fact]
    public void Admin_token_has_no_kid_and_admin_role()
    {
        var link = Client(new FakeHandler((_, _) => Json(HttpStatusCode.OK, "{}"))).AdminLink(TimeSpan.FromHours(8));

        Assert.StartsWith(Url + "/ai-admin/index.html#token=", link);
        var token = new JwtSecurityTokenHandler().ReadJwtToken(link[(link.IndexOf("#token=", StringComparison.Ordinal) + 7)..]);
        Assert.False(token.Header.ContainsKey("kid"));
        Assert.Equal("HS256", token.Header.Alg);
        Assert.Equal("admin", token.Claims.First(c => c.Type == "role").Value);
        Assert.Equal("init-tool", token.Claims.First(c => c.Type == "sub").Value);
        Assert.Equal("web-chu", token.Issuer);
        Assert.Contains("tro-ly-ai", token.Audiences);
        var life = long.Parse(token.Claims.First(c => c.Type == "exp").Value) - long.Parse(token.Claims.First(c => c.Type == "iat").Value);
        Assert.Equal(8 * 3600, life);
    }

    [Fact]
    public void Admin_token_signature_verifies_with_main_key()
    {
        var link = Client(new FakeHandler((_, _) => Json(HttpStatusCode.OK, "{}"))).AdminLink(TimeSpan.FromMinutes(5));
        var jwt = link[(link.IndexOf("#token=", StringComparison.Ordinal) + 7)..];

        new JwtSecurityTokenHandler().ValidateToken(jwt, new Microsoft.IdentityModel.Tokens.TokenValidationParameters
        {
            ValidIssuer = "web-chu", ValidAudience = "tro-ly-ai",
            IssuerSigningKey = new Microsoft.IdentityModel.Tokens.SymmetricSecurityKey(Encoding.UTF8.GetBytes(Key)),
        }, out _);
    }

    [Fact]
    public async Task EnsureDepartments_posts_each_and_tolerates_existing()
    {
        // 2 kieu "da co" cua loi: 409 va 400 kem thong diep (tieng Viet bi escape \uXXXX nhu WriteAsJsonAsync)
        var h = new FakeHandler((_, body) =>
        {
            using var doc = JsonDocument.Parse(body);
            return doc.RootElement.GetProperty("code").GetString() switch
            {
                "ky-thuat" => Json(HttpStatusCode.OK, """{"code":"ky-thuat","name":"Ky thuat"}"""),
                "kinh-doanh" => Json(HttpStatusCode.BadRequest, "{\"error\":\"Ph\\u00F2ng ban \\u0111\\u00E3 c\\u00F3.\",\"rule\":null}"),
                _ => Json(HttpStatusCode.Conflict, "{\"error\":\"Phong ban da co.\"}"),
            };
        });

        var existing = await Client(h).EnsureDepartmentsAsync(new[] { ("ky-thuat", "Ky thuat"), ("kinh-doanh", "Kinh doanh"), ("nhan-su", "Nhan su") }, default);

        // phong ban da co tu truoc => tra ve de CLI canh bao dung chung tai lieu noi bo
        Assert.Equal(new[] { "kinh-doanh", "nhan-su" }, existing);
        Assert.Equal(3, h.Requests.Count);
        Assert.All(h.Requests, r =>
        {
            Assert.Equal(HttpMethod.Post, r.Method);
            Assert.Equal(Url + "/api/admin/departments", r.Url);
            Assert.StartsWith("Bearer ", r.Auth);
        });
        Assert.Contains("\"code\":\"ky-thuat\"", h.Requests[0].Body);
        Assert.Contains("\"name\":\"Ky thuat\"", h.Requests[0].Body);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, "{\"error\":\"Ma phong ban khong hop le.\"}")]
    [InlineData(HttpStatusCode.Unauthorized, "")]
    [InlineData(HttpStatusCode.InternalServerError, "{\"error\":\"Loi he thong.\"}")]
    public async Task EnsureDepartments_fails_on_other_errors_without_leaking_key(HttpStatusCode code, string body)
    {
        var h = new FakeHandler((_, _) => Json(code, body.Length == 0 ? "{}" : body));

        var e = await Assert.ThrowsAsync<InvalidOperationException>(
            () => Client(h).EnsureDepartmentsAsync(new[] { ("ky-thuat", "Ky thuat") }, default));

        Assert.Contains("ky-thuat", e.Message);
        Assert.DoesNotContain(Key, e.Message);
        Assert.DoesNotContain("Bearer", e.Message);
    }

    [Fact]
    public async Task IsUp_reflects_health_endpoint()
    {
        var up = new FakeHandler((_, _) => Json(HttpStatusCode.OK, """{"status":"ok"}"""));
        Assert.True(await Client(up).IsUpAsync(default));
        Assert.Equal(Url + "/api/health", up.Requests[0].Url);

        var down503 = new FakeHandler((_, _) => Json(HttpStatusCode.ServiceUnavailable, "{}"));
        Assert.False(await Client(down503).IsUpAsync(default));

        var refused = new FakeHandler((_, _) => throw new HttpRequestException("refused"));
        Assert.False(await Client(refused).IsUpAsync(default));
    }
}
