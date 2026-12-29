namespace iCourse.Services;

/// <summary>
/// 连续多次命中"登录页特征"才确认可能掉线，避免单次误判；
/// 中间只要有一次正常响应就清零，并重置"已提示"状态以便后续再次提示。
/// </summary>
public sealed class SessionExpiryGate(int requiredHits = 3)
{
    private int consecutiveHits;
    private bool hasWarned;

    /// <summary>
    /// 输入本轮保活是否命中登录页特征；返回 true 表示本轮应发出一次"可能掉线"提示。
    /// </summary>
    public bool Observe(bool isLoginPage)
    {
        if (!isLoginPage)
        {
            consecutiveHits = 0;
            hasWarned = false;
            return false;
        }

        consecutiveHits++;
        if (consecutiveHits >= requiredHits && !hasWarned)
        {
            hasWarned = true;
            return true;
        }

        return false;
    }
}
