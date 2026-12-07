using System.Text.Json;
using NanoNeuroSchedule.Models;
using Windows.Storage;

namespace NanoNeuroSchedule.Services;

public sealed class DataService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly string _storageFilePath;
    private readonly Dictionary<Guid, FolderItem> _foldersById = new();
    private readonly Dictionary<Guid, TaskItem> _tasksById = new();
    private readonly object _saveLock = new();
    private string? _pendingJson;
    private Task _activeWriteTask = Task.CompletedTask;

    public AppDataStore Store { get; private set; } = new();
    public long DataVersion { get; private set; } = 1;

    public event EventHandler? DataChanged;
    public event EventHandler? DataChangedByLocalMutation;
    public event EventHandler<TaskItem>? TaskCompleted;

    public DataService()
    {
        _storageFilePath = ResolveStoragePath();
        LoadOrSeed();
    }

    public string StorageFilePath => _storageFilePath;

    private static string ResolveStoragePath()
    {
        try
        {
            var localFolder = ApplicationData.Current.LocalFolder.Path;
            return Path.Combine(localFolder, "nanoneuro_data.json");
        }
        catch
        {
            var fallback = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "NanoNeuroSchedule");
            Directory.CreateDirectory(fallback);
            return Path.Combine(fallback, "nanoneuro_data.json");
        }
    }

    private void LoadOrSeed()
    {
        BackupExistingStorageFile();

        if (File.Exists(_storageFilePath))
        {
            try
            {
                var json = File.ReadAllText(_storageFilePath);
                var loaded = JsonSerializer.Deserialize<AppDataStore>(json, JsonOptions);
                if (loaded is not null)
                {
                    Store = loaded;
                    Store.Folders ??= [];
                    Store.Tasks ??= [];
                    Store.UriFolderAliases ??= [];
                    Store.DeletedEntities ??= [];
                    Store.TimerPresets ??= [];
                    Store.SyncSettings ??= new SyncSettings();
                    EnsureDeviceIdentityInitialized();
                    PruneOldTombstones();
                    EnsureDefaultPinInitialized();
                    bool seededPresets = EnsureDefaultTimerPresetsSeeded();
                    NormalizeOrphanFolderIds();
                    RebuildLookupCaches();
                    if (seededPresets)
                    {
                        Save(notify: false, immediate: false);
                    }
                    return;
                }
            }
            catch
            {
                // Fall back to fresh seed if file is corrupted.
            }
        }

        SeedSampleData();
        EnsureDeviceIdentityInitialized();
        EnsureDefaultPinInitialized();
        EnsureDefaultTimerPresetsSeeded();
        RebuildLookupCaches();
        Save(notify: false, immediate: true);
    }

    private void RebuildLookupCaches()
    {
        _foldersById.Clear();
        foreach (var folder in Store.Folders)
        {
            _foldersById[folder.Id] = folder;
        }

        _tasksById.Clear();
        foreach (var task in Store.Tasks)
        {
            _tasksById[task.Id] = task;
        }
    }

    private void BackupExistingStorageFile()
    {
        if (!File.Exists(_storageFilePath)) return;

        try
        {
            var backupPath = _storageFilePath + ".bak";
            if (File.Exists(backupPath))
            {
                File.Delete(backupPath);
            }
            File.Copy(_storageFilePath, backupPath, overwrite: true);
        }
        catch
        {
            // Best-effort backup; never block startup.
        }
    }

    private void EnsureDeviceIdentityInitialized()
    {
        Store.SyncSettings ??= new SyncSettings();
        if (string.IsNullOrWhiteSpace(Store.SyncSettings.DeviceId))
        {
            Store.SyncSettings.DeviceId = Guid.NewGuid().ToString("N");
        }
        if (string.IsNullOrWhiteSpace(Store.SyncSettings.DeviceName))
        {
            Store.SyncSettings.DeviceName = Environment.MachineName;
        }
        if (string.IsNullOrWhiteSpace(Store.SyncSettings.ServerUrl))
        {
            Store.SyncSettings.ServerUrl = "https://nanoneuro.cc.cd/workcenter/sync";
        }
    }

    private void PruneOldTombstones()
    {
        Store.DeletedEntities = SyncMergeService.PruneTombstones(Store.DeletedEntities);
    }

    private void RecordTombstone(string entityType, Guid entityId)
    {
        if (entityId == Guid.Empty) return;
        Store.DeletedEntities ??= [];
        var now = DateTimeOffset.UtcNow;
        var existing = Store.DeletedEntities.FirstOrDefault(d =>
            string.Equals(d.EntityType, entityType, StringComparison.OrdinalIgnoreCase) &&
            d.EntityId == entityId);
        if (existing is not null)
        {
            existing.DeletedAtUtc = now;
        }
        else
        {
            Store.DeletedEntities.Add(new DeletedEntityRecord
            {
                EntityType = entityType,
                EntityId = entityId,
                DeletedAtUtc = now
            });
        }
        PruneOldTombstones();
    }

    private void EnsureDefaultPinInitialized()
    {
        if (string.IsNullOrWhiteSpace(Store.FocusSettings.PinHashBase64) ||
            string.IsNullOrWhiteSpace(Store.FocusSettings.PinSaltBase64))
        {
            SecurityAuthService.ApplyPin(Store.FocusSettings, "123456", isDefault: true);
        }
    }

    private bool EnsureDefaultTimerPresetsSeeded()
    {
        Store.TimerPresets ??= [];
        if (!Store.DefaultTimerPresetsSeeded && Store.TimerPresets.Count == 0)
        {
            Store.TimerPresets = TimerPresetDefaults.CreateBuiltInPresets();
            Store.DefaultTimerPresetsSeeded = true;
            Store.FocusSettings.SelectedTimerPresetId ??= Store.TimerPresets.FirstOrDefault()?.Id;
            return true;
        }

        if (Store.TimerPresets.Count > 0 && !Store.DefaultTimerPresetsSeeded)
        {
            Store.DefaultTimerPresetsSeeded = true;
        }
        return false;
    }

    private void NormalizeOrphanFolderIds()
    {
        var validIds = Store.Folders.Select(f => f.Id).ToHashSet();
        foreach (var task in Store.Tasks)
        {
            if (task.FolderId == Guid.Empty || (task.FolderId.HasValue && !validIds.Contains(task.FolderId.Value)))
            {
                task.FolderId = null;
            }
        }
    }

    private void SeedSampleData()
    {
        var defaultTasks = new FolderItem { Name = "任务", SortOrder = 0 };
        var study = new FolderItem { Name = "学习与研究", SortOrder = 1 };
        var work = new FolderItem { Name = "项目开发", SortOrder = 2 };

        var today = DateTimeOffset.Now.Date;
        Store = new AppDataStore
        {
            Folders = [defaultTasks, study, work],
            Tasks =
            [
                new TaskItem
                {
                    Title = "完成 NanoNeuro WorkBench 交互验收",
                    Notes = "逐一测试项目清单、时间安排、专注模式、Deadline 视图与 URI 协议。",
                    FolderId = work.Id,
                    IsImportant = true,
                    StartDate = new DateTimeOffset(today.AddDays(-1)),
                    PlannedDate = new DateTimeOffset(today),
                    Deadline = new DateTimeOffset(today.AddDays(2).AddHours(20))
                },
                new TaskItem
                {
                    Title = "整理本周课程论文阅读笔记",
                    Notes = "重点标注实验设计与消融对比表格。",
                    FolderId = study.Id,
                    StartDate = new DateTimeOffset(today),
                    PlannedDate = new DateTimeOffset(today),
                    Deadline = new DateTimeOffset(today.AddDays(4).AddHours(23))
                },
                new TaskItem
                {
                    Title = "配置 Windows Hello / WebAuthn Passkey",
                    Notes = "在专注模式中验证强制全屏 Passkey 解锁流程。",
                    FolderId = defaultTasks.Id,
                    IsCompleted = true,
                    CompletedAt = DateTimeOffset.Now.AddHours(-2),
                    StartDate = new DateTimeOffset(today.AddDays(-2)),
                    PlannedDate = new DateTimeOffset(today),
                    Deadline = new DateTimeOffset(today.AddDays(1).AddHours(18))
                },
                new TaskItem
                {
                    Title = "第二阶段 UI 视觉方案收集",
                    Notes = "参考 Fluent Design / Mica 材质与圆角日期块排版。",
                    FolderId = work.Id,
                    StartDate = new DateTimeOffset(today.AddDays(1)),
                    PlannedDate = new DateTimeOffset(today.AddDays(1)),
                    Deadline = new DateTimeOffset(today.AddDays(6).AddHours(19))
                }
            ],
            FocusSettings = new FocusSettings()
        };
    }

    public void Save(bool notify = true, bool immediate = false)
    {
        var json = JsonSerializer.Serialize(Store, JsonOptions);

        if (immediate)
        {
            Task? inFlight = null;
            lock (_saveLock)
            {
                _pendingJson = null;
                inFlight = _activeWriteTask;
            }
            try
            {
                inFlight.GetAwaiter().GetResult();
            }
            catch
            {
            }

            WriteJsonAtomic(json);
        }
        else
        {
            lock (_saveLock)
            {
                _pendingJson = json;
                if (_activeWriteTask.IsCompleted)
                {
                    _activeWriteTask = Task.Run(ProcessPendingWrites);
                }
            }
        }

        if (notify)
        {
            DataVersion++;
            DataChanged?.Invoke(this, EventArgs.Empty);
            DataChangedByLocalMutation?.Invoke(this, EventArgs.Empty);
        }
    }

    public void SaveSyncMetadataOnly()
    {
        Save(notify: false, immediate: false);
    }

    public void NotifyLocalMutation()
    {
        DataChangedByLocalMutation?.Invoke(this, EventArgs.Empty);
    }

    public void ApplyMergedRemoteState(SyncPayloadV1 merged)
    {
        Store.Folders = merged.Folders ?? [];
        Store.Tasks = merged.Tasks ?? [];
        Store.UriFolderAliases = merged.UriFolderAliases ?? [];
        Store.DeletedEntities = SyncMergeService.PruneTombstones(merged.DeletedEntities);
        Store.TimerPresets = merged.TimerPresets ?? [];
        if (Store.TimerPresets.Count > 0 ||
            Store.DeletedEntities.Any(d => string.Equals(d.EntityType, "timer_preset", StringComparison.OrdinalIgnoreCase)))
        {
            Store.DefaultTimerPresetsSeeded = true;
        }

        var fs = Store.FocusSettings;
        var rf = merged.FocusSync;
        if (rf is not null)
        {
            fs.WorkMinutes = Math.Clamp(rf.WorkMinutes, 1, 240);
            fs.ShortBreakMinutes = Math.Clamp(rf.ShortBreakMinutes, 1, 60);
            fs.LongBreakMinutes = Math.Clamp(rf.LongBreakMinutes, 1, 90);
            fs.CompletedPomodorosDate = rf.CompletedPomodorosDate ?? string.Empty;
            fs.CompletedPomodorosToday = Math.Max(0, rf.CompletedPomodorosToday);
            fs.LastFocusTaskId = rf.LastFocusTaskId;
            fs.FocusConfigUpdatedAtUtc = rf.FocusConfigUpdatedAtUtc;
        }

        NormalizeOrphanFolderIds();
        RebuildLookupCaches();
        Save(notify: false, immediate: false);
        DataVersion++;
        DataChanged?.Invoke(this, EventArgs.Empty);
    }

    public void FlushPendingSaves()
    {
        Task inFlight;
        lock (_saveLock)
        {
            inFlight = _activeWriteTask;
        }
        try
        {
            inFlight.GetAwaiter().GetResult();
        }
        catch
        {
        }

        string? remaining;
        lock (_saveLock)
        {
            remaining = _pendingJson;
            _pendingJson = null;
        }
        if (remaining is not null)
        {
            WriteJsonAtomic(remaining);
        }
    }

    private void ProcessPendingWrites()
    {
        while (true)
        {
            string? json;
            lock (_saveLock)
            {
                json = _pendingJson;
                _pendingJson = null;
                if (json is null) return;
            }

            try
            {
                WriteJsonAtomic(json);
            }
            catch
            {
                // Best-effort background persistence.
            }
        }
    }

    private void WriteJsonAtomic(string json)
    {
        var dir = Path.GetDirectoryName(_storageFilePath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var tmpPath = _storageFilePath + ".tmp";
        File.WriteAllText(tmpPath, json);
        File.Move(tmpPath, _storageFilePath, overwrite: true);
    }

    public FolderItem AddFolder(string name, int colorIndex = -1, string? customColorHex = null)
    {
        var trimmed = name.Trim();
        string? normalizedHex = null;
        if (!string.IsNullOrWhiteSpace(customColorHex) &&
            Helpers.Ui.TryParseHexColor(customColorHex, out var parsedColor))
        {
            normalizedHex = Helpers.Ui.ColorToHex(parsedColor);
        }
        else if (colorIndex < 0)
        {
            normalizedHex = Helpers.Ui.GenerateRandomHexColor();
        }

        var now = DateTimeOffset.UtcNow;
        var folder = new FolderItem
        {
            Name = trimmed,
            SortOrder = Store.Folders.Count,
            ColorIndex = colorIndex,
            CustomColorHex = normalizedHex,
            UpdatedAtUtc = now
        };
        Store.Folders.Add(folder);
        _foldersById[folder.Id] = folder;
        Save();
        return folder;
    }

    public void SetFolderColor(Guid folderId, int colorIndex, string? customColorHex = null)
    {
        var folder = GetFolderById(folderId);
        if (folder is null) return;
        folder.ColorIndex = colorIndex;
        folder.CustomColorHex = !string.IsNullOrWhiteSpace(customColorHex) &&
                                Helpers.Ui.TryParseHexColor(customColorHex, out var parsedColor)
            ? Helpers.Ui.ColorToHex(parsedColor)
            : null;
        folder.UpdatedAtUtc = DateTimeOffset.UtcNow;
        Save();
    }

    public void SetAppTheme(string theme)
    {
        var normalized = theme is "Light" or "Dark" ? theme : "Default";
        if (Store.AppTheme == normalized) return;
        Store.AppTheme = normalized;
        Save();
    }

    public void SetCustomFontFamily(string fontFamily)
    {
        var normalized = fontFamily?.Trim() ?? string.Empty;
        if (string.Equals(Store.CustomFontFamily, normalized, StringComparison.Ordinal)) return;
        Store.CustomFontFamily = normalized;
        Save();
    }

    public void SetCompletionSound(bool enabled, string? soundFile = null)
    {
        Store.CompletionSoundEnabled = enabled;
        if (soundFile is not null)
        {
            Store.CompletionSoundFile = soundFile.Trim();
        }
        Save();
    }

    public void SetAnimationsEnabled(bool enabled)
    {
        if (Store.AnimationsEnabled == enabled) return;
        Store.AnimationsEnabled = enabled;
        Save(notify: false);
    }

    public void RenameFolder(Guid folderId, string newName)
    {
        var folder = GetFolderById(folderId);
        if (folder is null || string.IsNullOrWhiteSpace(newName)) return;
        folder.Name = newName.Trim();
        folder.UpdatedAtUtc = DateTimeOffset.UtcNow;
        Save();
    }

    public bool DeleteFolder(Guid folderId)
    {
        var folder = GetFolderById(folderId);
        if (folder is null) return false;

        var now = DateTimeOffset.UtcNow;
        foreach (var task in Store.Tasks.Where(t => t.FolderId == folderId))
        {
            task.FolderId = null;
            task.UpdatedAtUtc = now;
        }

        var removedAliases = Store.UriFolderAliases.Where(a => a.TargetFolderId == folderId).ToList();
        foreach (var alias in removedAliases)
        {
            RecordTombstone("alias", alias.Id);
        }
        Store.UriFolderAliases.RemoveAll(a => a.TargetFolderId == folderId);
        Store.Folders.Remove(folder);
        _foldersById.Remove(folderId);
        RecordTombstone("folder", folderId);
        Save();
        return true;
    }

    public bool ReorderFolder(Guid sourceFolderId, Guid targetFolderId)
    {
        if (sourceFolderId == targetFolderId) return false;
        var ordered = Store.Folders.OrderBy(f => f.SortOrder).ToList();
        int srcIdx = ordered.FindIndex(f => f.Id == sourceFolderId);
        int tgtIdx = ordered.FindIndex(f => f.Id == targetFolderId);
        if (srcIdx < 0 || tgtIdx < 0) return false;

        var src = ordered[srcIdx];
        ordered.RemoveAt(srcIdx);
        ordered.Insert(tgtIdx, src);

        var now = DateTimeOffset.UtcNow;
        for (int i = 0; i < ordered.Count; i++)
        {
            if (ordered[i].SortOrder != i)
            {
                ordered[i].SortOrder = i;
                ordered[i].UpdatedAtUtc = now;
            }
        }
        Store.Folders = ordered;
        Save();
        return true;
    }

    public bool ReorderTask(Guid sourceTaskId, Guid targetTaskId, bool insertAfter = false, bool syncFolder = false)
    {
        if (sourceTaskId == targetTaskId) return false;
        int srcIdx = Store.Tasks.FindIndex(t => t.Id == sourceTaskId);
        int tgtIdx = Store.Tasks.FindIndex(t => t.Id == targetTaskId);
        if (srcIdx < 0 || tgtIdx < 0) return false;

        var src = Store.Tasks[srcIdx];
        if (syncFolder)
        {
            var tgt = Store.Tasks[tgtIdx];
            src.FolderId = tgt.FolderId;
            src.UpdatedAtUtc = DateTimeOffset.UtcNow;
        }

        Store.Tasks.RemoveAt(srcIdx);

        // Re-resolve the anchor after removal so "insert after" lands on the correct neighbour.
        int anchorIdx = Store.Tasks.FindIndex(t => t.Id == targetTaskId);
        if (anchorIdx < 0) anchorIdx = Store.Tasks.Count;
        int insertIdx = insertAfter ? anchorIdx + 1 : anchorIdx;
        Store.Tasks.Insert(Math.Clamp(insertIdx, 0, Store.Tasks.Count), src);

        Save();
        return true;
    }

    public FolderItem? FindFolderByUriAlias(string? alias)
    {
        if (string.IsNullOrWhiteSpace(alias)) return null;
        var trimmed = alias.Trim();
        var match = Store.UriFolderAliases.FirstOrDefault(a =>
            a.Alias.Trim().Equals(trimmed, StringComparison.OrdinalIgnoreCase));
        return match is null ? null : GetFolderById(match.TargetFolderId);
    }

    public FolderItem? FindFolderForUri(string? nameOrIdOrAlias)
    {
        if (string.IsNullOrWhiteSpace(nameOrIdOrAlias)) return null;
        return FindFolderByUriAlias(nameOrIdOrAlias) ?? FindFolderByNameOrId(nameOrIdOrAlias);
    }

    public FolderItem? FindOrCreateFolderForUri(string? nameOrIdOrAlias)
    {
        if (string.IsNullOrWhiteSpace(nameOrIdOrAlias)) return null;
        return FindFolderByUriAlias(nameOrIdOrAlias) ?? FindOrCreateFolderByNameOrId(nameOrIdOrAlias);
    }

    public bool UpsertUriFolderAlias(string alias, Guid targetFolderId)
    {
        if (!UpsertUriFolderAliasCore(alias, targetFolderId)) return false;
        Save();
        return true;
    }

    public int UpsertUriFolderAliases(IEnumerable<string> aliases, Guid targetFolderId)
    {
        int count = 0;
        foreach (var alias in aliases)
        {
            if (UpsertUriFolderAliasCore(alias, targetFolderId))
            {
                count++;
            }
        }
        if (count > 0)
        {
            Save();
        }
        return count;
    }

    private bool UpsertUriFolderAliasCore(string alias, Guid targetFolderId)
    {
        var trimmed = alias?.Trim();
        if (string.IsNullOrWhiteSpace(trimmed)) return false;
        if (GetFolderById(targetFolderId) is null) return false;

        var existing = Store.UriFolderAliases.FirstOrDefault(a =>
            a.Alias.Trim().Equals(trimmed, StringComparison.OrdinalIgnoreCase));
        var now = DateTimeOffset.UtcNow;
        if (existing is not null)
        {
            existing.Alias = trimmed;
            existing.TargetFolderId = targetFolderId;
            existing.UpdatedAtUtc = now;
        }
        else
        {
            Store.UriFolderAliases.Add(new UriFolderAlias
            {
                Alias = trimmed,
                TargetFolderId = targetFolderId,
                UpdatedAtUtc = now
            });
        }

        return true;
    }

    public bool DeleteUriFolderAlias(Guid aliasId)
    {
        var removed = Store.UriFolderAliases.RemoveAll(a => a.Id == aliasId) > 0;
        if (removed)
        {
            RecordTombstone("alias", aliasId);
            Save();
        }
        return removed;
    }

    public FolderItem? FindFolderByNameOrId(string? nameOrId)
    {
        if (string.IsNullOrWhiteSpace(nameOrId)) return null;
        if (Guid.TryParse(nameOrId, out var id))
        {
            return Store.Folders.FirstOrDefault(f => f.Id == id);
        }

        return Store.Folders.FirstOrDefault(f =>
            f.Name.Equals(nameOrId.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    public FolderItem? FindOrCreateFolderByNameOrId(string? nameOrId)
    {
        if (string.IsNullOrWhiteSpace(nameOrId)) return null;
        var trimmed = nameOrId.Trim();

        var existing = FindFolderByNameOrId(trimmed);
        if (existing is not null) return existing;

        if (Guid.TryParse(trimmed, out _)) return null;

        if (trimmed.Equals("all", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("completed", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("myday", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("important", StringComparison.OrdinalIgnoreCase) ||
            trimmed is "全部" or "全部任务" or "已完成" or "我的一天" or "重要")
        {
            return null;
        }

        return AddFolder(trimmed);
    }

    public TaskItem AddTask(
        string title,
        Guid? folderId = null,
        DateTimeOffset? startDate = null,
        DateTimeOffset? plannedDate = null,
        DateTimeOffset? deadline = null,
        string? notes = null,
        bool isImportant = false,
        IEnumerable<string>? steps = null,
        int? estimatedDurationMinutes = null)
    {
        Guid? targetFolderId = folderId.HasValue &&
                               folderId.Value != Guid.Empty &&
                               _foldersById.ContainsKey(folderId.Value)
            ? folderId.Value
            : null;

        int? normalizedEstimate = estimatedDurationMinutes is > 0
            ? Math.Clamp(estimatedDurationMinutes.Value, 1, 10080)
            : null;

        var now = DateTimeOffset.UtcNow;
        var taskSteps = new List<TaskStep>();
        if (steps is not null)
        {
            foreach (var stepTitle in steps)
            {
                var trimmed = stepTitle?.Trim();
                if (string.IsNullOrWhiteSpace(trimmed)) continue;
                taskSteps.Add(new TaskStep
                {
                    Title = trimmed,
                    UpdatedAtUtc = now
                });
            }
        }

        var task = new TaskItem
        {
            Title = title.Trim(),
            Notes = notes?.Trim() ?? string.Empty,
            FolderId = targetFolderId,
            IsImportant = isImportant,
            StartDate = startDate ?? DateTimeOffset.Now,
            PlannedDate = plannedDate,
            Deadline = deadline,
            EstimatedDurationMinutes = normalizedEstimate,
            Steps = taskSteps,
            UpdatedAtUtc = now
        };

        Store.Tasks.Insert(0, task);
        _tasksById[task.Id] = task;
        Save();
        return task;
    }

    public void UpdateTask(TaskItem task)
    {
        var existing = GetTaskById(task.Id);
        if (existing is null) return;

        existing.Title = task.Title.Trim();
        existing.Notes = task.Notes?.Trim() ?? string.Empty;
        existing.FolderId = task.FolderId;
        existing.StartDate = task.StartDate;
        existing.PlannedDate = task.PlannedDate;
        existing.Deadline = task.Deadline;
        existing.EstimatedDurationMinutes = task.EstimatedDurationMinutes is > 0
            ? Math.Clamp(task.EstimatedDurationMinutes.Value, 1, 10080)
            : null;
        existing.FocusedSeconds = Math.Max(0, task.FocusedSeconds);
        existing.OvertimeAlerted = existing.IsFocusOvertime && task.OvertimeAlerted;
        existing.IsCompleted = task.IsCompleted;
        existing.IsImportant = task.IsImportant;
        existing.CompletedAt = task.CompletedAt;
        existing.UpdatedAtUtc = DateTimeOffset.UtcNow;
        Save();
    }

    public bool ToggleTaskImportant(Guid taskId)
    {
        var task = GetTaskById(taskId);
        if (task is null) return false;
        task.IsImportant = !task.IsImportant;
        task.UpdatedAtUtc = DateTimeOffset.UtcNow;
        Save();
        return true;
    }

    public bool ToggleTaskCompleted(Guid taskId, bool? forceValue = null, bool suppressCompletionSound = false)
    {
        var task = GetTaskById(taskId);
        if (task is null) return false;

        bool wasCompleted = task.IsCompleted;
        var next = forceValue ?? !task.IsCompleted;
        task.IsCompleted = next;
        task.CompletedAt = next ? DateTimeOffset.Now : null;
        task.UpdatedAtUtc = DateTimeOffset.UtcNow;
        Save();
        if (!suppressCompletionSound && !wasCompleted && next)
        {
            TaskCompleted?.Invoke(this, task);
        }
        return true;
    }

    public TaskStep? AddTaskStep(Guid taskId, string title)
    {
        var task = GetTaskById(taskId);
        var trimmed = title?.Trim();
        if (task is null || string.IsNullOrWhiteSpace(trimmed)) return null;

        var now = DateTimeOffset.UtcNow;
        task.Steps ??= [];
        var step = new TaskStep { Title = trimmed, UpdatedAtUtc = now };
        task.Steps.Add(step);
        task.UpdatedAtUtc = now;
        Save();
        return step;
    }

    public bool ToggleTaskStepCompleted(Guid taskId, Guid stepId, bool? forceValue = null)
    {
        var task = GetTaskById(taskId);
        var step = task?.Steps?.FirstOrDefault(s => s.Id == stepId);
        if (step is null || task is null) return false;

        var now = DateTimeOffset.UtcNow;
        step.IsCompleted = forceValue ?? !step.IsCompleted;
        step.UpdatedAtUtc = now;
        task.UpdatedAtUtc = now;
        Save();
        return true;
    }

    public bool UpdateTaskStepTitle(Guid taskId, Guid stepId, string title)
    {
        var task = GetTaskById(taskId);
        var step = task?.Steps?.FirstOrDefault(s => s.Id == stepId);
        var trimmed = title?.Trim();
        if (step is null || task is null || string.IsNullOrWhiteSpace(trimmed)) return false;

        if (string.Equals(step.Title, trimmed, StringComparison.Ordinal)) return true;
        var now = DateTimeOffset.UtcNow;
        step.Title = trimmed;
        step.UpdatedAtUtc = now;
        task.UpdatedAtUtc = now;
        Save();
        return true;
    }

    public bool DeleteTaskStep(Guid taskId, Guid stepId)
    {
        var task = GetTaskById(taskId);
        if (task?.Steps is null) return false;

        var removed = task.Steps.RemoveAll(s => s.Id == stepId) > 0;
        if (removed)
        {
            task.UpdatedAtUtc = DateTimeOffset.UtcNow;
            Save();
        }
        return removed;
    }

    public bool DeleteTask(Guid taskId)
    {
        if (!_tasksById.TryGetValue(taskId, out var task)) return false;
        Store.Tasks.Remove(task);
        _tasksById.Remove(taskId);
        if (Store.FocusSettings.LastFocusTaskId == taskId)
        {
            Store.FocusSettings.LastFocusTaskId = null;
        }
        RecordTombstone("task", taskId);
        Save();
        return true;
    }

    /// <summary>
    /// Restores a previously deleted task snapshot for 5s Undo.
    /// Removes the local tombstone and refreshes UpdatedAtUtc so LWW sync keeps it.
    /// </summary>
    public bool RestoreTaskSnapshot(TaskItem snapshot)
    {
        if (snapshot is null || snapshot.Id == Guid.Empty) return false;
        Store.DeletedEntities?.RemoveAll(d =>
            string.Equals(d.EntityType, "task", StringComparison.OrdinalIgnoreCase) &&
            d.EntityId == snapshot.Id);

        snapshot.UpdatedAtUtc = DateTimeOffset.UtcNow;
        if (!_tasksById.ContainsKey(snapshot.Id))
        {
            Store.Tasks.Insert(0, snapshot);
            _tasksById[snapshot.Id] = snapshot;
        }
        Save();
        return true;
    }

    public string GetFolderName(Guid? folderId) =>
        GetFolderById(folderId)?.Name ?? string.Empty;

    public FolderItem? GetFolderById(Guid? folderId) =>
        folderId.HasValue && folderId.Value != Guid.Empty && _foldersById.TryGetValue(folderId.Value, out var folder)
            ? folder
            : null;

    public TaskItem? GetTaskById(Guid? taskId) =>
        taskId.HasValue && _tasksById.TryGetValue(taskId.Value, out var task) ? task : null;

    // -------------------------------------------------------------------------
    // Timer Presets CRUD & JSON Import/Export
    // -------------------------------------------------------------------------

    public TimerPreset? GetTimerPresetById(Guid? presetId) =>
        presetId.HasValue && presetId.Value != Guid.Empty
            ? Store.TimerPresets.FirstOrDefault(p => p.Id == presetId.Value)
            : null;

    private static TimerPreset NormalizeTimerPreset(TimerPreset raw, int fallbackSortOrder, bool regenerateIds = false)
    {
        var nowUtc = DateTimeOffset.UtcNow;
        var cleanSegments = new List<TimerSegment>();
        foreach (var seg in raw.Segments ?? [])
        {
            if (seg is null) continue;
            var hex = !string.IsNullOrWhiteSpace(seg.ColorHex) && Helpers.Ui.TryParseHexColor(seg.ColorHex, out var parsed)
                ? Helpers.Ui.ColorToHex(parsed)
                : (seg.IsBreak ? "#30A46C" : "#5B5BD6");
            cleanSegments.Add(new TimerSegment
            {
                Id = regenerateIds || seg.Id == Guid.Empty ? Guid.NewGuid() : seg.Id,
                Name = string.IsNullOrWhiteSpace(seg.Name) ? (seg.IsBreak ? "休息" : "专注") : seg.Name.Trim(),
                Kind = seg.IsBreak ? "Break" : "Focus",
                DurationSeconds = Math.Clamp(seg.DurationSeconds, 5, 86400),
                ColorHex = hex
            });
        }

        if (cleanSegments.Count == 0)
        {
            cleanSegments.Add(new TimerSegment
            {
                Id = Guid.NewGuid(),
                Name = "专注",
                Kind = "Focus",
                DurationSeconds = 1500,
                ColorHex = "#5B5BD6"
            });
        }

        return new TimerPreset
        {
            Id = regenerateIds || raw.Id == Guid.Empty ? Guid.NewGuid() : raw.Id,
            Name = string.IsNullOrWhiteSpace(raw.Name) ? "自定义方案" : raw.Name.Trim(),
            SortOrder = raw.SortOrder >= 0 ? raw.SortOrder : fallbackSortOrder,
            LoopEnabled = raw.LoopEnabled,
            WarningBeforeEndSeconds = Math.Clamp(raw.WarningBeforeEndSeconds, 0, 3600),
            Segments = cleanSegments,
            CreatedAt = raw.CreatedAt == default ? DateTimeOffset.Now : raw.CreatedAt,
            UpdatedAtUtc = regenerateIds ? nowUtc : (raw.UpdatedAtUtc == default ? nowUtc : raw.UpdatedAtUtc)
        };
    }

    public TimerPreset UpsertTimerPreset(TimerPreset preset)
    {
        Store.TimerPresets ??= [];
        int existingIdx = Store.TimerPresets.FindIndex(p => p.Id == preset.Id);
        int sortOrder = existingIdx >= 0 ? Store.TimerPresets[existingIdx].SortOrder : Store.TimerPresets.Count;
        var normalized = NormalizeTimerPreset(preset, sortOrder, regenerateIds: false);
        normalized.SortOrder = preset.SortOrder >= 0 ? preset.SortOrder : sortOrder;
        normalized.UpdatedAtUtc = DateTimeOffset.UtcNow;

        if (existingIdx >= 0)
        {
            Store.TimerPresets[existingIdx] = normalized;
        }
        else
        {
            Store.TimerPresets.Add(normalized);
        }

        Store.DefaultTimerPresetsSeeded = true;
        Save();
        return normalized;
    }

    public bool DeleteTimerPreset(Guid presetId)
    {
        Store.TimerPresets ??= [];
        var removed = Store.TimerPresets.RemoveAll(p => p.Id == presetId) > 0;
        if (!removed) return false;

        if (Store.FocusSettings.SelectedTimerPresetId == presetId)
        {
            Store.FocusSettings.SelectedTimerPresetId = Store.TimerPresets.FirstOrDefault()?.Id;
        }
        RecordTombstone("timer_preset", presetId);
        Save();
        return true;
    }

    public string ExportTimerPresetsJson(IEnumerable<TimerPreset> presets)
    {
        var bundle = new TimerPresetExportBundle
        {
            V = 1,
            Kind = "nanoneuro_timer_presets",
            ExportedAtUtc = DateTimeOffset.UtcNow,
            Presets = presets.Select(p => NormalizeTimerPreset(p, p.SortOrder)).ToList()
        };
        return JsonSerializer.Serialize(bundle, JsonOptions);
    }

    public int ImportTimerPresetsJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new InvalidDataException("导入文件为空。");
        }

        List<TimerPreset> parsedList = [];
        using (var doc = JsonDocument.Parse(json))
        {
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Array)
            {
                parsedList = JsonSerializer.Deserialize<List<TimerPreset>>(json, JsonOptions) ?? [];
            }
            else if (root.ValueKind == JsonValueKind.Object)
            {
                if (root.TryGetProperty("Presets", out _) || root.TryGetProperty("presets", out _))
                {
                    var bundle = JsonSerializer.Deserialize<TimerPresetExportBundle>(json, JsonOptions);
                    parsedList = bundle?.Presets ?? [];
                }
                else if (root.TryGetProperty("Segments", out _) || root.TryGetProperty("segments", out _))
                {
                    var single = JsonSerializer.Deserialize<TimerPreset>(json, JsonOptions);
                    if (single is not null) parsedList.Add(single);
                }
            }
        }

        if (parsedList.Count == 0)
        {
            throw new InvalidDataException("未在 JSON 中找到有效的计时方案。");
        }

        Store.TimerPresets ??= [];
        int imported = 0;
        foreach (var raw in parsedList)
        {
            if (raw.Segments is null || raw.Segments.Count == 0) continue;
            var normalized = NormalizeTimerPreset(raw, Store.TimerPresets.Count, regenerateIds: true);
            normalized.SortOrder = Store.TimerPresets.Count;
            Store.TimerPresets.Add(normalized);
            imported++;
        }

        if (imported == 0)
        {
            throw new InvalidDataException("计时方案至少需要包含 1 个有效板块。");
        }

        Store.DefaultTimerPresetsSeeded = true;
        Save();
        return imported;
    }
}
