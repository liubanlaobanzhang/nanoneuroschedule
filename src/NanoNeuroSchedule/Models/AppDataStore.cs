namespace NanoNeuroSchedule.Models;

public sealed class AppDataStore
{
    public List<FolderItem> Folders { get; set; } = [];
    public List<TaskItem> Tasks { get; set; } = [];
    public FocusSettings FocusSettings { get; set; } = new();
}
