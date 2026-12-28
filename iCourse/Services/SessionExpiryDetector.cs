using System.Text.RegularExpressions;

namespace iCourse.Services;

/// <summary>
/// 区分「登录态真正失效」与「高峰期临时网关错误页」，避免保活把 502/503/限流页误判成掉线并重启软件。
/// </summary>
public static partial class SessionExpiryDetector
{
    [GeneratedRegex("<title[^>]*>(?<text>[^<]*)</title>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex TitlePattern();

    /// <summary>
    /// 只有当响应明确是登录页 / 会话失效页时才返回 <see langword="true"/>。
    /// 其它 HTML（网关错误、限流页、维护页）以及正常 JSON 一律视为临时情况，不触发重启。
    /// </summary>
    public static bool IsSessionExpired(string response)
    {
        if (string.IsNullOrWhiteSpace(response))
        {
            return false;
        }

        // 网关错误页优先排除，避免误判成登录页导致重启。
        if (ContainsAny(response, GatewayErrorMarkers))
        {
            return false;
        }

        var title = TitlePattern().Match(response).Groups["text"].Value.Trim();
        if (!string.IsNullOrWhiteSpace(title))
        {
            // 网关错误页标题通常是 "502 Bad Gateway" / "503 Service Temporarily Unavailable" 等。
            if (ContainsAny(title, GatewayErrorMarkers))
            {
                return false;
            }

            if (title.Contains("登录", StringComparison.Ordinal) ||
                title.Contains("login", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return ContainsAny(response, LoginPageMarkers);
    }

    private static readonly string[] LoginPageMarkers =
    [
        "loginname",
        "xsxk/auth/login",
        "请输入验证码",
        "请先登录",
        "重新登录",
        "登录已过期",
        "会话失效",
        "会话超时",
        "未登录",
        "登录页面"
    ];

    private static readonly string[] GatewayErrorMarkers =
    [
        "502 Bad Gateway",
        "503 Service",
        "504 Gateway",
        "500 Internal Server",
        "Temporarily Unavailable",
        "nginx",
        "Service Unavailable",
        "请求过于频繁",
        "系统繁忙",
        "访问限流"
    ];

    private static bool ContainsAny(string text, string[] markers) =>
        markers.Any(marker => text.Contains(marker, StringComparison.OrdinalIgnoreCase));
}
