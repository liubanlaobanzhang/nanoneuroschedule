namespace NanoNeuroSchedule.Models;

public sealed class AppDataStore
{
    public List<FolderItem> Folders { get; set; } = [];
    public List<TaskItem> Tasks { get; set; } = [];
    public FocusSettings FocusSettings { get; set; } = new();
    public string AppTheme { get; set; } = "Default"; // Default | Light | Dark
    public string CustomFontFamily { get; set; } = string.Empty;
    public bool CompletionSoundEnabled { get; set; } = true;
    public string CompletionSoundFile { get; set; } = string.Empty;
}
