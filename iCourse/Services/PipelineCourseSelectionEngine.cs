using System.Diagnostics;
using System.Runtime.ExceptionServices;
using iCourse.Models;

namespace iCourse.Services;

/// <summary>
/// 方案 A：发送与等待解耦的流水线抢课引擎。
/// <para>
/// 每门课由若干「发送循环」按固定节奏独立投递 addxk，投递后不等待响应；
/// 响应由后台「回收任务」异步等待并分类，因此服务器卡顿时发送节奏不被响应拖慢，
/// 复刻手点用户「一直点」的行为。
/// </para>
/// <para>
/// 护栏：每门课在途上限（MaxInFlightPerCourse，稳态为 1）+ 全局并发上限（MaxConcurrency）
/// 防止在途请求无限堆积；成功/永久失败/未知累计达标即刻取消该课所有发送与在途请求；
/// 限流响应让发送循环主动暂停退避。
/// </para>
/// </summary>
public sealed class PipelineCourseSelectionEngine : ICourseSelectionEngine
{
    private readonly CourseSelectionResponseClassifier classifier;
    private readonly ICourseSelectionDelay delay;
    private readonly CourseSelectionOptions options;
    private readonly CourseSelectionModeState? mode;

    public PipelineCourseSelectionEngine(
        CourseSelectionResponseClassifier classifier,
        ICourseSelectionDelay delay,
        CourseSelectionOptions options,
        CourseSelectionModeState? mode = null)
    {
        ArgumentNullException.ThrowIfNull(classifier);
        ArgumentNullException.ThrowIfNull(delay);
        ArgumentNullException.ThrowIfNull(options);

        if (options.LanesPerCourse != 2)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "Exactly two lanes are required.");
        }

        if (options.MaxConcurrency is < 1 or > 20)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "Concurrency must be between 1 and 20.");
        }

        if (options.UnknownResponseLimit is < 1 or > 1000)
        {
            throw new ArgumentOutOfRangeException(
                nameof(options), "Unknown-response limit must be between 1 and 1000.");
        }

        if (options.MaxInFlightPerCourse is < 1 or > 20)
        {
            throw new ArgumentOutOfRangeException(
                nameof(options), "Max-in-flight per course must be between 1 and 20.");
        }

        this.classifier = classifier;
        this.delay = delay;
        this.options = options;
        this.mode = mode;
    }

    public async Task<IReadOnlyList<CourseSelectionSnapshot>> RunAsync(
        IReadOnlyList<Course> courses,
        ICourseSelectionTransport transport,
        Action<CourseSelectionSnapshot> progress,
        CancellationToken token,
        Action<CourseSelectionLogEntry>? onLog = null)
    {
        ArgumentNullException.ThrowIfNull(courses);
        ArgumentNullException.ThrowIfNull(transport);
        ArgumentNullException.ThrowIfNull(progress);

        if (courses.Count == 0)
        {
            return Array.Empty<CourseSelectionSnapshot>();
        }

        using var runCancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
        using var limiter = new SemaphoreSlim(options.MaxConcurrency, options.MaxConcurrency);
        var runFault = new FirstFault();
        var courseTasks = new Task<CourseSelectionSnapshot>[courses.Count];
        for (var index = 0; index < courses.Count; index++)
        {
            courseTasks[index] = RunCourseWithFaultCancellationAsync(
                courses[index],
                transport,
                limiter,
                progress,
                onLog,
                runCancellation,
                runFault);
        }

        CourseSelectionSnapshot[]? results = null;
        try
        {
            results = await Task.WhenAll(courseTasks).ConfigureAwait(false);
        }
        catch (Exception) when (runFault.HasFault)
        {
            // The first non-cancellation fault is rethrown after every course is clean.
        }
        finally
        {
            runCancellation.Cancel();
            await ObserveCleanupAsync(Task.WhenAll(courseTasks)).ConfigureAwait(false);
        }

        runFault.ThrowIfCaptured();
        return results ?? throw new InvalidOperationException("Selection run completed without results.");
    }

    private async Task<CourseSelectionSnapshot> RunCourseWithFaultCancellationAsync(
        Course course,
        ICourseSelectionTransport transport,
        SemaphoreSlim limiter,
        Action<CourseSelectionSnapshot> progress,
        Action<CourseSelectionLogEntry>? onLog,
        CancellationTokenSource runCancellation,
        FirstFault runFault)
    {
        try
        {
            return await RunCourseAsync(
                course,
                transport,
                limiter,
                progress,
                onLog,
                runCancellation,
                runFault).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (runCancellation.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            runFault.Capture(exception);
            runCancellation.Cancel();
            throw;
        }
    }

    private async Task<CourseSelectionSnapshot> RunCourseAsync(
        Course course,
        ICourseSelectionTransport transport,
        SemaphoreSlim limiter,
        Action<CourseSelectionSnapshot> progress,
        Action<CourseSelectionLogEntry>? onLog,
        CancellationTokenSource runCancellation,
        FirstFault runFault)
    {
        using var courseCancellation = CancellationTokenSource.CreateLinkedTokenSource(
            runCancellation.Token);
        var runtime = new CourseRuntime(course);
        var progressPublisher = new ProgressPublisher(progress);
        var courseFault = new FirstFault();
        var startSignal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var collectorsGate = new object();
        var collectors = new List<Task>();
        var maxInFlight = mode?.IsSteady == true ? 1 : options.MaxInFlightPerCourse;
        using var inFlightGate = new SemaphoreSlim(maxInFlight, maxInFlight);
        var pauseUntilTicks = 0L;
        var laneCount = mode?.IsSteady == true ? 1 : options.LanesPerCourse;
        var lanes = new Task[laneCount];

        for (var lane = 0; lane < lanes.Length; lane++)
        {
            lanes[lane] = RunLaneWithFaultCancellationAsync(
                runtime,
                progressPublisher,
                transport,
                limiter,
                inFlightGate,
                collectorsGate,
                collectors,
                () => Volatile.Read(ref pauseUntilTicks),
                backoff => SetPause(ref pauseUntilTicks, backoff),
                startSignal.Task,
                courseCancellation,
                runCancellation,
                courseFault,
                runFault,
                onLog);
        }

        startSignal.TrySetResult();

        try
        {
            await Task.WhenAll(lanes).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (courseCancellation.IsCancellationRequested)
        {
            // A winning response or the caller cancelled every outstanding sender.
        }
        catch (Exception) when (courseFault.HasFault)
        {
            // The first lane fault is rethrown after its sibling has stopped.
        }
        finally
        {
            courseCancellation.Cancel();
            await ObserveCleanupAsync(Task.WhenAll(lanes)).ConfigureAwait(false);
        }

        Task[] collectorSnapshot;
        lock (collectorsGate)
        {
            collectorSnapshot = [.. collectors];
        }

        await ObserveCleanupAsync(Task.WhenAll(collectorSnapshot)).ConfigureAwait(false);
        courseFault.ThrowIfCaptured();
        return progressPublisher.Publish(runtime.GetFinalForPublication);
    }

    private async Task RunLaneWithFaultCancellationAsync(
        CourseRuntime runtime,
        ProgressPublisher progressPublisher,
        ICourseSelectionTransport transport,
        SemaphoreSlim limiter,
        SemaphoreSlim inFlightGate,
        object collectorsGate,
        List<Task> collectors,
        Func<long> getPauseUntilTicks,
        Action<TimeSpan> applyBackoff,
        Task startSignal,
        CancellationTokenSource courseCancellation,
        CancellationTokenSource runCancellation,
        FirstFault courseFault,
        FirstFault runFault,
        Action<CourseSelectionLogEntry>? onLog)
    {
        try
        {
            await RunSenderAsync(
                runtime,
                progressPublisher,
                transport,
                limiter,
                inFlightGate,
                collectorsGate,
                collectors,
                getPauseUntilTicks,
                applyBackoff,
                startSignal,
                courseCancellation,
                runCancellation,
                courseFault,
                runFault,
                onLog).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (courseCancellation.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            courseFault.Capture(exception);
            runFault.Capture(exception);
            courseCancellation.Cancel();
            runCancellation.Cancel();
            throw;
        }
    }

    private async Task RunSenderAsync(
        CourseRuntime runtime,
        ProgressPublisher progressPublisher,
        ICourseSelectionTransport transport,
        SemaphoreSlim limiter,
        SemaphoreSlim inFlightGate,
        object collectorsGate,
        List<Task> collectors,
        Func<long> getPauseUntilTicks,
        Action<TimeSpan> applyBackoff,
        Task startSignal,
        CancellationTokenSource courseCancellation,
        CancellationTokenSource runCancellation,
        FirstFault courseFault,
        FirstFault runFault,
        Action<CourseSelectionLogEntry>? onLog)
    {
        var token = courseCancellation.Token;
        await startSignal.ConfigureAwait(false);

        while (true)
        {
            token.ThrowIfCancellationRequested();

            // 限流退避：只在发送侧暂停，不影响已发出请求的回收。
            var pauseRemaining = TimeSpan.FromTicks(getPauseUntilTicks() - DateTime.UtcNow.Ticks);
            if (pauseRemaining > TimeSpan.Zero)
            {
                await delay.WaitAsync(pauseRemaining, token).ConfigureAwait(false);
            }

            await limiter.WaitAsync(token).ConfigureAwait(false);
            try
            {
                await inFlightGate.WaitAsync(token).ConfigureAwait(false);
                try
                {
                    token.ThrowIfCancellationRequested();
                    if (!progressPublisher.TryPublish(
                            () => runtime.TryBeginAttempt(out var racing) ? racing : null))
                    {
                        return;
                    }

                    // 关键：只发起请求，不等待响应完成；响应交给后台回收任务。
                    Task<CourseSelectionAttempt> sendTask;
                    try
                    {
                        sendTask = transport.SendAsync(runtime.Course, token);
                    }
                    catch (Exception exception)
                    {
                        sendTask = Task.FromException<CourseSelectionAttempt>(exception);
                    }

                    var collector = CollectAsync(
                        sendTask,
                        runtime,
                        progressPublisher,
                        limiter,
                        inFlightGate,
                        applyBackoff,
                        courseCancellation,
                        runCancellation,
                        courseFault,
                        runFault,
                        onLog);
                    lock (collectorsGate)
                    {
                        collectors.Add(collector);
                    }
                }
                catch
                {
                    inFlightGate.Release();
                    throw;
                }
            }
            catch
            {
                limiter.Release();
                throw;
            }

            // 发送节奏与响应完全解耦：由模式决定（激进 40-100ms / 稳态、捡漏 200-500ms）。
            await delay.WaitAsync(delay.GetTransientDelay(), token).ConfigureAwait(false);
        }
    }

    private async Task CollectAsync(
        Task<CourseSelectionAttempt> sendTask,
        CourseRuntime runtime,
        ProgressPublisher progressPublisher,
        SemaphoreSlim limiter,
        SemaphoreSlim inFlightGate,
        Action<TimeSpan> applyBackoff,
        CancellationTokenSource courseCancellation,
        CancellationTokenSource runCancellation,
        FirstFault courseFault,
        FirstFault runFault,
        Action<CourseSelectionLogEntry>? onLog)
    {
        try
        {
            CourseSelectionAttempt attempt;
            try
            {
                attempt = await sendTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (courseCancellation.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                attempt = new CourseSelectionAttempt(null, "", Error: exception.Message);
            }

            var classification = classifier.Classify(attempt);
            onLog?.Invoke(new CourseSelectionLogEntry(
                runtime.Course.CourseId,
                runtime.Course.Name,
                classification.Reason,
                classification.Decision,
                DateTime.Now));

            if (classification.Decision == CourseSelectionDecision.RateLimited)
            {
                applyBackoff(delay.GetRateLimitDelay(classification.RetryAfter, runtime.Attempts));
            }

            var outcome = progressPublisher.Execute(() =>
                runtime.ProcessClassification(classification, options.UnknownResponseLimit));

            progressPublisher.TryPublish(
                () => runtime.TryCreateReceivedSnapshot(classification.Reason, out var received)
                    ? received
                    : null);

            if (outcome == ClassificationOutcome.Finalized)
            {
                courseCancellation.Cancel();
            }
        }
        catch (OperationCanceledException) when (courseCancellation.IsCancellationRequested)
        {
            // Cancelled while awaiting a response or publishing; clean up permits below.
        }
        catch (Exception exception)
        {
            courseFault.Capture(exception);
            runFault.Capture(exception);
            courseCancellation.Cancel();
            runCancellation.Cancel();
        }
        finally
        {
            progressPublisher.Execute(runtime.EndAttempt);
            inFlightGate.Release();
            limiter.Release();
        }
    }

    private static void SetPause(ref long pauseUntilTicks, TimeSpan backoff)
    {
        if (backoff <= TimeSpan.Zero)
        {
            return;
        }

        var target = DateTime.UtcNow.Add(backoff).Ticks;
        long observed;
        do
        {
            observed = Volatile.Read(ref pauseUntilTicks);
            if (observed >= target)
            {
                return;
            }
        }
        while (Interlocked.CompareExchange(ref pauseUntilTicks, target, observed) != observed);
    }

    private static async Task ObserveCleanupAsync(Task task)
    {
        try
        {
            await task.ConfigureAwait(false);
        }
        catch
        {
            // Faults are captured before cancellation and rethrown after cleanup.
        }
    }

    private enum ClassificationOutcome
    {
        Continue,
        Finalized,
        AlreadyFinal
    }

    private sealed class CourseRuntime(Course course)
    {
        private readonly object sync = new();
        private readonly Stopwatch stopwatch = Stopwatch.StartNew();
        private int attempts;
        private int inFlight;
        private string? unknownReason;
        private int unknownCount;
        private CourseSelectionSnapshot? finalSnapshot;
        private bool finalPublished;

        public Course Course { get; } = course;

        public int Attempts
        {
            get
            {
                lock (sync)
                {
                    return attempts;
                }
            }
        }

        public bool TryBeginAttempt(out CourseSelectionSnapshot snapshot)
        {
            lock (sync)
            {
                if (finalSnapshot is not null)
                {
                    snapshot = null!;
                    return false;
                }

                attempts++;
                inFlight++;
                snapshot = CreateSnapshot(CourseSelectionState.Racing, "已发出，等待响应");
                return true;
            }
        }

        public void EndAttempt()
        {
            lock (sync)
            {
                inFlight--;
            }
        }

        public ClassificationOutcome ProcessClassification(
            CourseSelectionClassification classification,
            int unknownResponseLimit)
        {
            lock (sync)
            {
                if (finalSnapshot is not null)
                {
                    return ClassificationOutcome.AlreadyFinal;
                }

                if (classification.IsUnknown)
                {
                    unknownCount = string.Equals(
                        unknownReason,
                        classification.Reason,
                        StringComparison.Ordinal)
                        ? unknownCount + 1
                        : 1;
                    unknownReason = classification.Reason;

                    if (unknownCount >= unknownResponseLimit)
                    {
                        finalSnapshot = CreateSnapshot(
                            CourseSelectionState.Failed,
                            classification.Reason);
                        return ClassificationOutcome.Finalized;
                    }
                }
                else
                {
                    unknownReason = null;
                    unknownCount = 0;
                }

                if (classification.Decision == CourseSelectionDecision.Success)
                {
                    finalSnapshot = CreateSnapshot(
                        CourseSelectionState.Succeeded,
                        classification.Reason);
                    return ClassificationOutcome.Finalized;
                }

                if (classification.Decision == CourseSelectionDecision.TerminalFailure)
                {
                    finalSnapshot = CreateSnapshot(
                        CourseSelectionState.Failed,
                        classification.Reason);
                    return ClassificationOutcome.Finalized;
                }

                return ClassificationOutcome.Continue;
            }
        }

        public bool TryCreateReceivedSnapshot(string reason, out CourseSelectionSnapshot snapshot)
        {
            lock (sync)
            {
                if (finalSnapshot is not null)
                {
                    snapshot = null!;
                    return false;
                }

                var state = inFlight > 0
                    ? CourseSelectionState.Racing
                    : CourseSelectionState.BackingOff;
                snapshot = CreateSnapshot(state, reason);
                return true;
            }
        }

        public CourseSelectionSnapshot GetFinalForPublication()
        {
            lock (sync)
            {
                finalSnapshot ??= CreateSnapshot(
                    CourseSelectionState.Cancelled,
                    "已停止");
                if (finalPublished)
                {
                    throw new InvalidOperationException("Final progress was already published.");
                }

                finalPublished = true;
                return finalSnapshot;
            }
        }

        private CourseSelectionSnapshot CreateSnapshot(
            CourseSelectionState state,
            string result) =>
            new(
                Course.CourseId,
                Course.Name,
                state,
                attempts,
                stopwatch.Elapsed,
                result,
                0);
    }

    private sealed class ProgressPublisher(Action<CourseSelectionSnapshot> progress)
    {
        private readonly object sync = new();
        private long version;

        public void Execute(Action action)
        {
            lock (sync)
            {
                action();
            }
        }

        public TResult Execute<TResult>(Func<TResult> action)
        {
            lock (sync)
            {
                return action();
            }
        }

        public bool TryPublish(Func<CourseSelectionSnapshot?> snapshotFactory)
        {
            lock (sync)
            {
                var snapshot = snapshotFactory();
                if (snapshot is null)
                {
                    return false;
                }

                PublishCore(snapshot);
                return true;
            }
        }

        public CourseSelectionSnapshot Publish(Func<CourseSelectionSnapshot> snapshotFactory)
        {
            lock (sync)
            {
                return PublishCore(snapshotFactory());
            }
        }

        private CourseSelectionSnapshot PublishCore(CourseSelectionSnapshot snapshot)
        {
            var versioned = snapshot with { Version = ++version };
            progress(versioned);
            return versioned;
        }
    }

    private sealed class FirstFault
    {
        private ExceptionDispatchInfo? captured;

        public bool HasFault => Volatile.Read(ref captured) is not null;

        public void Capture(Exception exception) =>
            Interlocked.CompareExchange(
                ref captured,
                ExceptionDispatchInfo.Capture(exception),
                null);

        public void ThrowIfCaptured() => Volatile.Read(ref captured)?.Throw();
    }
}
