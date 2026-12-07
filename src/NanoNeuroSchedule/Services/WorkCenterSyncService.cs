using System.Net;
using System.Net.Http.Headers;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Microsoft.UI.Dispatching;
using NanoNeuroSchedule.Models;

namespace NanoNeuroSchedule.Services;

public enum SyncConnectionState
{
    Disconnected,
    Connecting,
    Connected,
    Error
}

public sealed class WorkCenterSyncService : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly DataService _dataService;
    private readonly FocusTimerService _focusTimerService;
    private readonly SecurityAuthService _securityAuthService;
    private readonly DispatcherQueue _uiDispatcher;
    private readonly HttpClient _httpClient = new() { Timeout = TimeSpan.FromSeconds(20) };
    private readonly SemaphoreSlim _syncGate = new(1, 1);
    private readonly SemaphoreSlim _wsSendGate = new(1, 1);
    private readonly Dictionary<string, DateTimeOffset> _seenMsgIds = new();
    private readonly Queue<DateTimeOffset> _failedPinAttempts = new();
    private readonly object _securityLock = new();

    private CancellationTokenSource? _serviceCts;
    private ClientWebSocket? _webSocket;
    private CancellationTokenSource? _debounceCts;
    private long _stateSeq;
    private bool _disposed;

    public SyncConnectionState ConnectionState { get; private set; } = SyncConnectionState.Disconnected;
    public string StatusMessage { get; private set; } = "未启用";
    public DateTimeOffset? LastSyncedAtUtc { get; private set; }
    public List<PeerDeviceInfo> OnlinePeers { get; private set; } = [];

    public event EventHandler? StatusChanged;
    public event EventHandler<(string Title, string Message, bool IsError)>? RemoteNotification;

    public WorkCenterSyncService(
        DataService dataService,
        FocusTimerService focusTimerService,
        SecurityAuthService securityAuthService,
        DispatcherQueue uiDispatcher)
    {
        _dataService = dataService;
        _focusTimerService = focusTimerService;
        _securityAuthService = securityAuthService;
        _uiDispatcher = uiDispatcher;

        _dataService.DataChangedByLocalMutation += OnLocalDataMutated;
        _focusTimerService.ControlStateChanged += OnFocusControlStateChanged;
        _focusTimerService.ForcedFullscreenLockChanged += OnForcedFullscreenChanged;
    }

    public bool IsConfigured
    {
        get
        {
            var s = _dataService.Store.SyncSettings;
            return !string.IsNullOrWhiteSpace(s.ServerUrl) &&
                   !string.IsNullOrWhiteSpace(s.RoomId) &&
                   !string.IsNullOrWhiteSpace(s.AuthToken) &&
                   !string.IsNullOrWhiteSpace(s.MasterKeyBase64);
        }
    }

    public string BuildCurrentPairingCode()
    {
        var s = _dataService.Store.SyncSettings;
        var cfg = new PairingConfig
        {
            V = 1,
            ServerUrl = NormalizeServerUrl(s.ServerUrl),
            RoomId = s.RoomId,
            AuthToken = s.AuthToken,
            MasterKey = s.MasterKeyBase64
        };
        return SyncCryptoService.EncodePairingCode(cfg);
    }

    public void InitializeNewRoomAndEnable(string? serverUrl = null)
    {
        var s = _dataService.Store.SyncSettings;
        s.ServerUrl = NormalizeServerUrl(string.IsNullOrWhiteSpace(serverUrl) ? s.ServerUrl : serverUrl);
        s.RoomId = SyncCryptoService.GenerateRoomId();
        s.AuthToken = SyncCryptoService.GenerateAuthToken();
        s.MasterKeyBase64 = SyncCryptoService.GenerateMasterKeyBase64();
        s.LastSyncedRevision = 0;
        s.SyncEnabled = true;
        _dataService.SaveSyncMetadataOnly();
        Restart();
    }

    public bool ApplyPairingConfigAndEnable(PairingConfig config)
    {
        if (string.IsNullOrWhiteSpace(config.ServerUrl) ||
            string.IsNullOrWhiteSpace(config.RoomId) ||
            string.IsNullOrWhiteSpace(config.AuthToken) ||
            string.IsNullOrWhiteSpace(config.MasterKey))
        {
            return false;
        }

        var s = _dataService.Store.SyncSettings;
        s.ServerUrl = NormalizeServerUrl(config.ServerUrl);
        s.RoomId = config.RoomId.Trim();
        s.AuthToken = config.AuthToken.Trim();
        s.MasterKeyBase64 = config.MasterKey.Trim();
        s.LastSyncedRevision = 0;
        s.SyncEnabled = true;
        _dataService.SaveSyncMetadataOnly();
        Restart();
        return true;
    }

    public void SetSyncEnabled(bool enabled)
    {
        _dataService.Store.SyncSettings.SyncEnabled = enabled;
        _dataService.SaveSyncMetadataOnly();
        if (enabled) Restart();
        else Stop();
    }

    public void DisconnectAndClearPairing()
    {
        Stop();
        var s = _dataService.Store.SyncSettings;
        s.SyncEnabled = false;
        s.RoomId = string.Empty;
        s.AuthToken = string.Empty;
        s.MasterKeyBase64 = string.Empty;
        s.LastSyncedRevision = 0;
        _dataService.SaveSyncMetadataOnly();
        SetStatus(SyncConnectionState.Disconnected, "未配对");
    }

    public void StartIfEnabled()
    {
        if (_disposed) return;
        var s = _dataService.Store.SyncSettings;
        if (!s.SyncEnabled || !IsConfigured)
        {
            SetStatus(SyncConnectionState.Disconnected, IsConfigured ? "已暂停同步" : "未配对");
            return;
        }

        Stop();
        _serviceCts = new CancellationTokenSource();
        var token = _serviceCts.Token;
        _ = Task.Run(() => RunConnectionLoopAsync(token), token);
    }

    public void Restart()
    {
        Stop();
        StartIfEnabled();
    }

    public void Stop()
    {
        try { _debounceCts?.Cancel(); } catch { }
        try { _serviceCts?.Cancel(); } catch { }
        _serviceCts = null;

        var ws = _webSocket;
        _webSocket = null;
        if (ws is not null)
        {
            try { ws.Abort(); ws.Dispose(); } catch { }
        }

        OnlinePeers = [];
        SetStatus(SyncConnectionState.Disconnected, "已断开");
    }

    public async Task<(bool Success, string Message)> SyncNowAsync(CancellationToken ct = default)
    {
        if (!IsConfigured)
        {
            return (false, "尚未配置配对空间");
        }

        await _syncGate.WaitAsync(ct);
        try
        {
            var s = _dataService.Store.SyncSettings;
            var baseUrl = NormalizeServerUrl(s.ServerUrl);

            // 1. Register room idempotently
            var regBody = JsonSerializer.Serialize(new { roomId = s.RoomId, authToken = s.AuthToken });
            using var regReq = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/api/v1/rooms/register")
            {
                Content = new StringContent(regBody, Encoding.UTF8, "application/json")
            };
            using var regResp = await _httpClient.SendAsync(regReq, ct);
            if (!regResp.IsSuccessStatusCode)
            {
                var err = await regResp.Content.ReadAsStringAsync(ct);
                SetStatus(SyncConnectionState.Error, $"房间校验失败 ({(int)regResp.StatusCode})");
                return (false, $"房间校验失败: {err}");
            }

            // 2. Fetch current snapshot
            long remoteRevision = 0;
            SyncPayloadV1? remotePayload = null;

            using (var getReq = new HttpRequestMessage(HttpMethod.Get, $"{baseUrl}/api/v1/rooms/{s.RoomId}/snapshot"))
            {
                getReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", s.AuthToken);
                using var getResp = await _httpClient.SendAsync(getReq, ct);
                if (getResp.StatusCode == HttpStatusCode.OK)
                {
                    var body = await getResp.Content.ReadAsStringAsync(ct);
                    var doc = JsonDocument.Parse(body).RootElement;
                    remoteRevision = doc.GetProperty("revision").GetInt64();
                    var env = JsonSerializer.Deserialize<EncryptedEnvelope>(doc.GetProperty("envelope").GetRawText(), JsonOptions);
                    if (env is not null)
                    {
                        remotePayload = SyncCryptoService.DecryptJson<SyncPayloadV1>(env, s.MasterKeyBase64, $"{s.RoomId}:snapshot");
                    }
                }
                else if (getResp.StatusCode != HttpStatusCode.NotFound)
                {
                    SetStatus(SyncConnectionState.Error, $"拉取失败 ({(int)getResp.StatusCode})");
                    return (false, $"拉取快照失败 ({(int)getResp.StatusCode})");
                }
            }

            // 3. Merge & push loop (up to 3 conflict retries)
            for (int attempt = 0; attempt < 3; attempt++)
            {
                SyncPayloadV1 payloadToPush;
                bool localChanged = false;
                bool needsPush = true;

                if (remotePayload is not null)
                {
                    var mergeResult = await RunOnUiAsync(() =>
                    {
                        _focusTimerService.CheckDateRollover(notifySync: false);
                        return SyncMergeService.Merge(_dataService.Store, remotePayload, _focusTimerService.TodayKey);
                    });
                    payloadToPush = mergeResult.Merged;
                    localChanged = mergeResult.LocalChanged;
                    needsPush = mergeResult.RemoteNeedsPush;

                    if (localChanged)
                    {
                        await RunOnUiAsync(() =>
                        {
                            _dataService.ApplyMergedRemoteState(payloadToPush);
                            _focusTimerService.RefreshFromSyncedSettings();
                        });
                    }
                }
                else
                {
                    payloadToPush = await RunOnUiAsync(() =>
                    {
                        _focusTimerService.CheckDateRollover(notifySync: false);
                        return SyncMergeService.BuildSyncPayload(_dataService.Store, _focusTimerService.TodayKey);
                    });
                    needsPush = true;
                }

                if (!needsPush)
                {
                    s.LastSyncedRevision = remoteRevision;
                    _dataService.SaveSyncMetadataOnly();
                    LastSyncedAtUtc = DateTimeOffset.UtcNow;
                    RaiseStatusChanged();
                    return (true, "已与云端保持最新");
                }

                var encrypted = SyncCryptoService.EncryptJson(payloadToPush, s.MasterKeyBase64, $"{s.RoomId}:snapshot");
                var putBody = JsonSerializer.Serialize(new
                {
                    baseRevision = remoteRevision,
                    deviceId = s.DeviceId,
                    envelope = encrypted
                }, JsonOptions);

                using var putReq = new HttpRequestMessage(HttpMethod.Put, $"{baseUrl}/api/v1/rooms/{s.RoomId}/snapshot")
                {
                    Content = new StringContent(putBody, Encoding.UTF8, "application/json")
                };
                putReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", s.AuthToken);
                using var putResp = await _httpClient.SendAsync(putReq, ct);
                var putText = await putResp.Content.ReadAsStringAsync(ct);

                if (putResp.IsSuccessStatusCode)
                {
                    var doc = JsonDocument.Parse(putText).RootElement;
                    s.LastSyncedRevision = doc.GetProperty("revision").GetInt64();
                    _dataService.SaveSyncMetadataOnly();
                    LastSyncedAtUtc = DateTimeOffset.UtcNow;
                    RaiseStatusChanged();
                    return (true, "同步成功");
                }

                if (putResp.StatusCode == HttpStatusCode.Conflict)
                {
                    var doc = JsonDocument.Parse(putText).RootElement;
                    remoteRevision = doc.GetProperty("revision").GetInt64();
                    var env = JsonSerializer.Deserialize<EncryptedEnvelope>(doc.GetProperty("envelope").GetRawText(), JsonOptions);
                    remotePayload = env is not null
                        ? SyncCryptoService.DecryptJson<SyncPayloadV1>(env, s.MasterKeyBase64, $"{s.RoomId}:snapshot")
                        : null;
                    continue;
                }

                SetStatus(SyncConnectionState.Error, $"上传失败 ({(int)putResp.StatusCode})");
                return (false, $"上传失败: {putText}");
            }

            return (false, "同步冲突重试次数过多");
        }
        catch (OperationCanceledException)
        {
            return (false, "同步已取消");
        }
        catch (Exception ex)
        {
            SetStatus(SyncConnectionState.Error, $"同步异常: {ex.Message}");
            return (false, ex.Message);
        }
        finally
        {
            _syncGate.Release();
        }
    }

    private void OnLocalDataMutated(object? sender, EventArgs e)
    {
        if (!_dataService.Store.SyncSettings.SyncEnabled || !IsConfigured) return;
        ScheduleDebouncedPush();
    }

    private void ScheduleDebouncedPush()
    {
        try { _debounceCts?.Cancel(); } catch { }
        var cts = new CancellationTokenSource();
        _debounceCts = cts;
        var token = cts.Token;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(800, token);
                await SyncNowAsync(token);
            }
            catch (OperationCanceledException)
            {
            }
            catch
            {
            }
        }, token);
    }

    private void OnFocusControlStateChanged(object? sender, EventArgs e)
    {
        _ = BroadcastCurrentTimerStateAsync();
    }

    private void OnForcedFullscreenChanged(object? sender, bool locked)
    {
        _ = BroadcastCurrentTimerStateAsync();
    }

    private async Task RunConnectionLoopAsync(CancellationToken ct)
    {
        int backoffSec = 2;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                SetStatus(SyncConnectionState.Connecting, "正在连接同步服务器...");
                await SyncNowAsync(ct);

                var s = _dataService.Store.SyncSettings;
                var wsUrl = BuildWsUrl(s);

                using var ws = new ClientWebSocket();
                ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(25);
                await ws.ConnectAsync(new Uri(wsUrl), ct);

                _webSocket = ws;
                backoffSec = 2;
                SetStatus(SyncConnectionState.Connected, "已连接");

                await BroadcastCurrentTimerStateAsync();
                await ReceiveLoopAsync(ws, ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                SetStatus(SyncConnectionState.Error, $"连接断开，{backoffSec}s 后重连 ({ex.Message})");
            }
            finally
            {
                _webSocket = null;
                OnlinePeers = [];
                RaiseStatusChanged();
            }

            if (ct.IsCancellationRequested) break;
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(backoffSec), ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            backoffSec = Math.Min(30, backoffSec * 2);
        }
    }

    private async Task ReceiveLoopAsync(ClientWebSocket ws, CancellationToken ct)
    {
        var buffer = new byte[64 * 1024];
        using var ms = new MemoryStream();

        while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
        {
            ms.SetLength(0);
            WebSocketReceiveResult result;
            do
            {
                result = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), ct);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    return;
                }
                ms.Write(buffer, 0, result.Count);
            } while (!result.EndOfMessage);

            if (result.MessageType != WebSocketMessageType.Text) continue;

            var jsonText = Encoding.UTF8.GetString(ms.ToArray());
            await HandleRawServerFrameAsync(jsonText, ct);
        }
    }

    private async Task HandleRawServerFrameAsync(string jsonText, CancellationToken ct)
    {
        try
        {
            using var doc = JsonDocument.Parse(jsonText);
            var root = doc.RootElement;
            if (!root.TryGetProperty("type", out var typeProp)) return;
            var frameType = typeProp.GetString();

            switch (frameType)
            {
                case "presence":
                    if (root.TryGetProperty("devices", out var devsEl))
                    {
                        var list = JsonSerializer.Deserialize<List<PeerDeviceInfo>>(devsEl.GetRawText(), JsonOptions) ?? [];
                        OnlinePeers = list;
                        RaiseStatusChanged();
                    }
                    break;

                case "snapshot_updated":
                    _ = SyncNowAsync(ct);
                    break;

                case "relay":
                    if (root.TryGetProperty("envelope", out var envEl))
                    {
                        var fromDeviceId = root.TryGetProperty("fromDeviceId", out var fromEl) ? fromEl.GetString() : null;
                        var env = JsonSerializer.Deserialize<EncryptedEnvelope>(envEl.GetRawText(), JsonOptions);
                        if (env is not null)
                        {
                            await HandleEncryptedRelayAsync(fromDeviceId, env);
                        }
                    }
                    break;
            }
        }
        catch
        {
        }
    }

    private async Task HandleEncryptedRelayAsync(string? fromDeviceId, EncryptedEnvelope env)
    {
        var s = _dataService.Store.SyncSettings;
        if (string.IsNullOrWhiteSpace(s.MasterKeyBase64)) return;

        WsInnerMessage? msg;
        try
        {
            msg = SyncCryptoService.DecryptJson<WsInnerMessage>(env, s.MasterKeyBase64, $"{s.RoomId}:ws");
        }
        catch
        {
            return;
        }

        if (msg is null || string.Equals(msg.SenderDeviceId, s.DeviceId, StringComparison.Ordinal)) return;

        switch (msg.Type)
        {
            case "timer_state":
                {
                    var state = JsonSerializer.Deserialize<TimerStatePayload>(msg.Payload.GetRawText(), JsonOptions);
                    if (state is not null)
                    {
                        await RunOnUiAsync(() => _focusTimerService.ApplyRemoteTimerState(state));
                    }
                    break;
                }

            case "timer_command":
                {
                    if (!ValidateFreshMessage(msg)) return;
                    var cmd = JsonSerializer.Deserialize<TimerCommandPayload>(msg.Payload.GetRawText(), JsonOptions);
                    if (cmd is not null)
                    {
                        await HandleTimerCommandAsync(cmd);
                    }
                    break;
                }

            case "remote_verify_and_act":
                {
                    if (!ValidateFreshMessage(msg))
                    {
                        await SendVerifyResultAsync(fromDeviceId, "", "", false, "请求已过期或重复。");
                        return;
                    }
                    var req = JsonSerializer.Deserialize<RemoteVerifyRequestPayload>(msg.Payload.GetRawText(), JsonOptions);
                    if (req is not null)
                    {
                        await HandleRemoteVerifyAndActAsync(fromDeviceId, msg.SenderDeviceName, req);
                    }
                    break;
                }

            case "snapshot_ping":
                _ = SyncNowAsync();
                break;
        }
    }

    private async Task HandleTimerCommandAsync(TimerCommandPayload cmd)
    {
        await RunOnUiAsync(() =>
        {
            var action = (cmd.Action ?? string.Empty).Trim().ToLowerInvariant();
            switch (action)
            {
                case "request_state":
                    _ = BroadcastCurrentTimerStateAsync();
                    return;
                case "start":
                    if (_focusTimerService.IsForcedFullscreenLocked) return;
                    _focusTimerService.Start(enableForcedFullscreenOverride: cmd.ForcedFullscreen);
                    break;
                case "pause":
                    if (_focusTimerService.IsForcedFullscreenLocked) return;
                    _focusTimerService.Pause();
                    break;
                case "reset":
                    _focusTimerService.Reset();
                    break;
                case "set_phase":
                    if (Enum.TryParse<PomodoroPhase>(cmd.Phase, ignoreCase: true, out var ph))
                    {
                        _focusTimerService.SetPhase(ph);
                    }
                    break;
                case "set_minutes":
                    if (cmd.Minutes.HasValue)
                    {
                        _focusTimerService.SetCustomMinutesForCurrentPhase(cmd.Minutes.Value);
                    }
                    break;
                case "set_task":
                    _focusTimerService.SetFocusTask(cmd.TaskId);
                    break;
                case "complete_bound_task":
                    var targetId = cmd.TaskId ?? _focusTimerService.CurrentFocusTaskId;
                    if (targetId.HasValue)
                    {
                        _dataService.ToggleTaskCompleted(targetId.Value, forceValue: true);
                        _focusTimerService.SetFocusTask(null);
                    }
                    break;
                case "toggle_mini_timer":
                    App.CurrentApp.ToggleMiniTimerWindow();
                    _ = BroadcastCurrentTimerStateAsync();
                    break;
                case "minimize_to_tray":
                    if (!_focusTimerService.IsForcedFullscreenLocked)
                    {
                        App.CurrentApp.MinimizeToTray();
                    }
                    break;
                case "set_mode":
                    if (!_focusTimerService.IsForcedFullscreenLocked &&
                        Enum.TryParse<TimerMode>(cmd.Mode, ignoreCase: true, out var targetMode))
                    {
                        _focusTimerService.SetTimerMode(targetMode);
                    }
                    break;
                case "select_preset":
                    if (!_focusTimerService.IsForcedFullscreenLocked && cmd.PresetId.HasValue)
                    {
                        _focusTimerService.SelectPreset(cmd.PresetId.Value);
                    }
                    break;
                case "next_segment":
                    _focusTimerService.NextSegment(skippedEarly: true);
                    break;
                case "prev_segment":
                    _focusTimerService.PreviousSegment();
                    break;
            }
        });
    }

    private async Task HandleRemoteVerifyAndActAsync(string? fromDeviceId, string senderName, RemoteVerifyRequestPayload req)
    {
        var action = (req.Action ?? string.Empty).Trim().ToLowerInvariant();
        var method = (req.AuthMethod ?? string.Empty).Trim().ToLowerInvariant();
        bool allowed = false;
        string message;

        if (method == "pin")
        {
            if (IsPinRateLimited())
            {
                await SendVerifyResultAsync(fromDeviceId, req.RequestId, action, false, "密码尝试过于频繁，请 1 分钟后再试。");
                return;
            }

            if (_securityAuthService.VerifyPin(req.Pin ?? string.Empty))
            {
                allowed = true;
                message = "PIN 验证通过";
            }
            else
            {
                RecordPinFailure();
                allowed = false;
                message = "电脑端 6 位 PIN 密码不正确";
            }
        }
        else if (method == "biometric")
        {
            if (action == "unlock_fullscreen" && !_dataService.Store.SyncSettings.AllowMobileBiometricRemoteUnlock)
            {
                allowed = false;
                message = "电脑端已禁止手机生物识别远程解锁，请使用 6 位 PIN。";
            }
            else
            {
                allowed = true;
                message = "手机生物识别授权通过";
            }
        }
        else
        {
            message = "不支持的验证方式";
        }

        if (!allowed)
        {
            await SendVerifyResultAsync(fromDeviceId, req.RequestId, action, false, message);
            return;
        }

        await RunOnUiAsync(() =>
        {
            if (action == "unlock_fullscreen")
            {
                _focusTimerService.UnlockForcedFullscreen();
                RemoteNotification?.Invoke(this, ("已远程解锁", $"通过 {senderName} 验证解锁专注锁屏", false));
            }
            else if (action == "start_forced_fullscreen")
            {
                bool targetCustomPlan = string.Equals(req.Mode, "CustomPlan", StringComparison.OrdinalIgnoreCase);
                App.CurrentApp.RestoreFromTray();

                if (targetCustomPlan)
                {
                    bool switchingPreset = req.PresetId.HasValue && req.PresetId != _focusTimerService.ActivePresetId;
                    if (_focusTimerService.Mode != TimerMode.CustomPlan)
                    {
                        _focusTimerService.SetTimerMode(TimerMode.CustomPlan);
                    }
                    if (switchingPreset && req.PresetId.HasValue)
                    {
                        _focusTimerService.SelectPreset(req.PresetId.Value);
                    }
                    _focusTimerService.Start(enableForcedFullscreenOverride: true);
                    RemoteNotification?.Invoke(this, ("已远程开启方案强制专注", $"由 {senderName} 验证启动全屏锁屏", false));
                }
                else
                {
                    if (_focusTimerService.Mode != TimerMode.Pomodoro)
                    {
                        _focusTimerService.SetTimerMode(TimerMode.Pomodoro);
                    }

                    bool alreadyFocusingWork = _focusTimerService.Phase == PomodoroPhase.Work &&
                        (_focusTimerService.IsRunning ||
                         (_focusTimerService.Remaining > TimeSpan.Zero && _focusTimerService.Remaining < _focusTimerService.TotalDuration));

                    if (alreadyFocusingWork)
                    {
                        if (req.TaskId.HasValue && req.TaskId != _focusTimerService.CurrentFocusTaskId)
                        {
                            _focusTimerService.SetFocusTask(req.TaskId);
                        }
                        _focusTimerService.Start(enableForcedFullscreenOverride: true);
                        RemoteNotification?.Invoke(this, ("已切换全屏强制专注", $"由 {senderName} 切换并保留当前剩余时间", false));
                    }
                    else
                    {
                        if (_focusTimerService.Phase != PomodoroPhase.Work)
                        {
                            _focusTimerService.SetPhase(PomodoroPhase.Work);
                        }
                        if (req.TaskId.HasValue)
                        {
                            _focusTimerService.SetFocusTask(req.TaskId);
                        }
                        if (req.Minutes.HasValue &&
                            req.Minutes.Value != (int)Math.Round(_focusTimerService.TotalDuration.TotalMinutes))
                        {
                            _focusTimerService.SetCustomMinutesForCurrentPhase(req.Minutes.Value);
                        }
                        _focusTimerService.Start(enableForcedFullscreenOverride: true);
                        RemoteNotification?.Invoke(this, ("已远程开启专注", $"由 {senderName} 验证启动强制全屏专注", false));
                    }
                }
            }
        });

        await SendVerifyResultAsync(fromDeviceId, req.RequestId, action, true, message);
        await BroadcastCurrentTimerStateAsync();
    }

    private async Task SendVerifyResultAsync(string? targetDeviceId, string requestId, string action, bool success, string message)
    {
        bool locked = await RunOnUiAsync(() => _focusTimerService.IsForcedFullscreenLocked);
        await SendRelayMessageAsync("remote_verify_result", new RemoteVerifyResultPayload
        {
            RequestId = requestId,
            Action = action,
            Success = success,
            Message = message,
            IsWindowsForcedFullscreenLocked = locked
        }, targetDeviceId);
    }

    public async Task BroadcastCurrentTimerStateAsync()
    {
        if (_webSocket?.State != WebSocketState.Open || !IsConfigured) return;

        var payload = await RunOnUiAsync(() =>
        {
            _focusTimerService.CheckDateRollover(notifySync: false);
            int minSec = _focusTimerService.Mode == TimerMode.CustomPlan ? 5 : 60;
            return new TimerStatePayload
            {
                Phase = _focusTimerService.Phase.ToString(),
                TotalSeconds = Math.Max(minSec, (int)Math.Round(_focusTimerService.TotalDuration.TotalSeconds)),
                RemainingSeconds = Math.Max(0, (int)Math.Round(_focusTimerService.Remaining.TotalSeconds)),
                IsRunning = _focusTimerService.IsRunning,
                PhaseEndAtUtc = _focusTimerService.IsRunning ? _focusTimerService.PhaseEndAtUtc : null,
                CurrentFocusTaskId = _focusTimerService.CurrentFocusTaskId,
                CompletedPomodorosToday = _focusTimerService.CompletedPomodorosToday,
                CompletedPomodorosDate = _focusTimerService.TodayKey,
                IsWindowsForcedFullscreenLocked = _focusTimerService.IsForcedFullscreenLocked,
                IsWindowsMiniTimerVisible = App.CurrentApp.IsMiniTimerVisible,
                StateSeq = Interlocked.Increment(ref _stateSeq),
                TimerMode = _focusTimerService.Mode.ToString(),
                ActivePresetId = _focusTimerService.ActivePresetId,
                ActivePresetSnapshot = _focusTimerService.Mode == TimerMode.CustomPlan ? _focusTimerService.ActivePreset : null,
                CurrentSegmentIndex = _focusTimerService.CurrentSegmentIndex,
                TotalPlanRemainingSeconds = Math.Max(0, (int)Math.Round(_focusTimerService.TotalPlanRemaining.TotalSeconds))
            };
        });

        await SendRelayMessageAsync("timer_state", payload, targetDeviceId: null);
    }

    private async Task SendRelayMessageAsync<T>(string type, T payload, string? targetDeviceId)
    {
        var ws = _webSocket;
        if (ws?.State != WebSocketState.Open || !IsConfigured) return;

        try
        {
            var s = _dataService.Store.SyncSettings;
            var payloadJson = JsonSerializer.SerializeToUtf8Bytes(payload, JsonOptions);
            using var doc = JsonDocument.Parse(payloadJson);

            var inner = new WsInnerMessage
            {
                MsgId = Guid.NewGuid().ToString("N"),
                SentAtUtc = DateTimeOffset.UtcNow,
                SenderDeviceId = s.DeviceId,
                SenderDeviceName = s.DeviceName,
                SenderPlatform = "windows",
                Type = type,
                Payload = doc.RootElement.Clone()
            };

            var env = SyncCryptoService.EncryptJson(inner, s.MasterKeyBase64, $"{s.RoomId}:ws");
            var frame = JsonSerializer.Serialize(new
            {
                type = "relay",
                targetDeviceId,
                envelope = env
            }, JsonOptions);

            var bytes = Encoding.UTF8.GetBytes(frame);
            await _wsSendGate.WaitAsync();
            try
            {
                if (ws.State == WebSocketState.Open)
                {
                    await ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, CancellationToken.None);
                }
            }
            finally
            {
                _wsSendGate.Release();
            }
        }
        catch
        {
        }
    }

    private bool ValidateFreshMessage(WsInnerMessage msg)
    {
        var now = DateTimeOffset.UtcNow;
        if (Math.Abs((now - msg.SentAtUtc).TotalSeconds) > 120) return false;
        if (string.IsNullOrWhiteSpace(msg.MsgId)) return false;

        lock (_securityLock)
        {
            var expired = _seenMsgIds.Where(kv => (now - kv.Value).TotalMinutes > 5).Select(kv => kv.Key).ToList();
            foreach (var k in expired) _seenMsgIds.Remove(k);
            if (_seenMsgIds.ContainsKey(msg.MsgId)) return false;
            _seenMsgIds[msg.MsgId] = now;
            return true;
        }
    }

    private bool IsPinRateLimited()
    {
        var now = DateTimeOffset.UtcNow;
        lock (_securityLock)
        {
            while (_failedPinAttempts.Count > 0 && (now - _failedPinAttempts.Peek()).TotalSeconds > 60)
            {
                _failedPinAttempts.Dequeue();
            }
            return _failedPinAttempts.Count >= 5;
        }
    }

    private void RecordPinFailure()
    {
        lock (_securityLock)
        {
            _failedPinAttempts.Enqueue(DateTimeOffset.UtcNow);
        }
    }

    private static string NormalizeServerUrl(string? url)
    {
        var u = (url ?? "https://nanoneuro.cc.cd/workcenter/sync").Trim().TrimEnd('/');
        return string.IsNullOrEmpty(u) ? "https://nanoneuro.cc.cd/workcenter/sync" : u;
    }

    private static string BuildWsUrl(SyncSettings s)
    {
        var httpBase = NormalizeServerUrl(s.ServerUrl);
        var wsBase = httpBase.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            ? "wss://" + httpBase["https://".Length..]
            : httpBase.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                ? "ws://" + httpBase["http://".Length..]
                : httpBase;
        var name = Uri.EscapeDataString(string.IsNullOrWhiteSpace(s.DeviceName) ? Environment.MachineName : s.DeviceName);
        var tok = Uri.EscapeDataString(s.AuthToken);
        var did = Uri.EscapeDataString(s.DeviceId);
        return $"{wsBase}/ws/{s.RoomId}?token={tok}&deviceId={did}&deviceName={name}&platform=windows";
    }

    private Task RunOnUiAsync(Action action)
    {
        if (_uiDispatcher.HasThreadAccess)
        {
            action();
            return Task.CompletedTask;
        }
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_uiDispatcher.TryEnqueue(() =>
        {
            try { action(); tcs.TrySetResult(); }
            catch (Exception ex) { tcs.TrySetException(ex); }
        }))
        {
            tcs.TrySetCanceled();
        }
        return tcs.Task;
    }

    private Task<T> RunOnUiAsync<T>(Func<T> func)
    {
        if (_uiDispatcher.HasThreadAccess)
        {
            return Task.FromResult(func());
        }
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_uiDispatcher.TryEnqueue(() =>
        {
            try { tcs.TrySetResult(func()); }
            catch (Exception ex) { tcs.TrySetException(ex); }
        }))
        {
            tcs.TrySetCanceled();
        }
        return tcs.Task;
    }

    private void SetStatus(SyncConnectionState state, string message)
    {
        ConnectionState = state;
        StatusMessage = message;
        RaiseStatusChanged();
    }

    private void RaiseStatusChanged()
    {
        _uiDispatcher.TryEnqueue(() => StatusChanged?.Invoke(this, EventArgs.Empty));
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _dataService.DataChangedByLocalMutation -= OnLocalDataMutated;
        _focusTimerService.ControlStateChanged -= OnFocusControlStateChanged;
        _focusTimerService.ForcedFullscreenLockChanged -= OnForcedFullscreenChanged;
        Stop();
        _httpClient.Dispose();
        _syncGate.Dispose();
        _wsSendGate.Dispose();
    }
}
