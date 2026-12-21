using System.Net;
using System.Net.Sockets;

namespace CoreApi;

/// <summary>
/// Nhận biết AI chạy trên máy (Ollama): phân tích địa chỉ, chỉ coi là cục bộ khi cổng 11434
/// VÀ máy chủ là localhost / 127.0.0.1 / ::1 / host.docker.internal / IP mạng nội bộ.
/// Không so chuỗi "11434" (vd https://11434.example.com hay ?port=11434 là dịch vụ ngoài).
/// </summary>
public static class LocalAiUrl
{
    public const int OllamaPort = 11434;

    public static bool IsLocal(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)) return false;
        if (uri.Port != OllamaPort) return false;
        var host = uri.Host.Trim('[', ']').ToLowerInvariant();
        if (host is "localhost" or "host.docker.internal") return true;
        return IPAddress.TryParse(host, out var ip) && IsPrivateOrLoopback(ip);
    }

    private static bool IsPrivateOrLoopback(IPAddress ip)
    {
        if (IPAddress.IsLoopback(ip)) return true;
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (ip.AddressFamily == AddressFamily.InterNetworkV6)
            return ip.IsIPv6SiteLocal || ip.IsIPv6LinkLocal || (ip.GetAddressBytes()[0] & 0xFE) == 0xFC; // fc00::/7
        var b = ip.GetAddressBytes();
        return b[0] == 10
            || (b[0] == 172 && b[1] >= 16 && b[1] <= 31)
            || (b[0] == 192 && b[1] == 168);
    }
}
