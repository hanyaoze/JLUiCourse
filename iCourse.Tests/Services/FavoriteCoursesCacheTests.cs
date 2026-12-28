using iCourse.Models;
using iCourse.Services;
using iCourse.Tests.Fakes;

namespace iCourse.Tests.Services;

public sealed class FavoriteCoursesCacheTests
{
    [Fact]
    public void NewCache_WithoutFile_HasNoSnapshots()
    {
        using var paths = new TempPaths();
        var cache = new FavoriteCoursesCache(paths);

        Assert.Null(cache.Current);
        Assert.Null(cache.Previous);
        Assert.False(cache.Compare().HasPrevious);
        Assert.False(cache.Compare().HasCurrent);
        Assert.False(cache.Compare().AllSame);
    }

    [Fact]
    public void Push_KeepsPreviousSnapshotAndPersistsAcrossRestart()
    {
        using var paths = new TempPaths();
        var first = new List<Course>
        {
            new() { CourseId = "c1", Name = "课程1", SecretVal = "s1" },
            new() { CourseId = "c2", Name = "课程2", SecretVal = "s2" }
        };
        var second = new List<Course>
        {
            new() { CourseId = "c1", Name = "课程1", SecretVal = "s1-new" },
            new() { CourseId = "c2", Name = "课程2", SecretVal = "s2" }
        };

        var cache = new FavoriteCoursesCache(paths);
        cache.Push("batch", first);
        cache.Push("batch", second);

        Assert.Equal("batch", cache.BatchId);
        Assert.Equal(2, cache.Current!.Count);
        Assert.Equal("s1", Assert.Single(cache.Previous!, c => c.CourseId == "c1").SecretVal);
        Assert.Equal("s1-new", Assert.Single(cache.Current!, c => c.CourseId == "c1").SecretVal);

        var reloaded = new FavoriteCoursesCache(paths);
        Assert.Equal("batch", reloaded.BatchId);
        Assert.Equal("s1-new", Assert.Single(reloaded.Current!, c => c.CourseId == "c1").SecretVal);
        Assert.Equal("s1", Assert.Single(reloaded.Previous!, c => c.CourseId == "c1").SecretVal);
    }

    [Fact]
    public void Compare_DetectsChangedAndAddedRemovedCourses()
    {
        using var paths = new TempPaths();
        var cache = new FavoriteCoursesCache(paths);
        cache.Push("batch",
        [
            new() { CourseId = "c1", Name = "课程1", SecretVal = "s1" },
            new() { CourseId = "c2", Name = "课程2", SecretVal = "s2" }
        ]);
        cache.Push("batch",
        [
            new() { CourseId = "c1", Name = "课程1", SecretVal = "s1-changed" },
            new() { CourseId = "c3", Name = "课程3", SecretVal = "s3" }
        ]);

        var comparison = cache.Compare();

        Assert.False(comparison.AllSame);
        Assert.Equal(0, comparison.MatchCount);
        Assert.Equal(1, comparison.ChangedCount);
        Assert.Equal(1, comparison.OnlyPreviousCount);
        Assert.Equal(1, comparison.OnlyCurrentCount);
        var change = Assert.Single(comparison.Changes);
        Assert.Equal("c1", change.CourseId);
        Assert.Equal("s1", change.PreviousSecretVal);
        Assert.Equal("s1-changed", change.CurrentSecretVal);
    }

    [Fact]
    public void Compare_AllSameReturnsAllSame()
    {
        using var paths = new TempPaths();
        var cache = new FavoriteCoursesCache(paths);
        var courses = new List<Course>
        {
            new() { CourseId = "c1", Name = "课程1", SecretVal = "s1" },
            new() { CourseId = "c2", Name = "课程2", SecretVal = "s2" }
        };
        cache.Push("batch", courses);
        cache.Push("batch", courses);

        var comparison = cache.Compare();

        Assert.True(comparison.AllSame);
        Assert.Equal(2, comparison.MatchCount);
        Assert.Equal(0, comparison.ChangedCount);
        Assert.Empty(comparison.Changes);
    }

    [Fact]
    public void Push_DifferentBatchResetsPrevious()
    {
        using var paths = new TempPaths();
        var cache = new FavoriteCoursesCache(paths);
        cache.Push("batch-a", [new() { CourseId = "c1", Name = "课程1", SecretVal = "s1" }]);
        cache.Push("batch-a", [new() { CourseId = "c1", Name = "课程1", SecretVal = "s1b" }]);

        cache.Push("batch-b", [new() { CourseId = "c1", Name = "课程1", SecretVal = "sx" }]);

        Assert.Null(cache.Previous);
        Assert.Equal("batch-b", cache.BatchId);
        Assert.False(cache.Compare().HasPrevious);
    }

    [Fact]
    public void Clear_RemovesBothSnapshotsAndPersists()
    {
        using var paths = new TempPaths();
        var cache = new FavoriteCoursesCache(paths);
        cache.Push("batch", [new() { CourseId = "c1", Name = "课程1", SecretVal = "s1" }]);
        cache.Push("batch", [new() { CourseId = "c1", Name = "课程1", SecretVal = "s2" }]);

        cache.Clear("other-batch");

        Assert.Equal("other-batch", cache.BatchId);
        Assert.Null(cache.Current);
        Assert.Null(cache.Previous);
        var reloaded = new FavoriteCoursesCache(paths);
        Assert.Null(reloaded.Current);
        Assert.Null(reloaded.Previous);
    }

    [Fact]
    public void Load_CorruptFileIsIgnored()
    {
        using var paths = new TempPaths();
        File.WriteAllText(Path.Combine(paths.DataDirectory, "favorites-cache.json"), "{not valid json");

        var cache = new FavoriteCoursesCache(paths);

        Assert.Null(cache.Current);
        Assert.Null(cache.Previous);
    }

    private sealed class TempPaths : IDisposable, IAppPaths
    {
        public TempPaths()
        {
            DataDirectory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(DataDirectory);
            LogDirectory = Path.Combine(DataDirectory, "Logs");
            Directory.CreateDirectory(LogDirectory);
        }

        public string DataDirectory { get; }
        public string LogDirectory { get; }
        public string CredentialsFilePath => Path.Combine(DataDirectory, "credentials.json");
        public string NoShowDisclaimerFilePath => Path.Combine(DataDirectory, ".noshow");

        public void Dispose()
        {
            try
            {
                Directory.Delete(DataDirectory, true);
            }
            catch (IOException)
            {
            }
        }
    }
}
