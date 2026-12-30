using System.Collections.Concurrent;
using System.Net;
using iCourse.Models;
using iCourse.Services;

namespace iCourse.Tests.Services;

public sealed class PipelineCourseSelectionEngineTests
{
    [Fact]
    public void Constructor_RejectsMaxInFlightOutsideSafetyLimits()
    {
        var options = new CourseSelectionOptions(2, 20, 60, 0);
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new PipelineCourseSelectionEngine(
                new CourseSelectionResponseClassifier(),
                new ImmediateDelay(),
                options));
    }

    [Fact]
    public async Task RunAsync_BlockedResponses_DoesNotStallSenderUntilInFlightCap()
    {
        // 模拟服务器卡顿：响应永不返回，直到取消。发送侧应在达到在途上限前就连续投递多次。
        using var cancellation = new CancellationTokenSource();
        var reachedCap = NewSignal();
        var calls = 0;
        var active = 0;
        var maxActive = 0;
        var transport = new ScriptedTransport(async (_, token) =>
        {
            var current = Interlocked.Increment(ref active);
            UpdateMax(ref maxActive, current);
            var call = Interlocked.Increment(ref calls);
            if (call >= 3)
            {
                reachedCap.TrySetResult();
            }

            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
                throw new InvalidOperationException("unreachable");
            }
            finally
            {
                Interlocked.Decrement(ref active);
            }
        });

        var options = new CourseSelectionOptions(2, 20, 60, MaxInFlightPerCourse: 3);
        var engine = CreateEngine(options: options);
        var run = engine.RunAsync([Course("1")], transport, _ => { }, cancellation.Token);

        await reachedCap.Task.WaitAsync(TimeSpan.FromSeconds(2));
        // 关键：发送不等响应，所以能在 0 个响应返回时就已投出 3 条。
        Assert.Equal(3, maxActive);
        cancellation.Cancel();

        var result = await run.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(CourseSelectionState.Cancelled, Assert.Single(result).State);
        Assert.Equal(0, active);
    }

    [Fact]
    public async Task RunAsync_InFlightCapBoundsOutstandingRequests()
    {
        using var cancellation = new CancellationTokenSource();
        var active = 0;
        var maxActive = 0;
        var transport = new ScriptedTransport(async (_, token) =>
        {
            var current = Interlocked.Increment(ref active);
            UpdateMax(ref maxActive, current);
            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
                throw new InvalidOperationException("unreachable");
            }
            finally
            {
                Interlocked.Decrement(ref active);
            }
        });

        var options = new CourseSelectionOptions(2, 20, 60, MaxInFlightPerCourse: 2);
        var engine = CreateEngine(options: options);
        var run = engine.RunAsync([Course("1")], transport, _ => { }, cancellation.Token);

        await Task.Delay(250);
        Assert.Equal(2, maxActive);
        cancellation.Cancel();

        await run.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(0, active);
    }

    [Fact]
    public async Task RunAsync_SuccessStopsFurtherSendingAndCancelsInFlight()
    {
        var releaseSuccess = NewSignal();
        var cancelledOthers = NewSignal();
        var calls = 0;
        var transport = new ScriptedTransport(async (_, token) =>
        {
            var call = Interlocked.Increment(ref calls);
            if (call == 1)
            {
                await releaseSuccess.Task.WaitAsync(token);
                return Success();
            }

            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
                throw new InvalidOperationException("unreachable");
            }
            catch (OperationCanceledException)
            {
                cancelledOthers.TrySetResult();
                throw;
            }
        });

        var engine = CreateEngine();
        var run = engine.RunAsync([Course("1")], transport, _ => { }, CancellationToken.None);

        // 不等第一条返回，发送侧就应已发出后续请求。
        await WaitUntilAsync(() => Volatile.Read(ref calls) >= 2, TimeSpan.FromSeconds(2));
        releaseSuccess.TrySetResult();

        var result = await run.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(CourseSelectionState.Succeeded, Assert.Single(result).State);
        await cancelledOthers.Task.WaitAsync(TimeSpan.FromSeconds(1));
    }

    [Fact]
    public async Task RunAsync_EmitsLogEntriesForEachCollectedResponse()
    {
        var logs = new ConcurrentQueue<CourseSelectionLogEntry>();
        var transport = new ScriptedTransport((_, _) => Task.FromResult(Success()));

        var result = await CreateEngine().RunAsync(
                [Course("1")],
                transport,
                _ => { },
                CancellationToken.None,
                logs.Enqueue)
            .WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Equal(CourseSelectionState.Succeeded, Assert.Single(result).State);
        var entries = logs.ToArray();
        Assert.NotEmpty(entries);
        Assert.Contains(entries, entry => entry.Decision == CourseSelectionDecision.Success);
        Assert.All(entries, entry =>
        {
            Assert.Equal("1", entry.CourseId);
            Assert.Equal("课程1", entry.CourseName);
        });
    }

    [Fact]
    public async Task RunAsync_SteadyModeUsesSingleSenderAndSingleInFlight()
    {
        var calls = 0;
        var active = 0;
        var maxActive = 0;
        var transport = new ScriptedTransport(async (_, _) =>
        {
            var current = Interlocked.Increment(ref active);
            UpdateMax(ref maxActive, current);
            var call = Interlocked.Increment(ref calls);
            await Task.Yield();
            Interlocked.Decrement(ref active);
            return call >= 2 ? Success() : Busy();
        });

        var mode = new CourseSelectionModeState { IsSteady = true };
        var engine = CreateEngine(mode: mode);
        var result = await engine.RunAsync(
                [Course("1")], transport, _ => { }, CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Equal(CourseSelectionState.Succeeded, Assert.Single(result).State);
        Assert.Equal(1, maxActive);
    }

    [Fact]
    public async Task RunAsync_RateLimitedTriggersBackoffBeforeMoreSends()
    {
        var calls = 0;
        var transport = new ScriptedTransport((_, _) =>
        {
            var call = Interlocked.Increment(ref calls);
            return Task.FromResult(call == 1 ? RateLimited() : Success());
        });
        var delays = new RecordingDelay();
        var engine = CreateEngine(delay: delays);

        var result = await engine.RunAsync(
                [Course("1")], transport, _ => { }, CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Equal(CourseSelectionState.Succeeded, Assert.Single(result).State);
        Assert.Contains(delays.Recorded, value => value == TimeSpan.FromMilliseconds(250));
    }

    [Fact]
    public async Task RunAsync_CancellationStopsAllSendersAndClearsInFlight()
    {
        using var cancellation = new CancellationTokenSource();
        var active = 0;
        var transport = new ScriptedTransport(async (_, token) =>
        {
            Interlocked.Increment(ref active);
            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
                throw new InvalidOperationException("unreachable");
            }
            finally
            {
                Interlocked.Decrement(ref active);
            }
        });

        var run = CreateEngine().RunAsync(
            [Course("1"), Course("2")], transport, _ => { }, cancellation.Token);
        await WaitUntilAsync(() => Volatile.Read(ref active) >= 2, TimeSpan.FromSeconds(2));
        cancellation.Cancel();

        var result = await run.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.All(result, item => Assert.Equal(CourseSelectionState.Cancelled, item.State));
        Assert.Equal(0, active);
    }

    [Fact]
    public async Task RunAsync_EmptyCourseListReturnsEmptyResult()
    {
        var transport = new ScriptedTransport((_, _) => throw new InvalidOperationException("must not be called"));
        var result = await CreateEngine().RunAsync([], transport, _ => { }, CancellationToken.None);
        Assert.Empty(result);
    }

    [Fact]
    public async Task RunAsync_ProgressSnapshotsAreMonotonicAndEndWithFinal()
    {
        var events = new ConcurrentQueue<CourseSelectionSnapshot>();
        var transport = new ScriptedTransport((_, _) => Task.FromResult(Success()));

        var result = await CreateEngine().RunAsync(
                [Course("1")], transport, events.Enqueue, CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(2));

        var published = events.ToArray();
        Assert.NotEmpty(published);
        Assert.Equal(result[0], published[^1]);
        Assert.True(published[^1].IsFinal);
        Assert.All(published[..^1], snapshot => Assert.False(snapshot.IsFinal));
        Assert.True(published.Zip(published.Skip(1), (a, b) => a.Version < b.Version).All(x => x));
        Assert.True(published.Zip(published.Skip(1), (a, b) => a.AttemptCount <= b.AttemptCount).All(x => x));
    }

    private static PipelineCourseSelectionEngine CreateEngine(
        CourseSelectionOptions? options = null,
        ICourseSelectionDelay? delay = null,
        CourseSelectionModeState? mode = null) =>
        new(
            new CourseSelectionResponseClassifier(),
            delay ?? new ImmediateDelay(),
            options ?? new CourseSelectionOptions(2, 20, 60, 3),
            mode);

    private static async Task WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (condition())
            {
                return;
            }

            await Task.Delay(10);
        }

        Assert.True(condition(), "Condition was not met before timeout.");
    }

    private static Course Course(string id) => new() { CourseId = id, Name = $"课程{id}" };

    private static CourseSelectionAttempt Success() =>
        new(HttpStatusCode.OK, "{\"code\":200,\"msg\":\"选课成功\"}");

    private static CourseSelectionAttempt Busy() =>
        new(HttpStatusCode.OK, "{\"code\":500,\"msg\":\"系统繁忙\"}");

    private static CourseSelectionAttempt RateLimited() =>
        new(HttpStatusCode.TooManyRequests, "{\"code\":429,\"msg\":\"请求过于频繁\"}");

    private static TaskCompletionSource NewSignal() =>
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static void UpdateMax(ref int target, int value)
    {
        int observed;
        do
        {
            observed = target;
            if (observed >= value)
            {
                return;
            }
        }
        while (Interlocked.CompareExchange(ref target, value, observed) != observed);
    }

    private sealed class ImmediateDelay : ICourseSelectionDelay
    {
        public TimeSpan GetTransientDelay() => TimeSpan.FromMilliseconds(5);
        public TimeSpan GetNetworkDelay(int failureCount) => TimeSpan.Zero;
        public TimeSpan GetRateLimitDelay(TimeSpan? retryAfter, int failureCount) => retryAfter ?? TimeSpan.Zero;
        public Task WaitAsync(TimeSpan delay, CancellationToken token) => Task.Delay(delay, token);
    }

    private sealed class RecordingDelay : ICourseSelectionDelay
    {
        public ConcurrentBag<TimeSpan> Recorded { get; } = [];
        public TimeSpan GetTransientDelay() => TimeSpan.FromMilliseconds(5);
        public TimeSpan GetNetworkDelay(int failureCount) => TimeSpan.Zero;
        public TimeSpan GetRateLimitDelay(TimeSpan? retryAfter, int failureCount)
        {
            var result = retryAfter ?? TimeSpan.FromMilliseconds(250);
            Recorded.Add(result);
            return result;
        }

        public Task WaitAsync(TimeSpan delay, CancellationToken token)
        {
            Recorded.Add(delay);
            return Task.Delay(delay, token);
        }
    }

    private sealed class ScriptedTransport(
        Func<Course, CancellationToken, Task<CourseSelectionAttempt>> handler)
        : ICourseSelectionTransport
    {
        public Task<CourseSelectionAttempt> SendAsync(Course course, CancellationToken token) =>
            handler(course, token);
    }
}
