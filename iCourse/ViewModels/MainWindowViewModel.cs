using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using iCourse.Messages;
using iCourse.Models;
using iCourse.Services;
using System.Collections.ObjectModel;
using System.Threading;
using System.Threading.Tasks;

namespace iCourse.ViewModels;

public partial class MainWindowViewModel : ObservableObject
{
    private readonly IJLUiCourseApi api;
    private readonly UserCredentials credentials;
    private readonly IDialogService dialogs;
    private readonly IUiDispatcher dispatcher;
    private readonly IAppLifetime appLifetime;
    private readonly CourseSelectionModeState selectionMode;
    private readonly Dictionary<string, CourseSelectionStatusItem> statusByCourseId = [];
    private int startInProgress;
    private int selectCoursesInProgress;
    private int cacheFavoritesInProgress;
    private int compareCachesInProgress;

    [ObservableProperty]
    private bool canLogin = true;

    [ObservableProperty]
    private double progressValue;

    [ObservableProperty]
    private bool isProgressVisible;

    [ObservableProperty]
    private string username = string.Empty;

    [ObservableProperty]
    private string password = string.Empty;

    [ObservableProperty]
    private bool autoLogin;

    [ObservableProperty]
    private bool autoSelectBatch;

    [ObservableProperty]
    private bool isScavengeMode;

    [ObservableProperty]
    private bool isSteadyMode;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanStartSelection))]
    [NotifyCanExecuteChangedFor(nameof(StartSelectCourseCommand))]
    [NotifyCanExecuteChangedFor(nameof(SelectCoursesCommand))]
    [NotifyCanExecuteChangedFor(nameof(CacheFavoriteCoursesCommand))]
    [NotifyCanExecuteChangedFor(nameof(CompareCachedFavoritesCommand))]
    private bool areAfterLoginButtonsVisible;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanStartSelection))]
    [NotifyCanExecuteChangedFor(nameof(StartSelectCourseCommand))]
    [NotifyCanExecuteChangedFor(nameof(SelectCoursesCommand))]
    [NotifyCanExecuteChangedFor(nameof(CacheFavoriteCoursesCommand))]
    [NotifyCanExecuteChangedFor(nameof(CompareCachedFavoritesCommand))]
    private bool isSelectionRunning;

    [ObservableProperty]
    private int totalCount;

    [ObservableProperty]
    private int runningCount;

    [ObservableProperty]
    private int succeededCount;

    [ObservableProperty]
    private int failedCount;

    [ObservableProperty]
    private string bannerText = string.Empty;

    [ObservableProperty]
    private bool isBannerVisible;

    [ObservableProperty]
    private bool isSessionWarningVisible;

    [ObservableProperty]
    private string cachedFavoriteSummary = "尚未缓存收藏";

    [ObservableProperty]
    private string selectedCourseSummary = "尚未选择要抢的课程";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBannerInfo))]
    [NotifyPropertyChangedFor(nameof(IsBannerWarning))]
    [NotifyPropertyChangedFor(nameof(IsBannerError))]
    private SystemBannerSeverity bannerSeverity;

    public MainWindowViewModel(
        IJLUiCourseApi api,
        UserCredentials credentials,
        IDialogService dialogs,
        IUiDispatcher dispatcher,
        IAppLifetime appLifetime,
        IMessenger messenger,
        CourseSelectionModeState? selectionMode = null)
    {
        this.api = api;
        this.credentials = credentials;
        this.dialogs = dialogs;
        this.dispatcher = dispatcher;
        this.appLifetime = appLifetime;
        this.selectionMode = selectionMode ?? new CourseSelectionModeState();

        IsScavengeMode = this.selectionMode.IsScavenge;
        IsSteadyMode = this.selectionMode.IsSteady;

        AutoLogin = credentials.AutoLogin;
        AutoSelectBatch = credentials.AutoSelectBatch;
        CachedFavoriteSummary = "尚未缓存收藏";
        SelectedCourseSummary = "尚未选择要抢的课程";

        messenger.Register<SetBatchFinishedMessage>(this, BatchSelectionFinished);
        messenger.Register<CourseSelectionRunStartedMessage>(this, CourseSelectionRunStarted);
        messenger.Register<CourseSelectionStatusChangedMessage>(this, CourseSelectionStatusChanged);
        messenger.Register<CourseSelectionLogMessage>(this, CourseSelectionLogReceived);
        messenger.Register<CourseSelectionRunCompletedMessage>(this, CourseSelectionRunCompleted);
        messenger.Register<SystemBannerMessage>(this, SystemBannerReceived);
        messenger.Register<SessionExpiryWarningMessage>(this, SessionWarningReceived);

        if (credentials.AutoLogin && !string.IsNullOrEmpty(credentials.Username) && !string.IsNullOrEmpty(credentials.Password))
        {
            Username = credentials.Username;
            Password = credentials.Password;
            _ = Login();
        }
    }

    private const int MaxLogEntries = 500;

    public ObservableCollection<CourseSelectionStatusItem> CourseStatuses { get; } = [];

    public ObservableCollection<string> SelectionLogs { get; } = [];

    public bool CanStartSelection => AreAfterLoginButtonsVisible && !IsSelectionRunning;

    public bool IsBannerInfo => BannerSeverity == SystemBannerSeverity.Info;

    public bool IsBannerWarning => BannerSeverity == SystemBannerSeverity.Warning;

    public bool IsBannerError => BannerSeverity == SystemBannerSeverity.Error;

    partial void OnIsScavengeModeChanged(bool value) =>
        selectionMode.Mode = value
            ? CourseSelectionMode.Scavenge
            : CourseSelectionMode.Rush;

    partial void OnIsSteadyModeChanged(bool value) =>
        selectionMode.IsSteady = value;

    [RelayCommand]
    private async Task Login()
    {
        if (string.IsNullOrWhiteSpace(Username) || string.IsNullOrWhiteSpace(Password))
        {
            await dialogs.ShowMessageAsync("提示", "请输入账号或密码!");
            return;
        }

        _ = api.LoginAsync(Username, Password);
    }

    [RelayCommand(CanExecute = nameof(CanStartSelection))]
    private async Task CacheFavoriteCourses()
    {
        if (!CanStartSelection || Interlocked.CompareExchange(ref cacheFavoritesInProgress, 1, 0) != 0)
        {
            return;
        }

        dispatcher.Post(() => ShowBanner("正在读取并缓存收藏课程…", SystemBannerSeverity.Info));

        try
        {
            var favorites = await api.GetFavoriteCoursesAsync();
            if (favorites.Count == 0)
            {
                dispatcher.Post(() => ShowBanner("收藏中没有可选课程", SystemBannerSeverity.Warning));
                return;
            }

            dispatcher.Post(() =>
            {
                CachedFavoriteSummary = $"已缓存 {favorites.Count} 门收藏";
                ShowBanner(
                    $"已缓存 {favorites.Count} 门收藏，现在可点「选择要抢的课程」挑选（不联网）",
                    SystemBannerSeverity.Info);
            });
        }
        catch (Exception exception)
        {
            dispatcher.Post(() => ShowBanner(
                $"读取收藏失败：{exception.Message}",
                SystemBannerSeverity.Error));
        }
        finally
        {
            Interlocked.Exchange(ref cacheFavoritesInProgress, 0);
        }
    }

    [RelayCommand(CanExecute = nameof(CanStartSelection))]
    private async Task CompareCachedFavorites()
    {
        if (!CanStartSelection || Interlocked.CompareExchange(ref compareCachesInProgress, 1, 0) != 0)
        {
            return;
        }

        try
        {
            var comparison = api.CompareFavoriteCaches();
            var message = FormatCacheComparison(comparison);
            await dialogs.ShowMessageAsync("两次缓存 secretVal 对比", message);
        }
        finally
        {
            Interlocked.Exchange(ref compareCachesInProgress, 0);
        }
    }

    internal static string FormatCacheComparison(FavoriteCacheComparison comparison)
    {
        if (!comparison.HasPrevious || !comparison.HasCurrent)
        {
            return "还没有两次缓存可对比。请先缓存收藏课程，并重新登录一次（会自动刷新缓存），再点此按钮查看两次 secretVal 是否一致。";
        }

        var header = comparison.AllSame
            ? $"两次缓存的 secretVal 完全一致（共 {comparison.MatchCount} 门），重登后未变化。"
            : $"一次一致 {comparison.MatchCount} 门，secretVal 变化 {comparison.ChangedCount} 门，" +
              $"仅上次有 {comparison.OnlyPreviousCount} 门，仅本次有 {comparison.OnlyCurrentCount} 门。";

        if (comparison.ChangedCount == 0)
        {
            return header;
        }

        var lines = comparison.Changes.Select(change =>
            $"• {change.Name}：上次 {change.PreviousSecretVal} → 本次 {change.CurrentSecretVal}");
        return header + "\n\n变化明细：\n" + string.Join("\n", lines) + NoteFooter;
    }

    private const string NoteFooter =
        "\n\n注：对比的是最近两次写入的缓存（登录自动刷新、手动缓存或重启后恢复都会产生新快照）。" +
        "值变化不代表旧 secretVal 已失效，是否有效以实际抢课结果为准。";

    [RelayCommand(CanExecute = nameof(CanStartSelection))]
    private async Task SelectCourses()
    {
        if (!CanStartSelection || Interlocked.CompareExchange(ref selectCoursesInProgress, 1, 0) != 0)
        {
            return;
        }

        try
        {
            // 纯本地：只从已缓存的收藏里勾选，绝不再请求收藏列表。
            var favorites = api.GetCachedFavoriteCourses();
            if (favorites is null || favorites.Count == 0)
            {
                dispatcher.Post(() => ShowBanner(
                    "请先点「缓存收藏课程」获取收藏列表，再挑选要抢的课程",
                    SystemBannerSeverity.Warning));
                return;
            }

            var selected = await dialogs.SelectFavoriteCoursesAsync(
                favorites,
                credentials.SelectedCourseIds);
            if (selected is null)
            {
                dispatcher.Post(() => ClearBanner());
                return;
            }

            credentials.SelectedCourseIds = selected.Select(course => course.CourseId).ToList();
            api.SetSelectedCourses(selected);
            dispatcher.Post(() =>
            {
                SelectedCourseSummary = selected.Count == favorites.Count
                    ? "全部收藏"
                    : $"已选 {selected.Count}/{favorites.Count} 门";
                ShowBanner(
                    $"已选 {selected.Count} 门课程，开抢时不再拉取列表，直接点「开始选课」即可",
                    SystemBannerSeverity.Info);
            });
        }
        finally
        {
            Interlocked.Exchange(ref selectCoursesInProgress, 0);
        }
    }

    [RelayCommand(CanExecute = nameof(CanStartSelection))]
    private async Task StartSelectCourse()
    {
        if (!CanStartSelection || Interlocked.CompareExchange(ref startInProgress, 1, 0) != 0)
        {
            return;
        }

        dispatcher.Post(() =>
        {
            IsSelectionRunning = true;
            ShowBanner("正在开抢…", SystemBannerSeverity.Info);
        });

        try
        {
            // 开抢时绝不再请求收藏列表：只使用用户提前缓存并选好的课程。
            // 若尚未缓存并选好（如刚重启），先提示，不临时拉列表。
            if (api.GetCachedSelectedCourses() is null &&
                (credentials.SelectedCourseIds is not null ||
                 api.GetCachedFavoriteCourses() is not null))
            {
                dispatcher.Post(() => ShowBanner(
                    "重启后需先点「缓存收藏课程」，再点「选择要抢的课程」；开抢不再临时拉列表",
                    SystemBannerSeverity.Warning));
                return;
            }

            await api.StartSelectClassAsync();
        }
        catch (Exception exception)
        {
            dispatcher.Post(() => ShowBanner(
                $"选课任务异常：{exception.Message}",
                SystemBannerSeverity.Error));
        }
        finally
        {
            dispatcher.Post(() =>
            {
                IsSelectionRunning = false;
                Interlocked.Exchange(ref startInProgress, 0);
            });
        }
    }

    [RelayCommand]
    private void StopSelectCourse()
    {
        api.StopSelectClass();
    }

    [RelayCommand]
    private void RestartApplication()
    {
        appLifetime.Restart();
    }

    [RelayCommand]
    private void DismissSessionWarning()
    {
        IsSessionWarningVisible = false;
    }

    private void SessionWarningReceived(object recipient, SessionExpiryWarningMessage message)
    {
        dispatcher.Post(() => IsSessionWarningVisible = true);
    }

    [RelayCommand]
    private void QueryCourses()
    {
        _ = dialogs.ShowQueryCoursesAsync();
    }

    private void BatchSelectionFinished(object recipient, SetBatchFinishedMessage message)
    {
        dispatcher.Post(() =>
        {
            CanLogin = false;
            AreAfterLoginButtonsVisible = true;
        });
    }

    private void CourseSelectionRunStarted(object recipient, CourseSelectionRunStartedMessage message)
    {
        dispatcher.Post(() =>
        {
            CourseStatuses.Clear();
            statusByCourseId.Clear();
            SelectionLogs.Clear();

            foreach (var snapshot in message.Snapshots)
            {
                if (statusByCourseId.ContainsKey(snapshot.CourseId))
                {
                    continue;
                }

                var row = new CourseSelectionStatusItem(snapshot);
                statusByCourseId.Add(row.CourseId, row);
                CourseStatuses.Add(row);
            }

            IsSelectionRunning = true;
            IsProgressVisible = CourseStatuses.Count > 0;
            ClearBanner();
            RecalculateSummary();
        });
    }

    private void CourseSelectionStatusChanged(object recipient, CourseSelectionStatusChangedMessage message)
    {
        dispatcher.Post(() =>
        {
            if (statusByCourseId.TryGetValue(message.Snapshot.CourseId, out var row))
            {
                row.Apply(message.Snapshot);
                RecalculateSummary();
            }
        });
    }

    private void CourseSelectionLogReceived(object recipient, CourseSelectionLogMessage message)
    {
        dispatcher.Post(() =>
        {
            if (SelectionLogs.Count >= MaxLogEntries)
            {
                SelectionLogs.RemoveAt(0);
            }

            var entry = message.Entry;
            var tag = entry.Decision switch
            {
                CourseSelectionDecision.Success => "成功",
                CourseSelectionDecision.TerminalFailure => "终止",
                CourseSelectionDecision.RateLimited => "限流",
                _ => "重试"
            };
            SelectionLogs.Add($"[{entry.Timestamp:HH:mm:ss}] {entry.CourseName} · {tag} · {entry.Text}");
        });
    }

    private void CourseSelectionRunCompleted(object recipient, CourseSelectionRunCompletedMessage message)
    {
        dispatcher.Post(() =>
        {
            IsSelectionRunning = false;
            if (message.WasCancelled)
            {
                ShowBanner("选课任务已停止", SystemBannerSeverity.Warning);
            }
        });
    }

    private void SystemBannerReceived(object recipient, SystemBannerMessage message)
    {
        dispatcher.Post(() =>
        {
            if (string.IsNullOrWhiteSpace(message.Text))
            {
                ClearBanner();
                return;
            }

            ShowBanner(message.Text, message.Severity);
        });
    }

    private void RecalculateSummary()
    {
        TotalCount = CourseStatuses.Count;
        RunningCount = CourseStatuses.Count(row => row.State is
            CourseSelectionState.Waiting or
            CourseSelectionState.Racing or
            CourseSelectionState.BackingOff);
        SucceededCount = CourseStatuses.Count(row => row.State == CourseSelectionState.Succeeded);
        FailedCount = CourseStatuses.Count(row => row.State == CourseSelectionState.Failed);

        var finalCount = CourseStatuses.Count(row => row.State is
            CourseSelectionState.Succeeded or
            CourseSelectionState.Failed or
            CourseSelectionState.Cancelled);
        ProgressValue = TotalCount == 0 ? 0 : (double)finalCount / TotalCount * 100;
    }

    private void ShowBanner(string text, SystemBannerSeverity severity)
    {
        BannerText = text;
        BannerSeverity = severity;
        IsBannerVisible = true;
    }

    private void ClearBanner()
    {
        BannerText = string.Empty;
        BannerSeverity = SystemBannerSeverity.Info;
        IsBannerVisible = false;
    }

    partial void OnUsernameChanged(string value) => credentials.Username = value;

    partial void OnPasswordChanged(string value) => credentials.Password = value;

    partial void OnAutoLoginChanged(bool value) => credentials.AutoLogin = value;

    partial void OnAutoSelectBatchChanged(bool value) => credentials.AutoSelectBatch = value;
}
