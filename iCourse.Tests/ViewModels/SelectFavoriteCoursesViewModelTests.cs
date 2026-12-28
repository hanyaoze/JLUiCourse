using iCourse.Models;
using iCourse.Services;
using iCourse.ViewModels;

namespace iCourse.Tests.ViewModels;

public sealed class SelectFavoriteCoursesViewModelTests
{
    [Fact]
    public void Initialize_WithNoPreference_SelectsAllCourses()
    {
        var viewModel = CreateViewModel();
        viewModel.Initialize();

        Assert.Equal(3, viewModel.Items.Count);
        Assert.Equal(3, viewModel.SelectedCount);
        Assert.True(viewModel.CanConfirm);
    }

    [Fact]
    public void Initialize_WithSelectedIds_SelectsOnlyMatchingCourses()
    {
        var viewModel = CreateViewModel(["c2"]);
        viewModel.Initialize();

        Assert.Equal(1, viewModel.SelectedCount);
        Assert.False(viewModel.Items[0].IsSelected);
        Assert.True(viewModel.Items[1].IsSelected);
        Assert.False(viewModel.Items[2].IsSelected);
    }

    [Fact]
    public void SelectNoneAndConfirmGuard_UpdateSelectionAndCanConfirm()
    {
        var viewModel = CreateViewModel();
        viewModel.Initialize();

        viewModel.SelectNoneCommand.Execute(null);
        Assert.Equal(0, viewModel.SelectedCount);
        Assert.False(viewModel.CanConfirm);

        viewModel.SelectAllCommand.Execute(null);
        Assert.Equal(3, viewModel.SelectedCount);
        Assert.True(viewModel.CanConfirm);
    }

    [Fact]
    public void InvertSelection_TogglesEachCourse()
    {
        var viewModel = CreateViewModel(["c2"]);
        viewModel.Initialize();

        viewModel.InvertSelectionCommand.Execute(null);

        Assert.True(viewModel.Items[0].IsSelected);
        Assert.False(viewModel.Items[1].IsSelected);
        Assert.True(viewModel.Items[2].IsSelected);
        Assert.Equal(2, viewModel.SelectedCount);
    }

    [Fact]
    public void SearchText_FiltersVisibleItemsWithoutLosingSelection()
    {
        var viewModel = CreateViewModel();
        viewModel.Initialize();

        viewModel.SearchText = "数学";

        var visible = Assert.Single(viewModel.VisibleItems);
        Assert.Equal("c2", visible.Course.CourseId);
        Assert.Equal(3, viewModel.SelectedCount);

        viewModel.SelectNoneCommand.Execute(null);
        Assert.Equal(2, viewModel.SelectedCount);
    }

    private static SelectFavoriteCoursesViewModel CreateViewModel(IReadOnlyCollection<string>? selectedIds = null)
    {
        var favorites = new List<Course>
        {
            new() { CourseId = "c1", Name = "英语", TeacherName = "张老师" },
            new() { CourseId = "c2", Name = "高等数学", TeacherName = "李老师" },
            new() { CourseId = "c3", Name = "物理", TeacherName = "王老师" }
        };
        IDialogService dialogs = new FakeSelectFavoriteDialogService();
        return new SelectFavoriteCoursesViewModel(dialogs, favorites, selectedIds);
    }

    private sealed class FakeSelectFavoriteDialogService : IDialogService
    {
        public Task ShowMessageAsync(string title, string message) => Task.CompletedTask;
        public Task<string?> ShowCaptchaAsync(string base64Image) => Task.FromResult<string?>(null);
        public Task<BatchInfo?> SelectBatchAsync(IReadOnlyList<BatchInfo> batches) => Task.FromResult<BatchInfo?>(null);
        public Task<List<Course>?> SelectFavoriteCoursesAsync(
            IReadOnlyList<Course> favorites,
            IReadOnlyCollection<string>? selectedCourseIds = null) => Task.FromResult<List<Course>?>(null);
        public Task ShowQueryCoursesAsync() => Task.CompletedTask;
    }
}
