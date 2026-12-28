using CommunityToolkit.Mvvm.ComponentModel;
using iCourse.Models;

namespace iCourse.ViewModels;

public partial class SelectableCourseItem(Course course, bool isSelected) : ObservableObject
{
    [ObservableProperty]
    private bool isSelected = isSelected;

    public Course Course { get; } = course;

    public string Name => Course.Name;

    public string TeacherName => Course.TeacherName;

    public string ClassLocation => Course.ClassLocation;
}
