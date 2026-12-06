namespace NanoNeuroSchedule.Models;

public sealed class FocusSettings
{
    public int WorkMinutes { get; set; } = 25;
    public int ShortBreakMinutes { get; set; } = 5;
    public int LongBreakMinutes { get; set; } = 15;
    public bool EnableForcedFullscreen { get; set; }
    public bool AlwaysOnTopMini { get; set; }
    public Guid? LastFocusTaskId { get; set; }

    // Daily completed Pomodoro counter
    public string CompletedPomodorosDate { get; set; } = string.Empty; // yyyy-MM-dd (local)
    public int CompletedPomodorosToday { get; set; }

    // Persisted focus session state across restarts
    public string ActiveTimerMode { get; set; } = "Pomodoro"; // Pomodoro | CustomPlan
    public Guid? SelectedTimerPresetId { get; set; }
    public int SavedPlanSegmentIndex { get; set; }
    public bool HasSavedPlanSessionStarted { get; set; }
    public bool PreferTotalRemainingDisplay { get; set; }
    public string SavedPhase { get; set; } = "Work"; // Work | ShortBreak | LongBreak
    public int SavedTotalSeconds { get; set; }
    public int SavedRemainingSeconds { get; set; }
    public bool HasSavedSession { get; set; }

    // 6-digit PIN fallback (salted SHA-256)
    public string PinSaltBase64 { get; set; } = string.Empty;
    public string PinHashBase64 { get; set; } = string.Empty;
    public bool IsDefaultPin { get; set; } = true;

    // Windows WebAuthn Passkey metadata
    public string PasskeyRpId { get; set; } = "nanoneuroschedule.local";
    public string? PasskeyUserIdBase64 { get; set; }
    public string? PasskeyCredentialIdBase64 { get; set; }
    public DateTimeOffset? PasskeyRegisteredAt { get; set; }
    public DateTimeOffset FocusConfigUpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}
