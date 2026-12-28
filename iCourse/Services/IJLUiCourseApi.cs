using iCourse.Models;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace iCourse.Services;

public interface IJLUiCourseApi
{
    Task LoginAsync(string username, string password);
    Task<List<Course>> GetFavoriteCoursesAsync();
    IReadOnlyList<Course>? GetCachedFavoriteCourses();
    FavoriteCacheComparison CompareFavoriteCaches();
    void SetSelectedCourses(IReadOnlyList<Course> courses);
    IReadOnlyList<Course>? GetCachedSelectedCourses();
    Task StartSelectClassAsync(IReadOnlyList<Course>? selectedCourses = null);
    void StopSelectClass();
    Task<List<Course>> QueryCoursesAsync(int index, int pageMaxSize);
    Task<List<Course>> QueryCoursesAsync(int index, int pageMaxSize, string key);
    Task AddToFavoritesAsync(Course course);
    Task SetBatchIdAsync(BatchInfo batch);
}
