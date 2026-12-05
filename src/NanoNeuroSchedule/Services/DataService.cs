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

    public event EventHandler? DataChanged;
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
                    EnsureDefaultPinInitialized();
                    NormalizeOrphanFolderIds();
                    RebuildLookupCaches();
                    return;
                }
            }
            catch
            {
                // Fall back to fresh seed if file is corrupted.
            }
        }

        SeedSampleData();
        EnsureDefaultPinInitialized();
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

    private void EnsureDefaultPinInitialized()
    {
        if (string.IsNullOrWhiteSpace(Store.FocusSettings.PinHashBase64) ||
            string.IsNullOrWhiteSpace(Store.FocusSettings.PinSaltBase64))
        {
            SecurityAuthService.ApplyPin(Store.FocusSettings, "123456", isDefault: true);
        }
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
            DataChanged?.Invoke(this, EventArgs.Empty);
        }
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

        var folder = new FolderItem
        {
            Name = trimmed,
            SortOrder = Store.Folders.Count,
            ColorIndex = colorIndex,
            CustomColorHex = normalizedHex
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
        Save();
    }

    public bool DeleteFolder(Guid folderId)
    {
        var folder = GetFolderById(folderId);
        if (folder is null) return false;

        foreach (var task in Store.Tasks.Where(t => t.FolderId == folderId))
        {
            task.FolderId = null;
        }

        Store.UriFolderAliases.RemoveAll(a => a.TargetFolderId == folderId);
        Store.Folders.Remove(folder);
        _foldersById.Remove(folderId);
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

        for (int i = 0; i < ordered.Count; i++)
        {
            ordered[i].SortOrder = i;
        }
        Store.Folders = ordered;
        Save();
        return true;
    }

    public bool ReorderTask(Guid sourceTaskId, Guid targetTaskId, bool syncFolder = true)
    {
        if (sourceTaskId == targetTaskId) return false;
        int srcIdx = Store.Tasks.FindIndex(t => t.Id == sourceTaskId);
        int tgtIdx = Store.Tasks.FindIndex(t => t.Id == targetTaskId);
        if (srcIdx < 0 || tgtIdx < 0) return false;

        var src = Store.Tasks[srcIdx];
        var tgt = Store.Tasks[tgtIdx];
        if (syncFolder)
        {
            src.FolderId = tgt.FolderId;
        }

        Store.Tasks.RemoveAt(srcIdx);
        Store.Tasks.Insert(tgtIdx, src);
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
        if (existing is not null)
        {
            existing.Alias = trimmed;
            existing.TargetFolderId = targetFolderId;
        }
        else
        {
            Store.UriFolderAliases.Add(new UriFolderAlias
            {
                Alias = trimmed,
                TargetFolderId = targetFolderId
            });
        }

        return true;
    }

    public bool DeleteUriFolderAlias(Guid aliasId)
    {
        var removed = Store.UriFolderAliases.RemoveAll(a => a.Id == aliasId) > 0;
        if (removed)
        {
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
        bool isImportant = false)
    {
        Guid? targetFolderId = folderId.HasValue &&
                               folderId.Value != Guid.Empty &&
                               _foldersById.ContainsKey(folderId.Value)
            ? folderId.Value
            : null;

        var task = new TaskItem
        {
            Title = title.Trim(),
            Notes = notes?.Trim() ?? string.Empty,
            FolderId = targetFolderId,
            IsImportant = isImportant,
            StartDate = startDate ?? DateTimeOffset.Now,
            PlannedDate = plannedDate,
            Deadline = deadline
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
        existing.IsCompleted = task.IsCompleted;
        existing.IsImportant = task.IsImportant;
        existing.CompletedAt = task.CompletedAt;
        Save();
    }

    public bool ToggleTaskImportant(Guid taskId)
    {
        var task = GetTaskById(taskId);
        if (task is null) return false;
        task.IsImportant = !task.IsImportant;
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

        task.Steps ??= [];
        var step = new TaskStep { Title = trimmed };
        task.Steps.Add(step);
        Save();
        return step;
    }

    public bool ToggleTaskStepCompleted(Guid taskId, Guid stepId, bool? forceValue = null)
    {
        var task = GetTaskById(taskId);
        var step = task?.Steps?.FirstOrDefault(s => s.Id == stepId);
        if (step is null) return false;

        step.IsCompleted = forceValue ?? !step.IsCompleted;
        Save();
        return true;
    }

    public bool UpdateTaskStepTitle(Guid taskId, Guid stepId, string title)
    {
        var task = GetTaskById(taskId);
        var step = task?.Steps?.FirstOrDefault(s => s.Id == stepId);
        var trimmed = title?.Trim();
        if (step is null || string.IsNullOrWhiteSpace(trimmed)) return false;

        if (string.Equals(step.Title, trimmed, StringComparison.Ordinal)) return true;
        step.Title = trimmed;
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
}
