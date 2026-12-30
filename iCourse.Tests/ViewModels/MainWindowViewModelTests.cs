using CommunityToolkit.Mvvm.Messaging;
using iCourse.Messages;
using iCourse.Models;
using iCourse.Services;
using iCourse.Tests.Fakes;
using iCourse.ViewModels;

namespace iCourse.Tests.ViewModels;

public sealed class MainWindowViewModelTests
{
    [Fact]
    public void InitialState_HidesProgressAndOnlyAllowsLogin()
    {
        var (viewModel, _, _) = CreateViewModel();

        Assert.False(viewModel.IsProgressVisible);
        Assert.Equal(0, viewModel.ProgressValue);
        Assert.True(viewModel.CanLogin);
        Assert.False(viewModel.AreAfterLoginButtonsVisible);
        Assert.False(viewModel.CanStartSelection);
        Assert.Empty(viewModel.CourseStatuses);
    }

    [Fact]
    public void ScavengeModeToggle_WritesThroughToSharedSelectionMode()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var mode = new CourseSelectionModeState();
        var viewModel = new MainWindowViewModel(
            new FakeApi(),
            new UserCredentials(new FakeAppPaths(root)),
            new FakeDialogService(),
            new ImmediateUiDispatcher(),
            new FakeAppLifetime(),
            new WeakReferenceMessenger(),
            mode);

        Assert.False(viewModel.IsScavengeMode);
        Assert.Equal(CourseSelectionMode.Rush, mode.Mode);
        Assert.False(viewModel.IsSteadyMode);
        Assert.False(mode.IsSteady);

        viewModel.IsScavengeMode = true;
        Assert.Equal(CourseSelectionMode.Scavenge, mode.Mode);

        viewModel.IsScavengeMode = false;
        Assert.Equal(CourseSelectionMode.Rush, mode.Mode);

        viewModel.IsSteadyMode = true;
        Assert.True(mode.IsSteady);
        Assert.False(mode.IsScavenge);

        viewModel.IsSteadyMode = false;
        Assert.False(mode.IsSteady);
    }

    [Fact]
    public void LoginWithoutConfirmedBatch_KeepsLoginAvailableAndSelectionDisabled()
    {
        var (viewModel, messenger, _) = CreateViewModel();

        messenger.Send(new LoginSuccessMessage());

        Assert.True(viewModel.CanLogin);
        Assert.False(viewModel.AreAfterLoginButtonsVisible);
        Assert.False(viewModel.CanStartSelection);
        Assert.False(viewModel.StartSelectCourseCommand.CanExecute(null));

        messenger.Send(new SystemBannerMessage("选课批次设置失败", SystemBannerSeverity.Error));

        Assert.True(viewModel.CanLogin);
        Assert.False(viewModel.CanStartSelection);
    }

    [Fact]
    public void BatchConfirmed_EnablesSelectionOnUiThread()
    {
        var dispatcher = new RecordingDispatcher();
        var (viewModel, messenger, _) = CreateViewModel(dispatcher: dispatcher);

        messenger.Send(new SetBatchFinishedMessage(new BatchInfo { batchId = "batch" }));

        Assert.Equal(1, dispatcher.PostCount);
        Assert.True(viewModel.CanLogin);
        Assert.False(viewModel.AreAfterLoginButtonsVisible);
        dispatcher.Drain();
        Assert.False(viewModel.CanLogin);
        Assert.True(viewModel.AreAfterLoginButtonsVisible);
        Assert.True(viewModel.CanStartSelection);
        Assert.True(viewModel.StartSelectCourseCommand.CanExecute(null));
    }

    [Fact]
    public void EditableCredentials_WriteThroughToInjectedCredentials()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var credentials = new UserCredentials(new FakeAppPaths(root));
        var viewModel = new MainWindowViewModel(
            new FakeApi(),
            credentials,
            new FakeDialogService(),
            new ImmediateUiDispatcher(),
            new FakeAppLifetime(),
            new WeakReferenceMessenger());

        viewModel.Username = "student";
        viewModel.Password = "secret";
        viewModel.AutoLogin = true;
        viewModel.AutoSelectBatch = true;

        Assert.Equal("student", credentials.Username);
        Assert.Equal("secret", credentials.Password);
        Assert.True(credentials.AutoLogin);
        Assert.True(credentials.AutoSelectBatch);
    }

    [Fact]
    public void RunStartedAndRepeatedStatusChanges_KeepOneStableRowPerCourse()
    {
        var (viewModel, messenger, _) = CreateViewModel();
        messenger.Send(new CourseSelectionRunStartedMessage(
            [Snapshot("course-1", CourseSelectionState.Waiting, version: 0)]));

        var originalRow = Assert.Single(viewModel.CourseStatuses);

        messenger.Send(new CourseSelectionStatusChangedMessage(
            Snapshot("course-1", CourseSelectionState.Racing, attemptCount: 1, version: 1)));
        messenger.Send(new CourseSelectionStatusChangedMessage(
            Snapshot("course-1", CourseSelectionState.BackingOff, attemptCount: 2, version: 2)));
        messenger.Send(new CourseSelectionStatusChangedMessage(
            Snapshot("unknown", CourseSelectionState.Racing, version: 1)));

        Assert.Same(originalRow, Assert.Single(viewModel.CourseStatuses));
        Assert.Equal(CourseSelectionState.BackingOff, originalRow.State);
        Assert.Equal("退避中", originalRow.StateText);
        Assert.Equal(2, originalRow.AttemptCount);
    }

    [Fact]
    public void RacingToSucceeded_UpdatesDetailsSummaryAndProgress()
    {
        var (viewModel, messenger, _) = CreateViewModel();
        messenger.Send(new CourseSelectionRunStartedMessage(
            [Snapshot("course-1", CourseSelectionState.Waiting, version: 0)]));
        messenger.Send(new CourseSelectionStatusChangedMessage(
            Snapshot("course-1", CourseSelectionState.Racing, attemptCount: 2, elapsedSeconds: 0.4, latestResult: "正在尝试", version: 1)));
        messenger.Send(new CourseSelectionStatusChangedMessage(
            Snapshot("course-1", CourseSelectionState.Succeeded, attemptCount: 3, elapsedSeconds: 1.24, latestResult: "选课成功", version: 2)));

        var row = Assert.Single(viewModel.CourseStatuses);
        Assert.Equal("成功", row.StateText);
        Assert.Equal(3, row.AttemptCount);
        Assert.Equal("1.2 秒", row.ElapsedText);
        Assert.Equal("选课成功", row.LatestResult);
        Assert.True(row.IsSucceeded);
        Assert.True(row.IsSelected);
        Assert.Equal("已选中", row.SelectedText);
        Assert.False(row.IsRacing);
        Assert.Equal(1, viewModel.TotalCount);
        Assert.Equal(0, viewModel.RunningCount);
        Assert.Equal(1, viewModel.SucceededCount);
        Assert.Equal(0, viewModel.FailedCount);
        Assert.Equal(100, viewModel.ProgressValue);
    }

    [Fact]
    public void RealtimeLogs_AppendInOrderAndClearOnRunStarted()
    {
        var (viewModel, messenger, _) = CreateViewModel();
        messenger.Send(new CourseSelectionRunStartedMessage(
            [Snapshot("course-1", CourseSelectionState.Waiting, version: 0)]));

        messenger.Send(new CourseSelectionLogMessage(
            new CourseSelectionLogEntry("course-1", "高等数学", "选课成功", CourseSelectionDecision.Success, new DateTime(2026, 12, 30, 10, 0, 1))));
        messenger.Send(new CourseSelectionLogMessage(
            new CourseSelectionLogEntry("course-1", "高等数学", "系统繁忙", CourseSelectionDecision.Retry, new DateTime(2026, 12, 30, 10, 0, 2))));

        Assert.Equal(2, viewModel.SelectionLogs.Count);
        Assert.Contains("成功", viewModel.SelectionLogs[0]);
        Assert.Contains("高等数学", viewModel.SelectionLogs[0]);
        Assert.Contains("重试", viewModel.SelectionLogs[1]);
        Assert.Contains("系统繁忙", viewModel.SelectionLogs[1]);

        messenger.Send(new CourseSelectionRunStartedMessage(
            [Snapshot("course-1", CourseSelectionState.Waiting, version: 0)]));
        Assert.Empty(viewModel.SelectionLogs);
    }

    [Fact]
    public void MixedCourseStates_CalculateSummaryAndFinalProgress()
    {
        var (viewModel, messenger, _) = CreateViewModel();
        messenger.Send(new CourseSelectionRunStartedMessage(
        [
            Snapshot("success", CourseSelectionState.Waiting, version: 0),
            Snapshot("failure", CourseSelectionState.Waiting, version: 0),
            Snapshot("running", CourseSelectionState.Waiting, version: 0),
            Snapshot("cancelled", CourseSelectionState.Waiting, version: 0)
        ]));

        messenger.Send(new CourseSelectionStatusChangedMessage(Snapshot("success", CourseSelectionState.Succeeded, version: 1)));
        messenger.Send(new CourseSelectionStatusChangedMessage(Snapshot("failure", CourseSelectionState.Failed, version: 1)));
        messenger.Send(new CourseSelectionStatusChangedMessage(Snapshot("running", CourseSelectionState.Racing, version: 1)));
        messenger.Send(new CourseSelectionStatusChangedMessage(Snapshot("cancelled", CourseSelectionState.Cancelled, version: 1)));

        Assert.Equal(4, viewModel.TotalCount);
        Assert.Equal(1, viewModel.RunningCount);
        Assert.Equal(1, viewModel.SucceededCount);
        Assert.Equal(1, viewModel.FailedCount);
        Assert.Equal(75, viewModel.ProgressValue);
        Assert.True(viewModel.IsProgressVisible);
    }

    [Fact]
    public void StatusItem_IgnoresStaleAndPostFinalRegressionsButAcceptsSameFinalRefresh()
    {
        var item = new CourseSelectionStatusItem(
            Snapshot("course-1", CourseSelectionState.Waiting, latestResult: "等待开始", version: 0));
        var changedProperties = new List<string?>();
        item.PropertyChanged += (_, args) => changedProperties.Add(args.PropertyName);

        item.Apply(Snapshot("course-1", CourseSelectionState.Racing, attemptCount: 2, version: 2));
        item.Apply(Snapshot("course-1", CourseSelectionState.BackingOff, attemptCount: 1, version: 1));

        Assert.Equal(CourseSelectionState.Racing, item.State);
        Assert.Equal(2, item.Version);

        item.Apply(Snapshot("course-1", CourseSelectionState.Succeeded, latestResult: "完成", version: 3));
        item.Apply(Snapshot("course-1", CourseSelectionState.Racing, latestResult: "不应回退", version: 4));

        Assert.Equal(CourseSelectionState.Succeeded, item.State);
        Assert.Equal("完成", item.LatestResult);
        Assert.Equal(3, item.Version);

        item.Apply(Snapshot("course-1", CourseSelectionState.Succeeded, attemptCount: 3, latestResult: "完成（已确认）", version: 4));

        Assert.Equal(4, item.Version);
        Assert.Equal("完成（已确认）", item.LatestResult);
        Assert.Contains(nameof(CourseSelectionStatusItem.StateText), changedProperties);
        Assert.Contains(nameof(CourseSelectionStatusItem.IsSucceeded), changedProperties);
    }

    [Fact]
    public async Task SelectionMessages_PostToDispatcherBeforeMutatingUiState()
    {
        var dispatcher = new RecordingDispatcher();
        var (viewModel, messenger, _) = CreateViewModel(dispatcher: dispatcher);
        var senderThreadId = -1;

        await Task.Run(() =>
        {
            senderThreadId = Environment.CurrentManagedThreadId;
            messenger.Send(new CourseSelectionRunStartedMessage(
                [Snapshot("course-1", CourseSelectionState.Waiting, version: 0)]));
        });

        Assert.Equal(1, dispatcher.PostCount);
        Assert.Equal(senderThreadId, Assert.Single(dispatcher.PostingThreadIds));
        Assert.Empty(viewModel.CourseStatuses);
        dispatcher.Drain();
        Assert.Single(viewModel.CourseStatuses);

        messenger.Send(new CourseSelectionStatusChangedMessage(
            Snapshot("course-1", CourseSelectionState.Racing, version: 1)));
        Assert.Equal(2, dispatcher.PostCount);
        Assert.Equal(CourseSelectionState.Waiting, viewModel.CourseStatuses[0].State);
        dispatcher.Drain();
        Assert.Equal(CourseSelectionState.Racing, viewModel.CourseStatuses[0].State);

        messenger.Send(new SystemBannerMessage("请稍候", SystemBannerSeverity.Warning));
        Assert.Equal(3, dispatcher.PostCount);
        Assert.False(viewModel.IsBannerVisible);
        dispatcher.Drain();
        Assert.True(viewModel.IsBannerVisible);

        messenger.Send(new CourseSelectionRunCompletedMessage(false));
        Assert.Equal(4, dispatcher.PostCount);
        Assert.True(viewModel.IsSelectionRunning);
        dispatcher.Drain();
        Assert.False(viewModel.IsSelectionRunning);
    }

    [Fact]
    public void BannerMessages_RunStartAndCancellation_UpdateBannerState()
    {
        var (viewModel, messenger, _) = CreateViewModel();

        messenger.Send(new SystemBannerMessage("网络拥堵", SystemBannerSeverity.Warning));
        Assert.True(viewModel.IsBannerVisible);
        Assert.Equal("网络拥堵", viewModel.BannerText);

        messenger.Send(new CourseSelectionRunStartedMessage(
            [Snapshot("course-1", CourseSelectionState.Waiting, version: 0)]));
        Assert.False(viewModel.IsBannerVisible);
        Assert.Equal(string.Empty, viewModel.BannerText);

        messenger.Send(new CourseSelectionRunCompletedMessage(true));
        Assert.True(viewModel.IsBannerVisible);
        Assert.Equal("选课任务已停止", viewModel.BannerText);

        messenger.Send(new SystemBannerMessage(string.Empty));
        Assert.False(viewModel.IsBannerVisible);
    }

    [Theory]
    [InlineData(SystemBannerSeverity.Info, true, false, false)]
    [InlineData(SystemBannerSeverity.Warning, false, true, false)]
    [InlineData(SystemBannerSeverity.Error, false, false, true)]
    public void BannerSeverity_ExposesExactlyOneSemanticFlag(
        SystemBannerSeverity severity,
        bool expectedInfo,
        bool expectedWarning,
        bool expectedError)
    {
        var (viewModel, messenger, _) = CreateViewModel();

        messenger.Send(new SystemBannerMessage("状态说明", severity));

        Assert.Equal(expectedInfo, viewModel.IsBannerInfo);
        Assert.Equal(expectedWarning, viewModel.IsBannerWarning);
        Assert.Equal(expectedError, viewModel.IsBannerError);
    }

    [Fact]
    public void BannerSeverityChanges_NotifyAllSemanticFlags()
    {
        var (viewModel, messenger, _) = CreateViewModel();
        var changedProperties = new List<string?>();
        viewModel.PropertyChanged += (_, args) => changedProperties.Add(args.PropertyName);

        messenger.Send(new SystemBannerMessage("网络拥堵", SystemBannerSeverity.Warning));

        Assert.Contains("IsBannerInfo", changedProperties);
        Assert.Contains("IsBannerWarning", changedProperties);
        Assert.Contains("IsBannerError", changedProperties);
    }

    [Fact]
    public async Task StartWhileFavoritePrefetchIsPending_ShowsInfoAndRejectsDuplicate()
    {
        var api = new FakeApi();
        api.HoldStartOpen();
        var (viewModel, messenger, _) = CreateViewModel(api: api);
        messenger.Send(new SetBatchFinishedMessage(new BatchInfo { batchId = "batch" }));
        messenger.Send(new SystemBannerMessage("旧错误", SystemBannerSeverity.Error));

        var firstStart = viewModel.StartSelectCourseCommand.ExecuteAsync(null);

        try
        {
            Assert.True(viewModel.IsSelectionRunning);
            Assert.True(viewModel.IsBannerVisible);
            Assert.Equal("正在开抢…", viewModel.BannerText);
            Assert.Equal(SystemBannerSeverity.Info, viewModel.BannerSeverity);
            Assert.True(viewModel.IsBannerInfo);

            await viewModel.StartSelectCourseCommand.ExecuteAsync(null);
            Assert.Equal(1, api.StartCallCount);
        }
        finally
        {
            api.CompleteStart();
            await firstStart;
        }
    }

    [Fact]
    public async Task StartPreventsDuplicatesStopDelegatesAndCanStartTracksBatchAndRun()
    {
        var api = new FakeApi();
        api.HoldStartOpen();
        var (viewModel, messenger, _) = CreateViewModel(api: api);

        messenger.Send(new SetBatchFinishedMessage(new BatchInfo { batchId = "batch" }));
        Assert.False(viewModel.CanLogin);
        Assert.True(viewModel.AreAfterLoginButtonsVisible);
        Assert.True(viewModel.CanStartSelection);

        var firstStart = viewModel.StartSelectCourseCommand.ExecuteAsync(null);
        Assert.True(viewModel.IsSelectionRunning);
        Assert.False(viewModel.CanStartSelection);

        await viewModel.StartSelectCourseCommand.ExecuteAsync(null);
        Assert.Equal(1, api.StartCallCount);

        viewModel.StopSelectCourseCommand.Execute(null);
        Assert.Equal(1, api.StopCallCount);

        api.CompleteStart();
        await firstStart;

        Assert.False(viewModel.IsSelectionRunning);
        Assert.True(viewModel.CanStartSelection);
    }

    [Fact]
    public void EmptyRun_HasZeroProgressAndHiddenProgressBar()
    {
        var (viewModel, messenger, _) = CreateViewModel();

        messenger.Send(new CourseSelectionRunStartedMessage([]));

        Assert.Equal(0, viewModel.TotalCount);
        Assert.Equal(0, viewModel.ProgressValue);
        Assert.False(viewModel.IsProgressVisible);
    }

    [Fact]
    public async Task CacheFavoriteCourses_FetchesOnceAndCachesFullList()
    {
        var api = new FakeApi();
        api.Favorites.AddRange([Course("c1", "课程1"), Course("c2", "课程2")]);
        var (viewModel, messenger, _) = CreateViewModel(api: api);
        messenger.Send(new SetBatchFinishedMessage(new BatchInfo { batchId = "batch" }));

        await viewModel.CacheFavoriteCoursesCommand.ExecuteAsync(null);

        Assert.Equal(1, api.FavoriteFetchCount);
        Assert.Equal(["c1", "c2"], api.CachedFavoriteCourses?.Select(c => c.CourseId));
        Assert.Equal("已缓存 2 门收藏", viewModel.CachedFavoriteSummary);
    }

    [Fact]
    public async Task SelectCourses_UsesCachedFavoritesWithoutNetwork()
    {
        var api = new FakeApi();
        api.Favorites.AddRange([Course("c1", "课程1"), Course("c2", "课程2"), Course("c3", "课程3")]);
        var dialogs = new FakeDialogService
        {
            SelectionResult = [api.Favorites[0], api.Favorites[2]]
        };
        var credentials = CreateCredentials();
        var (viewModel, messenger, _) = CreateViewModel(api: api, dialogs: dialogs, credentials: credentials);
        messenger.Send(new SetBatchFinishedMessage(new BatchInfo { batchId = "batch" }));

        await viewModel.CacheFavoriteCoursesCommand.ExecuteAsync(null);
        var fetchesAfterCache = api.FavoriteFetchCount;
        await viewModel.SelectCoursesCommand.ExecuteAsync(null);

        Assert.Equal(fetchesAfterCache, api.FavoriteFetchCount);
        Assert.Equal(["c1", "c3"], credentials.SelectedCourseIds);
        Assert.Equal("已选 2/3 门", viewModel.SelectedCourseSummary);
        Assert.Equal(3, dialogs.SelectableCourses?.Count);
        Assert.Equal(["c1", "c3"], api.CachedSelectedCourses?.Select(c => c.CourseId));
    }

    [Fact]
    public async Task SelectCourses_BeforeCaching_WarnsAndDoesNotFetch()
    {
        var api = new FakeApi();
        var (viewModel, messenger, _) = CreateViewModel(api: api);
        messenger.Send(new SetBatchFinishedMessage(new BatchInfo { batchId = "batch" }));

        await viewModel.SelectCoursesCommand.ExecuteAsync(null);

        Assert.Equal(0, api.FavoriteFetchCount);
        Assert.Contains("缓存收藏课程", viewModel.BannerText);
        Assert.Null(api.CachedSelectedCourses);
    }

    [Fact]
    public async Task SelectCourses_Cancel_LeavesSelectionUnchanged()
    {
        var api = new FakeApi();
        api.Favorites.Add(Course("c1", "课程1"));
        var dialogs = new FakeDialogService { SelectionResult = null };
        var credentials = CreateCredentials();
        var (viewModel, messenger, _) = CreateViewModel(api: api, dialogs: dialogs, credentials: credentials);
        messenger.Send(new SetBatchFinishedMessage(new BatchInfo { batchId = "batch" }));

        await viewModel.CacheFavoriteCoursesCommand.ExecuteAsync(null);
        await viewModel.SelectCoursesCommand.ExecuteAsync(null);

        Assert.Null(credentials.SelectedCourseIds);
        Assert.Equal("尚未选择要抢的课程", viewModel.SelectedCourseSummary);
        Assert.Null(api.CachedSelectedCourses);
        Assert.False(viewModel.IsBannerVisible);
    }

    [Fact]
    public async Task SelectCourses_CanBeRepeatedAfterConfirm()
    {
        var api = new FakeApi();
        api.Favorites.AddRange([Course("c1", "课程1"), Course("c2", "课程2")]);
        var dialogs = new FakeDialogService
        {
            SelectionResult = [api.Favorites[0]]
        };
        var credentials = CreateCredentials();
        var (viewModel, messenger, _) = CreateViewModel(api: api, dialogs: dialogs, credentials: credentials);
        messenger.Send(new SetBatchFinishedMessage(new BatchInfo { batchId = "batch" }));

        await viewModel.CacheFavoriteCoursesCommand.ExecuteAsync(null);
        await viewModel.SelectCoursesCommand.ExecuteAsync(null);
        dialogs.SelectionResult = [api.Favorites[1]];
        await viewModel.SelectCoursesCommand.ExecuteAsync(null);

        Assert.Equal(["c2"], credentials.SelectedCourseIds);
        Assert.Equal("已选 1/2 门", viewModel.SelectedCourseSummary);
    }

    [Fact]
    public async Task SelectCourses_AfterEarlyFailedClick_WorksOnceCached()
    {
        var api = new FakeApi();
        api.Favorites.Add(Course("c1", "课程1"));
        var dialogs = new FakeDialogService();
        var credentials = CreateCredentials();
        var (viewModel, messenger, _) = CreateViewModel(api: api, dialogs: dialogs, credentials: credentials);
        messenger.Send(new SetBatchFinishedMessage(new BatchInfo { batchId = "batch" }));

        // 未缓存先点一次（提示后返回），随后缓存再选，应能正常弹出并选择
        await viewModel.SelectCoursesCommand.ExecuteAsync(null);
        await viewModel.CacheFavoriteCoursesCommand.ExecuteAsync(null);
        dialogs.SelectionResult = [api.Favorites[0]];
        await viewModel.SelectCoursesCommand.ExecuteAsync(null);

        Assert.Equal(["c1"], credentials.SelectedCourseIds);
        Assert.Equal(1, api.FavoriteFetchCount);
    }

    [Fact]
    public async Task CompareCachedFavorites_ShowsChangedDetails()
    {
        var comparison = new FavoriteCacheComparison(
            true, true, 1, 1, 0, 0,
            [new SecretValChange("c1", "课程1", "old-secret", "new-secret")]);
        var api = new FakeApi { ComparisonResult = comparison };
        var dialogs = new FakeDialogService();
        var (viewModel, messenger, _) = CreateViewModel(api: api, dialogs: dialogs);
        messenger.Send(new SetBatchFinishedMessage(new BatchInfo { batchId = "batch" }));

        await viewModel.CompareCachedFavoritesCommand.ExecuteAsync(null);

        Assert.Equal("两次缓存 secretVal 对比", dialogs.LastMessageTitle);
        Assert.Contains("secretVal 变化 1 门", dialogs.LastMessageBody);
        Assert.Contains("课程1", dialogs.LastMessageBody);
        Assert.Contains("old-secret", dialogs.LastMessageBody);
        Assert.Contains("new-secret", dialogs.LastMessageBody);
        Assert.Contains("值变化不代表旧 secretVal 已失效", dialogs.LastMessageBody);
    }

    [Fact]
    public async Task CompareCachedFavorites_AllSameShowsUnchanged()
    {
        var comparison = new FavoriteCacheComparison(true, true, 2, 0, 0, 0, []);
        var api = new FakeApi { ComparisonResult = comparison };
        var dialogs = new FakeDialogService();
        var (viewModel, messenger, _) = CreateViewModel(api: api, dialogs: dialogs);
        messenger.Send(new SetBatchFinishedMessage(new BatchInfo { batchId = "batch" }));

        await viewModel.CompareCachedFavoritesCommand.ExecuteAsync(null);

        Assert.Contains("完全一致", dialogs.LastMessageBody);
        Assert.Contains("重登后未变化", dialogs.LastMessageBody);
    }

    [Fact]
    public async Task CompareCachedFavorites_CanBeCalledRepeatedly()
    {
        var comparison = new FavoriteCacheComparison(true, true, 2, 0, 0, 0, []);
        var api = new FakeApi { ComparisonResult = comparison };
        var dialogs = new FakeDialogService();
        var (viewModel, messenger, _) = CreateViewModel(api: api, dialogs: dialogs);
        messenger.Send(new SetBatchFinishedMessage(new BatchInfo { batchId = "batch" }));

        await viewModel.CompareCachedFavoritesCommand.ExecuteAsync(null);
        await viewModel.CompareCachedFavoritesCommand.ExecuteAsync(null);

        Assert.Contains("完全一致", dialogs.LastMessageBody);
    }

    [Fact]
    public void SessionWarningReceived_ShowsInlineNoticeWithoutRestarting()
    {
        var lifetime = new FakeAppLifetime();
        var (viewModel, messenger, _) = CreateViewModel(appLifetime: lifetime);

        Assert.False(viewModel.IsSessionWarningVisible);
        Assert.Equal(0, lifetime.RestartCount);

        messenger.Send(new SessionExpiryWarningMessage());

        Assert.True(viewModel.IsSessionWarningVisible);
        Assert.Equal(0, lifetime.RestartCount);
    }

    [Fact]
    public void RestartApplicationCommand_RestartsAndDismissSessionWarning()
    {
        var lifetime = new FakeAppLifetime();
        var (viewModel, messenger, _) = CreateViewModel(appLifetime: lifetime);
        messenger.Send(new SessionExpiryWarningMessage());

        viewModel.RestartApplicationCommand.Execute(null);

        Assert.Equal(1, lifetime.RestartCount);
    }

    [Fact]
    public void DismissSessionWarningCommand_HidesNoticeWithoutRestarting()
    {
        var lifetime = new FakeAppLifetime();
        var (viewModel, messenger, _) = CreateViewModel(appLifetime: lifetime);
        messenger.Send(new SessionExpiryWarningMessage());

        viewModel.DismissSessionWarningCommand.Execute(null);

        Assert.False(viewModel.IsSessionWarningVisible);
        Assert.Equal(0, lifetime.RestartCount);
    }

    [Fact]
    public async Task StartWithCachedCourses_DoesNotFetchFavoritesAtStart()
    {
        var api = new FakeApi();
        api.SetSelectedCourses([Course("c2", "课程2")]);
        var credentials = CreateCredentials(["c2"]);
        var (viewModel, messenger, _) = CreateViewModel(api: api, credentials: credentials);
        messenger.Send(new SetBatchFinishedMessage(new BatchInfo { batchId = "batch" }));

        await viewModel.StartSelectCourseCommand.ExecuteAsync(null);

        Assert.Equal(1, api.StartCallCount);
        Assert.Equal(0, api.FavoriteFetchCount);
        Assert.Equal("c2", Assert.Single(api.CachedSelectedCourses!).CourseId);
    }

    [Fact]
    public async Task StartWithoutSelection_PassesNullToPreserveFullFavoriteBehavior()
    {
        var api = new FakeApi();
        var (viewModel, messenger, _) = CreateViewModel(api: api);
        messenger.Send(new SetBatchFinishedMessage(new BatchInfo { batchId = "batch" }));

        await viewModel.StartSelectCourseCommand.ExecuteAsync(null);

        Assert.Equal(1, api.StartCallCount);
        Assert.Null(api.LastSelectedCourses);
    }

    [Fact]
    public async Task StartAfterRestartWithoutCache_WarnsAndDoesNotFetchFavorites()
    {
        var api = new FakeApi();
        api.Favorites.Add(Course("c1", "课程1"));
        var credentials = CreateCredentials(["c1"]);
        var (viewModel, messenger, _) = CreateViewModel(api: api, credentials: credentials);
        messenger.Send(new SetBatchFinishedMessage(new BatchInfo { batchId = "batch" }));

        await viewModel.StartSelectCourseCommand.ExecuteAsync(null);

        Assert.Equal(0, api.StartCallCount);
        Assert.Equal(0, api.FavoriteFetchCount);
        Assert.Contains("缓存收藏课程", viewModel.BannerText);
        Assert.False(viewModel.IsSelectionRunning);
    }

    private static Course Course(string courseId, string name) =>
        new() { CourseId = courseId, Name = name, TeacherName = string.Empty, ClassLocation = string.Empty };

    private static UserCredentials CreateCredentials(List<string>? selectedCourseIds = null)
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return new UserCredentials(new FakeAppPaths(root)) { SelectedCourseIds = selectedCourseIds };
    }

    private static (MainWindowViewModel ViewModel, WeakReferenceMessenger Messenger, FakeApi Api) CreateViewModel(
        FakeApi? api = null,
        IUiDispatcher? dispatcher = null,
        FakeDialogService? dialogs = null,
        UserCredentials? credentials = null,
        IAppLifetime? appLifetime = null)
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);

        api ??= new FakeApi();
        dispatcher ??= new ImmediateUiDispatcher();
        dialogs ??= new FakeDialogService();
        var messenger = new WeakReferenceMessenger();
        credentials ??= new UserCredentials(new FakeAppPaths(root));
        var viewModel = new MainWindowViewModel(
            api,
            credentials,
            dialogs,
            dispatcher,
            appLifetime ?? new FakeAppLifetime(),
            messenger);

        return (viewModel, messenger, api);
    }

    private static CourseSelectionSnapshot Snapshot(
        string courseId,
        CourseSelectionState state,
        int attemptCount = 0,
        double elapsedSeconds = 0,
        string latestResult = "状态更新",
        long version = 0) =>
        new(
            courseId,
            $"课程 {courseId}",
            state,
            attemptCount,
            TimeSpan.FromSeconds(elapsedSeconds),
            latestResult,
            version);

    private sealed class RecordingDispatcher : IUiDispatcher
    {
        private readonly Queue<Action> actions = new();

        public int PostCount { get; private set; }
        public List<int> PostingThreadIds { get; } = [];

        public void Post(Action action)
        {
            PostCount++;
            PostingThreadIds.Add(Environment.CurrentManagedThreadId);
            actions.Enqueue(action);
        }

        public void Drain()
        {
            while (actions.TryDequeue(out var action))
            {
                action();
            }
        }
    }

    private sealed class FakeAppLifetime : IAppLifetime
    {
        public int RestartCount { get; private set; }
        public int ShutdownCount { get; private set; }

        public void Restart() => RestartCount++;
        public void Shutdown() => ShutdownCount++;
    }

    private sealed class FakeApi : IJLUiCourseApi
    {
        private TaskCompletionSource<bool>? startCompletion;

        public int StartCallCount { get; private set; }
        public int StopCallCount { get; private set; }
        public int FavoriteFetchCount { get; private set; }
        public List<Course> Favorites { get; } = [];
        public IReadOnlyList<Course>? LastSelectedCourses { get; private set; }
        public IReadOnlyList<Course>? CachedFavoriteCourses { get; private set; }
        public IReadOnlyList<Course>? CachedSelectedCourses { get; private set; }

        public Task AddToFavoritesAsync(Course course) => Task.CompletedTask;
        public Task LoginAsync(string username, string password) => Task.CompletedTask;
        public void SetSelectedCourses(IReadOnlyList<Course> courses) => CachedSelectedCourses = courses.ToList();
        public IReadOnlyList<Course>? GetCachedSelectedCourses() => CachedSelectedCourses;
        public IReadOnlyList<Course>? GetCachedFavoriteCourses() => CachedFavoriteCourses;
        public FavoriteCacheComparison ComparisonResult { get; set; } =
            new(false, false, 0, 0, 0, 0, []);
        public FavoriteCacheComparison CompareFavoriteCaches() => ComparisonResult;
        public Task<List<Course>> GetFavoriteCoursesAsync()
        {
            FavoriteFetchCount++;
            CachedFavoriteCourses = Favorites.ToList();
            return Task.FromResult(Favorites);
        }
        public Task<List<Course>> QueryCoursesAsync(int index, int pageMaxSize) => Task.FromResult(new List<Course>());
        public Task<List<Course>> QueryCoursesAsync(int index, int pageMaxSize, string key) => Task.FromResult(new List<Course>());
        public Task SetBatchIdAsync(BatchInfo batch) => Task.CompletedTask;

        public Task StartSelectClassAsync(IReadOnlyList<Course>? selectedCourses = null)
        {
            StartCallCount++;
            LastSelectedCourses = selectedCourses;
            return startCompletion?.Task ?? Task.CompletedTask;
        }

        public void StopSelectClass()
        {
            StopCallCount++;
        }

        public void HoldStartOpen()
        {
            startCompletion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        public void CompleteStart()
        {
            startCompletion?.SetResult(true);
        }
    }

    private sealed class FakeDialogService : IDialogService
    {
        public IReadOnlyList<Course>? SelectableCourses { get; set; }
        public List<Course>? SelectionResult { get; set; }
        public string? LastMessageTitle { get; private set; }
        public string? LastMessageBody { get; private set; }

        public Task<BatchInfo?> SelectBatchAsync(IReadOnlyList<BatchInfo> batches) => Task.FromResult<BatchInfo?>(null);
        public Task<List<Course>?> SelectFavoriteCoursesAsync(
            IReadOnlyList<Course> favorites,
            IReadOnlyCollection<string>? selectedCourseIds = null)
        {
            SelectableCourses = favorites;
            return Task.FromResult(SelectionResult);
        }
        public Task<string?> ShowCaptchaAsync(string base64Image) => Task.FromResult<string?>(null);
        public Task ShowMessageAsync(string title, string message)
        {
            LastMessageTitle = title;
            LastMessageBody = message;
            return Task.CompletedTask;
        }
        public Task ShowQueryCoursesAsync() => Task.CompletedTask;
    }
}
