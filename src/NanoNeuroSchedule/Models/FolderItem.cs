namespace NanoNeuroSchedule.Models;

public sealed class FolderItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
    public int SortOrder { get; set; }
    public int ColorIndex { get; set; } = -1; // -1 = auto / custom hex
    public string? CustomColorHex { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.Now;
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}
