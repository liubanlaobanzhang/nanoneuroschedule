namespace NanoNeuroSchedule.Models;

public sealed class DeletedEntityRecord
{
    public string EntityType { get; set; } = string.Empty; // "folder" | "task" | "alias"
    public Guid EntityId { get; set; }
    public DateTimeOffset DeletedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class SyncSettings
{
    public bool SyncEnabled { get; set; }
    public string ServerUrl { get; set; } = "https://nanoneuro.cc.cd/workcenter/sync";
    public string RoomId { get; set; } = string.Empty;
    public string AuthToken { get; set; } = string.Empty;
    public string MasterKeyBase64 { get; set; } = string.Empty;
    public string DeviceId { get; set; } = string.Empty;
    public string DeviceName { get; set; } = Environment.MachineName;
    public long LastSyncedRevision { get; set; }
    public bool AllowMobileBiometricRemoteUnlock { get; set; } = true;
}

public sealed class EncryptedEnvelope
{
    public int V { get; set; } = 1;
    public string Alg { get; set; } = "AES-256-GCM";
    public string Nonce { get; set; } = string.Empty;
    public string Ciphertext { get; set; } = string.Empty;
    public string Aad { get; set; } = string.Empty;
}

public sealed class PairingConfig
{
    public int V { get; set; } = 1;
    public string ServerUrl { get; set; } = "https://nanoneuro.cc.cd/workcenter/sync";
    public string RoomId { get; set; } = string.Empty;
    public string AuthToken { get; set; } = string.Empty;
    public string MasterKey { get; set; } = string.Empty;
}

public sealed class FocusSyncData
{
    public int WorkMinutes { get; set; } = 25;
    public int ShortBreakMinutes { get; set; } = 5;
    public int LongBreakMinutes { get; set; } = 15;
    public string CompletedPomodorosDate { get; set; } = string.Empty;
    public int CompletedPomodorosToday { get; set; }
    public Guid? LastFocusTaskId { get; set; }
    public DateTimeOffset FocusConfigUpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class SyncPayloadV1
{
    public int SchemaVersion { get; set; } = 1;
    public DateTimeOffset GeneratedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public List<FolderItem> Folders { get; set; } = [];
    public List<TaskItem> Tasks { get; set; } = [];
    public List<UriFolderAlias> UriFolderAliases { get; set; } = [];
    public List<DeletedEntityRecord> DeletedEntities { get; set; } = [];
    public List<TimerPreset> TimerPresets { get; set; } = [];
    public FocusSyncData FocusSync { get; set; } = new();
}

public sealed class EncryptedFileExportWrapper
{
    public int V { get; set; } = 1;
    public string Kind { get; set; } = "nanoneuro_workcenter_export";
    public string KeyMode { get; set; } = "room_key"; // "room_key" | "passphrase"
    public string? KdfSaltBase64 { get; set; }
    public int KdfIterations { get; set; } = 100_000;
    public EncryptedEnvelope Envelope { get; set; } = new();
}

public sealed class PeerDeviceInfo
{
    public string DeviceId { get; set; } = string.Empty;
    public string DeviceName { get; set; } = string.Empty;
    public string Platform { get; set; } = string.Empty;
    public string ConnectedAtUtc { get; set; } = string.Empty;
}

public sealed class WsInnerMessage
{
    public string MsgId { get; set; } = Guid.NewGuid().ToString("N");
    public DateTimeOffset SentAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public string SenderDeviceId { get; set; } = string.Empty;
    public string SenderDeviceName { get; set; } = string.Empty;
    public string SenderPlatform { get; set; } = "windows";
    public string Type { get; set; } = string.Empty; // timer_state | timer_command | remote_verify_and_act | remote_verify_result | snapshot_ping
    public System.Text.Json.JsonElement Payload { get; set; }
}

public sealed class TimerStatePayload
{
    public string Phase { get; set; } = "Work";
    public int TotalSeconds { get; set; } = 1500;
    public int RemainingSeconds { get; set; } = 1500;
    public bool IsRunning { get; set; }
    public DateTimeOffset? PhaseEndAtUtc { get; set; }
    public Guid? CurrentFocusTaskId { get; set; }
    public int CompletedPomodorosToday { get; set; }
    public string CompletedPomodorosDate { get; set; } = string.Empty;
    public bool IsWindowsForcedFullscreenLocked { get; set; }
    public bool IsWindowsMiniTimerVisible { get; set; }
    public long StateSeq { get; set; }
    public string TimerMode { get; set; } = "Pomodoro"; // Pomodoro | CustomPlan
    public Guid? ActivePresetId { get; set; }
    public TimerPreset? ActivePresetSnapshot { get; set; }
    public int CurrentSegmentIndex { get; set; }
    public int TotalPlanRemainingSeconds { get; set; }
}

public sealed class TimerCommandPayload
{
    public string Action { get; set; } = string.Empty; // start | pause | reset | set_phase | set_minutes | set_task | complete_bound_task | request_state | toggle_mini_timer | minimize_to_tray | set_mode | select_preset | next_segment | prev_segment
    public string? Phase { get; set; }
    public int? Minutes { get; set; }
    public Guid? TaskId { get; set; }
    public bool? ForcedFullscreen { get; set; }
    public string? Mode { get; set; }
    public Guid? PresetId { get; set; }
}

public sealed class RemoteVerifyRequestPayload
{
    public string RequestId { get; set; } = Guid.NewGuid().ToString("N");
    public string Action { get; set; } = string.Empty; // start_forced_fullscreen | unlock_fullscreen
    public string AuthMethod { get; set; } = string.Empty; // biometric | pin
    public string? Pin { get; set; }
    public int? Minutes { get; set; }
    public Guid? TaskId { get; set; }
    public string? Mode { get; set; }
    public Guid? PresetId { get; set; }
}

public sealed class RemoteVerifyResultPayload
{
    public string RequestId { get; set; } = string.Empty;
    public string Action { get; set; } = string.Empty;
    public bool Success { get; set; }
    public string Message { get; set; } = string.Empty;
    public bool IsWindowsForcedFullscreenLocked { get; set; }
}
