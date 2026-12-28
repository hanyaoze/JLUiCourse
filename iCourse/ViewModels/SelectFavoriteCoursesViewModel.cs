using Avalonia.Controls;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using iCourse.Models;
using iCourse.Services;
using System.Collections.ObjectModel;
using System.Linq;

namespace iCourse.ViewModels;

public partial class SelectFavoriteCoursesViewModel(
    IDialogService dialogs,
    IReadOnlyList<Course> favorites,
    IReadOnlyCollection<string>? selectedCourseIds = null) : ObservableObject
{
    private readonly HashSet<string>? selectedIdSet = selectedCourseIds is null
        ? null
        : new HashSet<string>(selectedCourseIds);

    [ObservableProperty]
    private string searchText = string.Empty;

    public ObservableCollection<SelectableCourseItem> Items { get; } = [];

    public ObservableCollection<SelectableCourseItem> VisibleItems { get; } = [];

    public int SelectedCount => Items.Count(item => item.IsSelected);

    public bool CanConfirm => SelectedCount > 0;

    public void Initialize()
    {
        foreach (var course in favorites)
        {
            var selected = selectedIdSet is null || selectedIdSet.Contains(course.CourseId);
            var item = new SelectableCourseItem(course, selected);
            item.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(SelectableCourseItem.IsSelected))
                {
                    OnPropertyChanged(nameof(SelectedCount));
                    OnPropertyChanged(nameof(CanConfirm));
                }
            };
            Items.Add(item);
        }

        RefreshVisibleItems();
    }

    partial void OnSearchTextChanged(string value) => RefreshVisibleItems();

    [RelayCommand]
    private void SelectAll()
    {
        foreach (var item in VisibleItems)
        {
            item.IsSelected = true;
        }
    }

    [RelayCommand]
    private void SelectNone()
    {
        foreach (var item in VisibleItems)
        {
            item.IsSelected = false;
        }
    }

    [RelayCommand]
    private void InvertSelection()
    {
        foreach (var item in VisibleItems)
        {
            item.IsSelected = !item.IsSelected;
        }
    }

    [RelayCommand]
    private async Task Confirm(Window window)
    {
        if (SelectedCount == 0)
        {
            await dialogs.ShowMessageAsync("提示", "请至少选择一门课程");
            return;
        }

        window.Close(Items.Where(item => item.IsSelected).Select(item => item.Course).ToList());
    }

    [RelayCommand]
    private void Cancel(Window window) => window.Close(null);

    private void RefreshVisibleItems()
    {
        VisibleItems.Clear();
        foreach (var item in Items)
        {
            if (string.IsNullOrWhiteSpace(SearchText) ||
                item.Name.Contains(SearchText, StringComparison.OrdinalIgnoreCase) ||
                item.TeacherName.Contains(SearchText, StringComparison.OrdinalIgnoreCase))
            {
                VisibleItems.Add(item);
            }
        }
    }
}
