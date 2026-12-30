using iCourse.Models;

namespace iCourse.Services;

/// <summary>
/// 抢课执行引擎。旧实现（同步阻塞式）与新实现（发送/等待解耦流水线）共用此契约。
/// </summary>
public interface ICourseSelectionEngine
{
    Task<IReadOnlyList<CourseSelectionSnapshot>> RunAsync(
        IReadOnlyList<Course> courses,
        ICourseSelectionTransport transport,
        Action<CourseSelectionSnapshot> progress,
        CancellationToken token,
        Action<CourseSelectionLogEntry>? onLog = null);
}
