namespace iCourse.Models;

/// <summary>抢课模式。</summary>
public enum CourseSelectionMode
{
    /// <summary>开抢：高频重试，"课容量已满"视为该门课已经没戏，立即放弃。</summary>
    Rush,

    /// <summary>捡漏：低频重试，"课容量已满"后继续等待他人退课。</summary>
    Scavenge
}

/// <summary>在界面与选课服务之间共享当前抢课模式。</summary>
/// <remarks>
/// 界面线程写入、选课泳道后台读取，因此用 <see langword="volatile"/> 字段承载，
/// 切换后从下一次重试开始生效。
/// </remarks>
public sealed class CourseSelectionModeState
{
    private volatile bool scavenge;
    private volatile bool steady;

    public CourseSelectionMode Mode
    {
        get => scavenge ? CourseSelectionMode.Scavenge : CourseSelectionMode.Rush;
        set => scavenge = value == CourseSelectionMode.Scavenge;
    }

    public bool IsScavenge => scavenge;

    /// <summary>
    /// 稳态低速：单通道 + 200-500ms 间隔，贴近手动点击节奏，
    /// 降低开抢瞬间触发「请求过于频繁」限流的概率。与捡漏模式正交。
    /// </summary>
    public bool IsSteady
    {
        get => steady;
        set => steady = value;
    }
}
