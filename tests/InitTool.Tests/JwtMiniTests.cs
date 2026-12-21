using System.IdentityModel.Tokens.Jwt;
using System.Text;
using InitTool.Core;
using Microsoft.IdentityModel.Tokens;

namespace InitTool.Tests;

public class JwtMiniTests
{
    private const string Key = "0123456789abcdef0123456789abcdef0123";

    [Fact]
    public void Signed_token_validates_with_kid_and_payload()
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var token = JwtMini.Sign(new Dictionary<string, object>
        {
            ["sub"] = "u1", ["role"] = "staff", ["department_code"] = "ky-thuat", ["iss"] = "web-chu", ["aud"] = "tro-ly-ai",
            ["iat"] = now, ["nbf"] = now, ["exp"] = now + 600,
        }, Key, "site-1");

        var handler = new JwtSecurityTokenHandler { MapInboundClaims = false };
        handler.ValidateToken(token, new TokenValidationParameters
        {
            ValidIssuer = "web-chu", ValidAudience = "tro-ly-ai",
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(Key)),
        }, out var validated);
        var jwt = (JwtSecurityToken)validated;
        Assert.Equal("site-1", jwt.Header.Kid);
        Assert.Equal("HS256", jwt.Header.Alg);
        Assert.Equal("staff", jwt.Payload["role"]);
        Assert.Equal("ky-thuat", jwt.Payload["department_code"]);
    }

    [Fact]
    public void Kid_is_omitted_when_null_and_token_is_url_safe()
    {
        var token = JwtMini.Sign(new Dictionary<string, object> { ["sub"] = "???>>>" }, Key, null);
        Assert.DoesNotMatch("[+/=]", token);
        var header = new JwtSecurityTokenHandler().ReadJwtToken(token).Header;
        Assert.False(header.ContainsKey("kid"));
    }
}
