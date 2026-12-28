using iCourse.Models;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace iCourse.Services;

public sealed class FavoriteCoursesCache
{
    private readonly string filePath;

    public FavoriteCoursesCache(IAppPaths paths)
    {
        filePath = Path.Combine(paths.DataDirectory, "favorites-cache.json");
        Load();
    }

    public string BatchId { get; private set; } = string.Empty;
    public DateTime? SavedAt { get; private set; }
    public List<Course>? Current { get; private set; }
    public List<Course>? Previous { get; private set; }

    public void Load()
    {
        if (!File.Exists(filePath))
        {
            return;
        }

        try
        {
            var json = File.ReadAllText(filePath, Encoding.UTF8);
            var snapshot = JsonConvert.DeserializeObject<Snapshot>(json);
            if (snapshot is null)
            {
                return;
            }

            BatchId = snapshot.BatchId ?? string.Empty;
            SavedAt = snapshot.SavedAt;
            Current = snapshot.Current;
            Previous = snapshot.Previous;
        }
        catch (Exception)
        {
            Current = null;
            Previous = null;
            SavedAt = null;
        }
    }

    public void Clear(string batchId)
    {
        BatchId = batchId;
        Current = null;
        Previous = null;
        SavedAt = null;
        Save();
    }

    public void Push(string batchId, IReadOnlyList<Course> courses)
    {
        if (!string.Equals(BatchId, batchId, StringComparison.Ordinal))
        {
            BatchId = batchId;
            Previous = null;
        }
        else
        {
            Previous = Current;
        }

        Current = courses.ToList();
        SavedAt = DateTime.Now;
        Save();
    }

    public FavoriteCacheComparison Compare()
    {
        var previous = Previous;
        var current = Current;
        if (previous is null || current is null)
        {
            return new FavoriteCacheComparison(
                previous is not null,
                current is not null,
                0, 0, 0, 0, []);
        }

        var previousById = previous.ToDictionary(course => course.CourseId);
        var currentById = current.ToDictionary(course => course.CourseId);
        var changes = new List<SecretValChange>();
        var matchCount = 0;
        var changedCount = 0;

        foreach (var pair in currentById)
        {
            if (!previousById.TryGetValue(pair.Key, out var old))
            {
                continue;
            }

            if (string.Equals(old.SecretVal, pair.Value.SecretVal, StringComparison.Ordinal))
            {
                matchCount++;
            }
            else
            {
                changedCount++;
                changes.Add(new SecretValChange(
                    pair.Key,
                    pair.Value.Name,
                    old.SecretVal,
                    pair.Value.SecretVal));
            }
        }

        var onlyPrevious = previousById.Keys.Except(currentById.Keys).Count();
        var onlyCurrent = currentById.Keys.Except(previousById.Keys).Count();
        return new FavoriteCacheComparison(
            true, true, matchCount, changedCount, onlyPrevious, onlyCurrent, changes);
    }

    private void Save()
    {
        try
        {
            var snapshot = new Snapshot
            {
                BatchId = BatchId,
                SavedAt = SavedAt,
                Current = Current,
                Previous = Previous
            };
            File.WriteAllText(
                filePath,
                JsonConvert.SerializeObject(snapshot, Formatting.Indented),
                Encoding.UTF8);
        }
        catch (Exception)
        {
            // 磁盘不可写时不影响内存中的缓存
        }
    }

    private sealed class Snapshot
    {
        public string? BatchId { get; set; }
        public DateTime? SavedAt { get; set; }
        public List<Course>? Current { get; set; }
        public List<Course>? Previous { get; set; }
    }
}

public sealed record SecretValChange(
    string CourseId,
    string Name,
    string? PreviousSecretVal,
    string? CurrentSecretVal);

public sealed record FavoriteCacheComparison(
    bool HasPrevious,
    bool HasCurrent,
    int MatchCount,
    int ChangedCount,
    int OnlyPreviousCount,
    int OnlyCurrentCount,
    IReadOnlyList<SecretValChange> Changes)
{
    public bool AllSame => HasPrevious && HasCurrent
        && ChangedCount == 0
        && OnlyPreviousCount == 0
        && OnlyCurrentCount == 0;
}
