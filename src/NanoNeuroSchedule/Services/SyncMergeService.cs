using System.Text.Json;
using NanoNeuroSchedule.Models;

namespace NanoNeuroSchedule.Services;

public static class SyncMergeService
{
    private static readonly TimeSpan TombstoneTtl = TimeSpan.FromDays(30);

    private static readonly JsonSerializerOptions CloneOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static (string Date, int Count) NormalizeDailyPomodoro(string? date, int count, string? todayDateKey)
    {
        var normalizedDate = date ?? string.Empty;
        var normalizedCount = Math.Max(0, count);
        if (!string.IsNullOrEmpty(todayDateKey) &&
            string.CompareOrdinal(normalizedDate, todayDateKey) < 0)
        {
            return (todayDateKey, 0);
        }

        return (normalizedDate, normalizedCount);
    }

    public static SyncPayloadV1 BuildSyncPayload(AppDataStore store, string? todayDateKey = null)
    {
        var fs = store.FocusSettings;
        var effectiveToday = todayDateKey ?? DateOnly.FromDateTime(DateTime.Now).ToString("yyyy-MM-dd");
        var (pomoDate, pomoCount) = NormalizeDailyPomodoro(fs.CompletedPomodorosDate, fs.CompletedPomodorosToday, effectiveToday);
        return new SyncPayloadV1
        {
            SchemaVersion = 1,
            GeneratedAtUtc = DateTimeOffset.UtcNow,
            Folders = store.Folders.Select(Clone).ToList(),
            Tasks = store.Tasks.Select(Clone).ToList(),
            UriFolderAliases = store.UriFolderAliases.Select(Clone).ToList(),
            DeletedEntities = PruneTombstones(store.DeletedEntities),
            TimerPresets = (store.TimerPresets ?? []).Select(Clone).ToList(),
            FocusSync = new FocusSyncData
            {
                WorkMinutes = fs.WorkMinutes,
                ShortBreakMinutes = fs.ShortBreakMinutes,
                LongBreakMinutes = fs.LongBreakMinutes,
                CompletedPomodorosDate = pomoDate,
                CompletedPomodorosToday = pomoCount,
                LastFocusTaskId = fs.LastFocusTaskId,
                FocusConfigUpdatedAtUtc = fs.FocusConfigUpdatedAtUtc
            }
        };
    }

    public static (SyncPayloadV1 Merged, bool LocalChanged, bool RemoteNeedsPush) Merge(
        AppDataStore localStore,
        SyncPayloadV1 remote,
        string? todayDateKey = null)
    {
        var effectiveToday = string.IsNullOrEmpty(todayDateKey)
            ? DateOnly.FromDateTime(DateTime.Now).ToString("yyyy-MM-dd")
            : todayDateKey;
        var rawLocal = BuildSyncPayload(localStore, todayDateKey: string.Empty);
        var local = BuildSyncPayload(localStore, todayDateKey: effectiveToday);
        var now = DateTimeOffset.UtcNow;
        var cutoff = now - TombstoneTtl;

        // 1. Merge tombstones (latest DeletedAtUtc per entityType+entityId)
        var tombstones = new Dictionary<(string Type, Guid Id), DeletedEntityRecord>();
        foreach (var rec in local.DeletedEntities.Concat(remote.DeletedEntities ?? []))
        {
            if (rec.DeletedAtUtc < cutoff || string.IsNullOrWhiteSpace(rec.EntityType) || rec.EntityId == Guid.Empty)
                continue;
            var key = (rec.EntityType.Trim().ToLowerInvariant(), rec.EntityId);
            if (!tombstones.TryGetValue(key, out var existing) || rec.DeletedAtUtc > existing.DeletedAtUtc)
            {
                tombstones[key] = new DeletedEntityRecord
                {
                    EntityType = key.Item1,
                    EntityId = key.Item2,
                    DeletedAtUtc = rec.DeletedAtUtc
                };
            }
        }

        // 2. Merge Folders
        var mergedFolders = MergeEntityList(
            local.Folders,
            remote.Folders ?? [],
            f => f.Id,
            f => f.UpdatedAtUtc,
            "folder",
            tombstones,
            Clone);
        mergedFolders = mergedFolders.OrderBy(f => f.SortOrder).ThenBy(f => f.CreatedAt).ToList();
        var validFolderIds = mergedFolders.Select(f => f.Id).ToHashSet();

        // 3. Merge Tasks (and normalize orphan folder IDs)
        var mergedTasks = MergeEntityList(
            local.Tasks,
            remote.Tasks ?? [],
            t => t.Id,
            t => t.UpdatedAtUtc,
            "task",
            tombstones,
            MergeTaskPair);
        foreach (var t in mergedTasks)
        {
            if (t.FolderId.HasValue && !validFolderIds.Contains(t.FolderId.Value))
            {
                t.FolderId = null;
            }
        }
        var validTaskIds = mergedTasks.Select(t => t.Id).ToHashSet();

        // 4. Merge URI Folder Aliases
        var mergedAliases = MergeEntityList(
            local.UriFolderAliases,
            remote.UriFolderAliases ?? [],
            a => a.Id,
            a => a.UpdatedAtUtc,
            "alias",
            tombstones,
            Clone)
            .Where(a => validFolderIds.Contains(a.TargetFolderId))
            .ToList();

        // 4b. Merge Timer Presets
        var mergedPresets = MergeEntityList(
            local.TimerPresets ?? [],
            remote.TimerPresets ?? [],
            p => p.Id,
            p => p.UpdatedAtUtc,
            "timer_preset",
            tombstones,
            Clone)
            .OrderBy(p => p.SortOrder)
            .ThenBy(p => p.CreatedAt)
            .ToList();

        // 5. Merge FocusSync
        var lf = local.FocusSync;
        var rf = remote.FocusSync ?? new FocusSyncData();
        bool useRemoteConfig = rf.FocusConfigUpdatedAtUtc > lf.FocusConfigUpdatedAtUtc;
        var mergedFocus = new FocusSyncData
        {
            WorkMinutes = useRemoteConfig ? rf.WorkMinutes : lf.WorkMinutes,
            ShortBreakMinutes = useRemoteConfig ? rf.ShortBreakMinutes : lf.ShortBreakMinutes,
            LongBreakMinutes = useRemoteConfig ? rf.LongBreakMinutes : lf.LongBreakMinutes,
            FocusConfigUpdatedAtUtc = useRemoteConfig ? rf.FocusConfigUpdatedAtUtc : lf.FocusConfigUpdatedAtUtc,
            LastFocusTaskId = useRemoteConfig ? rf.LastFocusTaskId : lf.LastFocusTaskId
        };

        if (mergedFocus.LastFocusTaskId.HasValue && !validTaskIds.Contains(mergedFocus.LastFocusTaskId.Value))
        {
            mergedFocus.LastFocusTaskId = null;
        }

        // Daily Pomodoro count: expire stale past dates before comparing, then pick newer date or max
        var (localPomoDate, localPomoCount) = NormalizeDailyPomodoro(lf.CompletedPomodorosDate, lf.CompletedPomodorosToday, effectiveToday);
        var (remotePomoDate, remotePomoCount) = NormalizeDailyPomodoro(rf.CompletedPomodorosDate, rf.CompletedPomodorosToday, effectiveToday);
        var cmpDate = string.CompareOrdinal(localPomoDate, remotePomoDate);
        if (cmpDate > 0)
        {
            mergedFocus.CompletedPomodorosDate = localPomoDate;
            mergedFocus.CompletedPomodorosToday = localPomoCount;
        }
        else if (cmpDate < 0)
        {
            mergedFocus.CompletedPomodorosDate = remotePomoDate;
            mergedFocus.CompletedPomodorosToday = remotePomoCount;
        }
        else
        {
            mergedFocus.CompletedPomodorosDate = localPomoDate;
            mergedFocus.CompletedPomodorosToday = Math.Max(localPomoCount, remotePomoCount);
        }

        var merged = new SyncPayloadV1
        {
            SchemaVersion = 1,
            GeneratedAtUtc = now,
            Folders = mergedFolders,
            Tasks = mergedTasks,
            UriFolderAliases = mergedAliases,
            DeletedEntities = tombstones.Values.OrderBy(t => t.DeletedAtUtc).ToList(),
            TimerPresets = mergedPresets,
            FocusSync = mergedFocus
        };

        bool localChanged = !PayloadEquivalent(rawLocal, merged);
        bool remoteNeedsPush = remote.Folders is null || !PayloadEquivalent(remote, merged);
        return (merged, localChanged, remoteNeedsPush);
    }

    private static List<T> MergeEntityList<T>(
        List<T> localList,
        List<T> remoteList,
        Func<T, Guid> idSelector,
        Func<T, DateTimeOffset> updatedSelector,
        string entityType,
        Dictionary<(string Type, Guid Id), DeletedEntityRecord> tombstones,
        Func<T, T> cloneFn) where T : class
        => MergeEntityList(localList, remoteList, idSelector, updatedSelector, entityType, tombstones, (a, b) =>
            updatedSelector(b) > updatedSelector(a) ? cloneFn(b) : cloneFn(a));

    private static List<T> MergeEntityList<T>(
        List<T> localList,
        List<T> remoteList,
        Func<T, Guid> idSelector,
        Func<T, DateTimeOffset> updatedSelector,
        string entityType,
        Dictionary<(string Type, Guid Id), DeletedEntityRecord> tombstones,
        Func<T, T, T> mergePairFn) where T : class
    {
        var localMap = localList.GroupBy(idSelector).ToDictionary(g => g.Key, g => g.First());
        var remoteMap = remoteList.GroupBy(idSelector).ToDictionary(g => g.Key, g => g.First());
        var allIds = new List<Guid>();
        var seen = new HashSet<Guid>();

        foreach (var item in localList)
        {
            var id = idSelector(item);
            if (seen.Add(id)) allIds.Add(id);
        }
        foreach (var item in remoteList)
        {
            var id = idSelector(item);
            if (seen.Add(id)) allIds.Add(id);
        }

        var result = new List<T>();
        foreach (var id in allIds)
        {
            localMap.TryGetValue(id, out var l);
            remoteMap.TryGetValue(id, out var r);

            T? winner = (l, r) switch
            {
                (not null, not null) => mergePairFn(l, r),
                (not null, null) => CloneWithJson(l),
                (null, not null) => CloneWithJson(r),
                _ => null
            };
            if (winner is null) continue;

            if (tombstones.TryGetValue((entityType, id), out var tomb) &&
                tomb.DeletedAtUtc >= updatedSelector(winner))
            {
                continue;
            }

            result.Add(winner);
        }

        return result;
    }

    private static TaskItem MergeTaskPair(TaskItem local, TaskItem remote)
    {
        var primary = remote.UpdatedAtUtc > local.UpdatedAtUtc ? Clone(remote) : Clone(local);
        var secondary = remote.UpdatedAtUtc > local.UpdatedAtUtc ? local : remote;

        // Merge steps at step-level LWW when both have steps
        var primarySteps = (primary.Steps ?? []).GroupBy(s => s.Id).ToDictionary(g => g.Key, g => g.First());
        var secondarySteps = (secondary.Steps ?? []).GroupBy(s => s.Id).ToDictionary(g => g.Key, g => g.First());
        var mergedSteps = new List<TaskStep>();
        var seen = new HashSet<Guid>();

        foreach (var s in primary.Steps ?? [])
        {
            if (!seen.Add(s.Id)) continue;
            if (secondarySteps.TryGetValue(s.Id, out var sec) && sec.UpdatedAtUtc > s.UpdatedAtUtc)
            {
                mergedSteps.Add(Clone(sec));
            }
            else
            {
                mergedSteps.Add(Clone(s));
            }
        }
        foreach (var s in secondary.Steps ?? [])
        {
            if (seen.Add(s.Id) && s.UpdatedAtUtc > primary.UpdatedAtUtc)
            {
                mergedSteps.Add(Clone(s));
            }
        }

        primary.Steps = mergedSteps;
        primary.EstimatedDurationMinutes = primary.EstimatedDurationMinutes is > 0
            ? Math.Clamp(primary.EstimatedDurationMinutes.Value, 1, 10080)
            : null;
        primary.FocusedSeconds = Math.Max(Math.Max(0, local.FocusedSeconds), Math.Max(0, remote.FocusedSeconds));
        primary.OvertimeAlerted = primary.IsFocusOvertime && (local.OvertimeAlerted || remote.OvertimeAlerted);
        return primary;
    }

    public static List<DeletedEntityRecord> PruneTombstones(List<DeletedEntityRecord>? records)
    {
        if (records is null || records.Count == 0) return [];
        var cutoff = DateTimeOffset.UtcNow - TombstoneTtl;
        return records
            .Where(r => r.DeletedAtUtc >= cutoff && !string.IsNullOrWhiteSpace(r.EntityType) && r.EntityId != Guid.Empty)
            .Select(r => new DeletedEntityRecord
            {
                EntityType = r.EntityType,
                EntityId = r.EntityId,
                DeletedAtUtc = r.DeletedAtUtc
            })
            .ToList();
    }

    private static bool PayloadEquivalent(SyncPayloadV1 a, SyncPayloadV1 b)
    {
        var na = NormalizeForCompare(a);
        var nb = NormalizeForCompare(b);
        return JsonSerializer.Serialize(na, CloneOptions) == JsonSerializer.Serialize(nb, CloneOptions);
    }

    private static object NormalizeForCompare(SyncPayloadV1 p) => new
    {
        Folders = (p.Folders ?? []).OrderBy(x => x.Id).ToList(),
        Tasks = (p.Tasks ?? []).OrderBy(x => x.Id).ToList(),
        UriFolderAliases = (p.UriFolderAliases ?? []).OrderBy(x => x.Id).ToList(),
        DeletedEntities = (p.DeletedEntities ?? []).OrderBy(x => x.EntityType).ThenBy(x => x.EntityId).ToList(),
        FocusSync = p.FocusSync ?? new FocusSyncData()
    };

    private static T Clone<T>(T value) => CloneWithJson(value);

    private static T CloneWithJson<T>(T value) =>
        JsonSerializer.Deserialize<T>(JsonSerializer.SerializeToUtf8Bytes(value, CloneOptions), CloneOptions)!;
}
