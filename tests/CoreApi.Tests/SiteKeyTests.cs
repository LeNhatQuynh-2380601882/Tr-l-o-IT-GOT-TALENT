using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;

namespace CoreApi.Tests;

/// <summary>Khóa ký riêng từng website (kid): khóa website đọc được nội bộ nhưng không bao giờ là admin.</summary>
public class SiteKeyTests
{
    private const string SiteKey = "site_key_is014_0123456789_abcdefghijkl";

    private static async Task<JsonObject> StatusAsync(HttpClient c) =>
        JsonNode.Parse(await c.GetStringAsync("/api/chat/status"))!.AsObject();

    [Fact]
    public async Task Site_token_staff_reads_internal_docs()
    {
        await using var app = await TestApp.StartAsync(siteKeys: "is014:" + SiteKey);
        var c = app.Client(TestApp.Token("u1", "staff", "kinh-doanh", key: SiteKey, kid: "is014"));

        var s = await StatusAsync(c);

        Assert.Equal("staff", s["role"]!.GetValue<string>());
        Assert.Equal("kinh-doanh", s["departmentCode"]!.GetValue<string>());
    }

    [Fact]
    public async Task Site_token_with_admin_role_is_guest()
    {
        await using var app = await TestApp.StartAsync(siteKeys: "is014:" + SiteKey);
        var c = app.Client(TestApp.Token("a1", "admin", null, key: SiteKey, kid: "is014"));

        var s = await StatusAsync(c);
        var admin = await c.PostAsync("/api/admin/self-test", null);

        Assert.Equal("guest", s["role"]!.GetValue<string>());
        Assert.Equal(HttpStatusCode.Forbidden, admin.StatusCode);
    }

    /// <summary>Ký payload thô: claim role viết đúng kiểu chữ truyền vào (vd "ROLE") + header kid.</summary>
    private static string RawRoleToken(string roleClaimType, string kid, string key)
    {
        var creds = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key)), SecurityAlgorithms.HmacSha256);
        var claims = new[] { new Claim("sub", "a1"), new Claim(roleClaimType, "admin") };
        var exp = DateTime.UtcNow.AddHours(1);
        var jwt = new JwtSecurityToken("web-chu", "tro-ly-ai", claims, notBefore: exp.AddHours(-2), expires: exp, signingCredentials: creds);
        jwt.Header["kid"] = kid;
        return new JwtSecurityTokenHandler().WriteToken(jwt);
    }

    [Theory]
    [InlineData("ROLE")]
    [InlineData("Role")]
    public async Task Site_token_with_role_claim_in_other_casing_is_guest(string claimType)
    {
        await using var app = await TestApp.StartAsync(siteKeys: "is014:" + SiteKey);
        var c = app.Client(RawRoleToken(claimType, "is014", SiteKey));

        var s = await StatusAsync(c);
        var admin = await c.PostAsync("/api/admin/self-test", null);

        Assert.Equal("guest", s["role"]!.GetValue<string>());
        Assert.Equal(HttpStatusCode.Forbidden, admin.StatusCode);
    }

    [Fact]
    public async Task Main_key_under_site_kid_is_401()
    {
        await using var app = await TestApp.StartAsync(siteKeys: "is014:" + SiteKey);
        var c = app.Client(TestApp.Token("a1", "admin", null, kid: "is014"));

        var res = await c.GetAsync("/api/chat/status");

        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    [Fact]
    public async Task Unknown_kid_is_401()
    {
        await using var app = await TestApp.StartAsync(siteKeys: "is014:" + SiteKey);
        var c = app.Client(TestApp.Token("u1", "staff", "kinh-doanh", key: SiteKey, kid: "la"));

        var res = await c.GetAsync("/api/chat/status");

        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    [Fact]
    public async Task Site_key_cannot_sign_without_kid()
    {
        await using var app = await TestApp.StartAsync(siteKeys: "is014:" + SiteKey);
        var c = app.Client(TestApp.Token("u1", "staff", "kinh-doanh", key: SiteKey));

        var res = await c.GetAsync("/api/chat/status");

        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    [Fact]
    public async Task Main_key_admin_still_admin()
    {
        await using var app = await TestApp.StartAsync(siteKeys: "is014:" + SiteKey);
        var c = app.Client(TestApp.Token("a1", "admin", null));

        var s = await StatusAsync(c);

        Assert.Equal("admin", s["role"]!.GetValue<string>());
    }

    [Fact]
    public async Task Removed_site_key_rejects_token()
    {
        await using var app = await TestApp.StartAsync(siteKeys: "");
        var c = app.Client(TestApp.Token("u1", "staff", "kinh-doanh", key: SiteKey, kid: "is014"));

        var res = await c.GetAsync("/api/chat/status");

        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    [Fact]
    public void Options_reject_short_site_key()
    {
        var cfg = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["DB_CONNECTION"] = "Host=x",
            ["JWT_SIGNING_KEY"] = TestApp.SigningKey,
            ["JWT_SITE_KEYS"] = "x:short",
        }).Build();

        Assert.Throws<InvalidOperationException>(() => CoreOptions.FromConfiguration(cfg));
    }
}
