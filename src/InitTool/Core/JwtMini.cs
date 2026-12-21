using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace InitTool.Core;

/// <summary>JWT HS256 toi thieu (theo SignJwt cua DemoHost), co header kid tuy chon.</summary>
public static class JwtMini
{
    public static string Sign(IDictionary<string, object> payload, string key, string? kid)
    {
        var header = new Dictionary<string, object> { ["alg"] = "HS256", ["typ"] = "JWT" };
        if (!string.IsNullOrEmpty(kid)) header["kid"] = kid;

        var head = Base64Url(JsonSerializer.SerializeToUtf8Bytes(header));
        var body = Base64Url(JsonSerializer.SerializeToUtf8Bytes(payload));
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(key));
        var sig = Base64Url(hmac.ComputeHash(Encoding.UTF8.GetBytes(head + "." + body)));
        return head + "." + body + "." + sig;
    }

    private static string Base64Url(byte[] bytes)
        => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
