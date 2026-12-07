using System.Text.Json.Serialization;

namespace NanoNeuroSchedule.Models;

public enum TimerMode
{
    Pomodoro,
    CustomPlan
}

public enum TimerSegmentKind
{
    Focus,
    Break
}

public sealed class TimerSegment
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "专注";
    public string Kind { get; set; } = "Focus"; // "Focus" | "Break"
    public int DurationSeconds { get; set; } = 1500;
    public string ColorHex { get; set; } = "#5B5BD6";

    [JsonIgnore]
    public bool IsBreak => string.Equals(Kind, "Break", StringComparison.OrdinalIgnoreCase);
}

public sealed class TimerPreset
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "未命名方案";
    public int SortOrder { get; set; }
    public bool LoopEnabled { get; set; }
    public int WarningBeforeEndSeconds { get; set; } = 60;
    public List<TimerSegment> Segments { get; set; } = [];
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.Now;
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    [JsonIgnore]
    public int TotalDurationSeconds => Segments?.Sum(s => Math.Max(5, s.DurationSeconds)) ?? 0;
}

public sealed class TimerPresetExportBundle
{
    public int V { get; set; } = 1;
    public string Kind { get; set; } = "nanoneuro_timer_presets";
    public DateTimeOffset ExportedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public List<TimerPreset> Presets { get; set; } = [];
}

public sealed record PlanSegmentRecord(
    string SegmentName,
    string Kind,
    string ColorHex,
    int PlannedSeconds,
    int ActualSeconds,
    bool SkippedEarly,
    bool Completed);

public sealed record PlanCompletedEventArgs(
    string PresetName,
    IReadOnlyList<PlanSegmentRecord> Records);

public static class TimerPresetDefaults
{
    private static readonly DateTimeOffset SeedUtc = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public static List<TimerPreset> CreateBuiltInPresets() =>
    [
        new TimerPreset
        {
            Id = new Guid("11111111-1111-4111-8111-000000000001"),
            Name = "标准考试（120 分钟）",
            SortOrder = 0,
            LoopEnabled = false,
            WarningBeforeEndSeconds = 60,
            CreatedAt = SeedUtc,
            UpdatedAtUtc = SeedUtc,
            Segments =
            [
                new TimerSegment
                {
                    Id = new Guid("21111111-1111-4111-8111-000000000001"),
                    Name = "选择题",
                    Kind = "Focus",
                    DurationSeconds = 1800,
                    ColorHex = "#5B5BD6"
                },
                new TimerSegment
                {
                    Id = new Guid("21111111-1111-4111-8111-000000000002"),
                    Name = "简答题",
                    Kind = "Focus",
                    DurationSeconds = 2100,
                    ColorHex = "#12A594"
                },
                new TimerSegment
                {
                    Id = new Guid("21111111-1111-4111-8111-000000000003"),
                    Name = "综合大题",
                    Kind = "Focus",
                    DurationSeconds = 2400,
                    ColorHex = "#E39A0B"
                },
                new TimerSegment
                {
                    Id = new Guid("21111111-1111-4111-8111-000000000004"),
                    Name = "复查检查",
                    Kind = "Focus",
                    DurationSeconds = 900,
                    ColorHex = "#E5484D"
                }
            ]
        },
        new TimerPreset
        {
            Id = new Guid("11111111-1111-4111-8111-000000000002"),
            Name = "英语模考（120 分钟）",
            SortOrder = 1,
            LoopEnabled = false,
            WarningBeforeEndSeconds = 60,
            CreatedAt = SeedUtc,
            UpdatedAtUtc = SeedUtc,
            Segments =
            [
                new TimerSegment
                {
                    Id = new Guid("21111111-1111-4111-8111-000000000005"),
                    Name = "听力",
                    Kind = "Focus",
                    DurationSeconds = 1500,
                    ColorHex = "#0090FF"
                },
                new TimerSegment
                {
                    Id = new Guid("21111111-1111-4111-8111-000000000006"),
                    Name = "阅读理解",
                    Kind = "Focus",
                    DurationSeconds = 2700,
                    ColorHex = "#5B5BD6"
                },
                new TimerSegment
                {
                    Id = new Guid("21111111-1111-4111-8111-000000000007"),
                    Name = "写作",
                    Kind = "Focus",
                    DurationSeconds = 2100,
                    ColorHex = "#8E4EC6"
                },
                new TimerSegment
                {
                    Id = new Guid("21111111-1111-4111-8111-000000000008"),
                    Name = "复查检查",
                    Kind = "Focus",
                    DurationSeconds = 900,
                    ColorHex = "#30A46C"
                }
            ]
        },
        new TimerPreset
        {
            Id = new Guid("11111111-1111-4111-8111-000000000003"),
            Name = "深度双段冲刺（100 分钟）",
            SortOrder = 2,
            LoopEnabled = false,
            WarningBeforeEndSeconds = 60,
            CreatedAt = SeedUtc,
            UpdatedAtUtc = SeedUtc,
            Segments =
            [
                new TimerSegment
                {
                    Id = new Guid("21111111-1111-4111-8111-000000000009"),
                    Name = "第一段专注",
                    Kind = "Focus",
                    DurationSeconds = 2700,
                    ColorHex = "#E5484D"
                },
                new TimerSegment
                {
                    Id = new Guid("21111111-1111-4111-8111-000000000010"),
                    Name = "中场休息",
                    Kind = "Break",
                    DurationSeconds = 600,
                    ColorHex = "#30A46C"
                },
                new TimerSegment
                {
                    Id = new Guid("21111111-1111-4111-8111-000000000011"),
                    Name = "第二段专注",
                    Kind = "Focus",
                    DurationSeconds = 2700,
                    ColorHex = "#5B5BD6"
                }
            ]
        }
    ];
}
