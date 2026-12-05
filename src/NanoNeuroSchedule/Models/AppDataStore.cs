namespace NanoNeuroSchedule.Models;

public sealed class UriFolderAlias
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Alias { get; set; } = string.Empty;
    public Guid TargetFolderId { get; set; }
}

public sealed class AppDataStore
{
    public List<FolderItem> Folders { get; set; } = [];
    public List<TaskItem> Tasks { get; set; } = [];
    public List<UriFolderAlias> UriFolderAliases { get; set; } = [];
    public FocusSettings FocusSettings { get; set; } = new();
    public string AppTheme { get; set; } = "Default"; // Default | Light | Dark
    public string CustomFontFamily { get; set; } = string.Empty;
    public bool CompletionSoundEnabled { get; set; } = true;
    public string CompletionSoundFile { get; set; } = string.Empty;
    public bool AnimationsEnabled { get; set; } = true;
}
