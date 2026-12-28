using iCourse.Services;

namespace iCourse.Tests.Services;

public sealed class SessionExpiryDetectorTests
{
    [Theory]
    [InlineData("<html><title>登录 - 吉林大学选课系统</title><input name=\"loginname\"></html>")]
    [InlineData("<html><title>Login</title><form action=\"/xsxk/auth/login\"></form></html>")]
    [InlineData("<html><body>会话失效，请重新登录</body></html>")]
    [InlineData("<html><body>登录已过期</body></html>")]
    [InlineData("{\"code\":401,\"msg\":\"请先登录\"}")]
    public void IsSessionExpired_LoginPageOrSessionMessage_ReturnsTrue(string response)
    {
        Assert.True(SessionExpiryDetector.IsSessionExpired(response));
    }

    [Theory]
    [InlineData("<html><head><title>502 Bad Gateway</title></head><body>nginx</body></html>")]
    [InlineData("<html><head><title>503 Service Temporarily Unavailable</title></head></html>")]
    [InlineData("<html><body>504 Gateway Time-out</body></html>")]
    [InlineData("<html><body>系统繁忙，请稍后再试</body></html>")]
    [InlineData("<html><body>请求过于频繁</body></html>")]
    [InlineData("{\"code\":200,\"data\":[]}")]
    [InlineData("{\"code\":500,\"msg\":\"收藏服务不可用\"}")]
    [InlineData("")]
    public void IsSessionExpired_GatewayErrorOrNormalJson_ReturnsFalse(string response)
    {
        Assert.False(SessionExpiryDetector.IsSessionExpired(response));
    }
}
