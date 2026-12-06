using System.Text.Json.Serialization;

namespace NanoNeuroSchedule.Models;

public sealed class TaskStep
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Title { get; set; } = string.Empty;
    public bool IsCompleted { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class TaskItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Title { get; set; } = string.Empty;
    public string Notes { get; set; } = string.Empty;
    public Guid? FolderId { get; set; }
    public bool IsCompleted { get; set; }
    public bool IsImportant { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }

    /// <summary>
    /// Optional start date/time for Deadline Gantt bar rendering.
    /// Defaults to CreatedAt when omitted.
    /// </summary>
    public DateTimeOffset? StartDate { get; set; }

    /// <summary>
    /// The day this task is scheduled on in the Timeline (Tab 2).
    /// </summary>
    public DateTimeOffset? PlannedDate { get; set; }

    /// <summary>
    /// Optional task deadline (DDL) shown across Task List and Deadline Event Week (Tab 4).
    /// </summary>
    public DateTimeOffset? Deadline { get; set; }

    /// <summary>
    /// Optional expected completion duration in minutes.
    /// </summary>
    public int? EstimatedDurationMinutes { get; set; }

    /// <summary>
    /// Accumulated Work Pomodoro focus seconds recorded against this task.
    /// </summary>
    public int FocusedSeconds { get; set; }

    /// <summary>
    /// Tracks whether the +25% overtime reminder has already fired for the current overrun.
    /// </summary>
    public bool OvertimeAlerted { get; set; }

    public List<TaskStep> Steps { get; set; } = [];

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.Now;
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    [JsonIgnore]
    public DateTimeOffset EffectiveStartDate => StartDate ?? CreatedAt;

    [JsonIgnore]
    public int? OvertimeThresholdSeconds => EstimatedDurationMinutes is > 0 ? EstimatedDurationMinutes.Value * 75 : null;

    [JsonIgnore]
    public bool IsFocusOvertime => OvertimeThresholdSeconds is int threshold && FocusedSeconds > threshold;

    public bool IsAssignedToDate(DateOnly date)
    {
        if (PlannedDate.HasValue)
        {
            return DateOnly.FromDateTime(PlannedDate.Value.LocalDateTime) == date;
        }

        if (Deadline.HasValue)
        {
            return DateOnly.FromDateTime(Deadline.Value.LocalDateTime) == date;
        }

        return false;
    }
}
