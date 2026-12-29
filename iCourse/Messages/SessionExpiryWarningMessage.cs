namespace iCourse.Messages;

/// <summary>
/// 保活连续多次检测到登录页特征后发出，提示用户"可能掉线"，
/// 由用户自行决定是否重启，程序不再自动重启打断抢课。
/// </summary>
public sealed record SessionExpiryWarningMessage;
