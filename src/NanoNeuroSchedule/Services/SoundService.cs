using System.Runtime.InteropServices;
using Windows.Media.Core;
using Windows.Media.Playback;

namespace NanoNeuroSchedule.Services;

public sealed class SoundService : IDisposable
{
    private const uint SND_SYNC = 0x0000;
    private const uint SND_ASYNC = 0x0001;
    private const uint SND_NODEFAULT = 0x0002;
    private const uint SND_MEMORY = 0x0004;
    private const long MaxCachedWavBytes = 10L * 1024 * 1024;

    private readonly DataService _dataService;
    private readonly byte[] _completeWavBytes;
    private readonly byte[]? _phaseWavBytes;
    private readonly byte[]? _errorWavBytes;
    private GCHandle _completeHandle;
    private GCHandle _phaseHandle;
    private GCHandle _errorHandle;
    private readonly object _playbackLock = new();

    private string? _cachedWavPath;
    private DateTime _cachedWavWriteTimeUtc;
    private byte[]? _cachedWavBytes;
    private GCHandle _cachedWavHandle;

    private MediaPlayer? _player;
    private MediaSource? _cachedMediaSource;
    private string? _cachedSourcePath;
    private bool _disposed;

    public string MusicDirectory => Path.Combine(AppContext.BaseDirectory, "music");

    public SoundService(DataService dataService)
    {
        _dataService = dataService;

        _completeWavBytes = LoadBundledWav("complete.wav") ?? BuildFallbackDingWavBytes();
        _completeHandle = GCHandle.Alloc(_completeWavBytes, GCHandleType.Pinned);

        _phaseWavBytes = LoadBundledWav("phase.wav");
        if (_phaseWavBytes is not null)
        {
            _phaseHandle = GCHandle.Alloc(_phaseWavBytes, GCHandleType.Pinned);
        }

        _errorWavBytes = LoadBundledWav("error.wav");
        if (_errorWavBytes is not null)
        {
            _errorHandle = GCHandle.Alloc(_errorWavBytes, GCHandleType.Pinned);
        }

        var customPath = ResolvedCustomSoundPath;
        if (customPath is not null && !IsWavPath(customPath))
        {
            _ = Task.Run(() => PrewarmCustomNonWav(customPath));
        }
    }

    private static byte[]? LoadBundledWav(string fileName)
    {
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, "Assets", "Sounds", fileName);
            if (File.Exists(path))
            {
                return File.ReadAllBytes(path);
            }
        }
        catch
        {
        }
        return null;
    }

    public string? ResolvedCustomSoundPath
    {
        get
        {
            var configured = _dataService.Store.CompletionSoundFile;
            if (string.IsNullOrWhiteSpace(configured)) return null;

            var candidate = Path.IsPathRooted(configured)
                ? configured
                : Path.Combine(AppContext.BaseDirectory, configured);
            if (File.Exists(candidate)) return candidate;

            var inMusic = Path.Combine(MusicDirectory, Path.GetFileName(configured));
            return File.Exists(inMusic) ? inMusic : null;
        }
    }

    private static bool IsWavPath(string path) =>
        string.Equals(Path.GetExtension(path), ".wav", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Plays complete.wav (or user's custom completion sound if configured).
    /// </summary>
    public void PlayComplete(bool forceEvenIfDisabled = false)
    {
        if (_disposed) return;
        if (!forceEvenIfDisabled && !_dataService.Store.CompletionSoundEnabled) return;

        var customPath = ResolvedCustomSoundPath;
        if (customPath is null || IsWavPath(customPath))
        {
            ThreadPool.QueueUserWorkItem(_ => PlayCompleteWavOnWorker(customPath));
            return;
        }

        ThreadPool.QueueUserWorkItem(_ => PlayCustomMediaOnWorker(customPath));
    }

    /// <summary>
    /// Plays phase.wav (phase/segment transition, warning, plan completion, overtime, milestone).
    /// Never overridden by custom completion sound.
    /// </summary>
    public void PlayPhase(bool forceEvenIfDisabled = false)
    {
        if (_disposed) return;
        if (!forceEvenIfDisabled && !_dataService.Store.CompletionSoundEnabled) return;

        ThreadPool.QueueUserWorkItem(_ => PlayPinnedHandleOnWorker(_phaseHandle.IsAllocated ? _phaseHandle : _completeHandle));
    }

    /// <summary>
    /// Plays error.wav (lock screen wrong PIN, remote control error).
    /// Never overridden by custom completion sound.
    /// </summary>
    public void PlayError(bool forceEvenIfDisabled = false)
    {
        if (_disposed) return;
        if (!forceEvenIfDisabled && !_dataService.Store.CompletionSoundEnabled) return;

        if (!_errorHandle.IsAllocated) return;
        ThreadPool.QueueUserWorkItem(_ => PlayPinnedHandleOnWorker(_errorHandle));
    }

    public void PlayTaskCompleted(bool forceEvenIfDisabled = false) => PlayComplete(forceEvenIfDisabled);

    public Task PlayTaskCompletedAsync(CancellationToken cancellationToken = default)
    {
        if (_disposed) return Task.CompletedTask;
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled(cancellationToken);
        }

        PlayComplete();
        return Task.CompletedTask;
    }

    public void StopPlayback()
    {
        lock (_playbackLock)
        {
            try
            {
                PlaySoundW(IntPtr.Zero, IntPtr.Zero, SND_SYNC);
            }
            catch
            {
            }

            if (_player is not null)
            {
                try
                {
                    _player.Pause();
                }
                catch
                {
                }
            }
        }
    }

    private void PlayPinnedHandleOnWorker(GCHandle handle)
    {
        if (_disposed || !handle.IsAllocated) return;

        lock (_playbackLock)
        {
            if (_disposed || !handle.IsAllocated) return;

            try
            {
                _player?.Pause();
                PlaySoundW(handle.AddrOfPinnedObject(), IntPtr.Zero, SND_ASYNC | SND_NODEFAULT | SND_MEMORY);
            }
            catch
            {
            }
        }
    }

    private void PlayCompleteWavOnWorker(string? customWavPath)
    {
        if (_disposed) return;

        lock (_playbackLock)
        {
            if (_disposed) return;

            try
            {
                _player?.Pause();

                if (customWavPath is not null && TryGetPinnedCustomWavPtr(customWavPath, out var customPtr))
                {
                    PlaySoundW(customPtr, IntPtr.Zero, SND_ASYNC | SND_NODEFAULT | SND_MEMORY);
                    return;
                }

                if (customWavPath is not null)
                {
                    PlayCustomMediaLocked(customWavPath);
                    return;
                }

                if (_completeHandle.IsAllocated)
                {
                    PlaySoundW(_completeHandle.AddrOfPinnedObject(), IntPtr.Zero, SND_ASYNC | SND_NODEFAULT | SND_MEMORY);
                }
            }
            catch
            {
            }
        }
    }

    private bool TryGetPinnedCustomWavPtr(string path, out IntPtr ptr)
    {
        ptr = IntPtr.Zero;
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length <= 0 || info.Length > MaxCachedWavBytes)
            {
                return false;
            }

            var writeTime = info.LastWriteTimeUtc;
            if (!string.Equals(_cachedWavPath, path, StringComparison.OrdinalIgnoreCase) ||
                _cachedWavWriteTimeUtc != writeTime ||
                !_cachedWavHandle.IsAllocated)
            {
                ReleaseCachedWavLocked();
                var bytes = File.ReadAllBytes(path);
                _cachedWavBytes = bytes;
                _cachedWavHandle = GCHandle.Alloc(bytes, GCHandleType.Pinned);
                _cachedWavPath = path;
                _cachedWavWriteTimeUtc = writeTime;
            }

            ptr = _cachedWavHandle.AddrOfPinnedObject();
            return true;
        }
        catch
        {
            ReleaseCachedWavLocked();
            return false;
        }
    }

    private void PrewarmCustomNonWav(string customPath)
    {
        if (_disposed) return;
        lock (_playbackLock)
        {
            if (_disposed) return;
            try
            {
                EnsureCustomMediaPreparedLocked(customPath);
            }
            catch
            {
            }
        }
    }

    private void PlayCustomMediaOnWorker(string customPath)
    {
        if (_disposed) return;

        lock (_playbackLock)
        {
            if (_disposed) return;
            try
            {
                PlaySoundW(IntPtr.Zero, IntPtr.Zero, SND_SYNC);
                PlayCustomMediaLocked(customPath);
            }
            catch
            {
            }
        }
    }

    private void PlayCustomMediaLocked(string customPath)
    {
        var player = EnsureCustomMediaPreparedLocked(customPath);
        player.Pause();
        try
        {
            player.PlaybackSession.Position = TimeSpan.Zero;
        }
        catch
        {
        }
        player.Play();
    }

    private MediaPlayer EnsureCustomMediaPreparedLocked(string customPath)
    {
        var player = EnsurePlayerLocked();
        if (!string.Equals(_cachedSourcePath, customPath, StringComparison.OrdinalIgnoreCase) || _cachedMediaSource is null)
        {
            player.Source = null;
            _cachedMediaSource?.Dispose();
            _cachedMediaSource = MediaSource.CreateFromUri(new Uri(customPath));
            _cachedSourcePath = customPath;
            player.Source = _cachedMediaSource;
        }
        return player;
    }

    private MediaPlayer EnsurePlayerLocked()
    {
        if (_player is not null) return _player;
        _player = new MediaPlayer
        {
            AudioCategory = MediaPlayerAudioCategory.SoundEffects,
            AutoPlay = false,
            Volume = 0.85
        };
        return _player;
    }

    private void DisposeMediaPlayerLocked()
    {
        if (_player is not null)
        {
            try
            {
                _player.Pause();
                _player.Source = null;
                _player.Dispose();
            }
            catch
            {
            }
            _player = null;
        }

        if (_cachedMediaSource is not null)
        {
            try
            {
                _cachedMediaSource.Dispose();
            }
            catch
            {
            }
            _cachedMediaSource = null;
        }
        _cachedSourcePath = null;
    }

    private void ReleaseCachedWavLocked()
    {
        if (_cachedWavHandle.IsAllocated)
        {
            _cachedWavHandle.Free();
        }
        _cachedWavBytes = null;
        _cachedWavPath = null;
        _cachedWavWriteTimeUtc = default;
    }

    public string ImportCustomSound(string sourceFilePath)
    {
        if (string.IsNullOrWhiteSpace(sourceFilePath) || !File.Exists(sourceFilePath))
        {
            throw new FileNotFoundException("找不到所选音频文件。", sourceFilePath);
        }

        lock (_playbackLock)
        {
            try
            {
                PlaySoundW(IntPtr.Zero, IntPtr.Zero, SND_SYNC);
            }
            catch
            {
            }
            ReleaseCachedWavLocked();
            DisposeMediaPlayerLocked();
        }

        Directory.CreateDirectory(MusicDirectory);
        var fileName = Path.GetFileName(sourceFilePath);
        var destPath = Path.Combine(MusicDirectory, fileName);

        if (!string.Equals(Path.GetFullPath(sourceFilePath), Path.GetFullPath(destPath), StringComparison.OrdinalIgnoreCase))
        {
            File.Copy(sourceFilePath, destPath, overwrite: true);
        }

        var relativePath = Path.Combine("music", fileName);
        _dataService.SetCompletionSound(enabled: true, soundFile: relativePath);

        if (!IsWavPath(destPath))
        {
            _ = Task.Run(() => PrewarmCustomNonWav(destPath));
        }

        return relativePath;
    }

    public void ResetToDefaultSound()
    {
        lock (_playbackLock)
        {
            try
            {
                PlaySoundW(IntPtr.Zero, IntPtr.Zero, SND_SYNC);
            }
            catch
            {
            }
            ReleaseCachedWavLocked();
            DisposeMediaPlayerLocked();
        }

        _dataService.SetCompletionSound(_dataService.Store.CompletionSoundEnabled, string.Empty);
    }

    private static byte[] BuildFallbackDingWavBytes()
    {
        const int sampleRate = 48000;
        const double durationSec = 0.45;
        int sampleCount = (int)(sampleRate * durationSec);
        using var ms = new MemoryStream(44 + sampleCount * 2);
        using var bw = new BinaryWriter(ms);

        bw.Write("RIFF"u8);
        bw.Write(36 + sampleCount * 2);
        bw.Write("WAVE"u8);
        bw.Write("fmt "u8);
        bw.Write(16);
        bw.Write((short)1);
        bw.Write((short)1);
        bw.Write(sampleRate);
        bw.Write(sampleRate * 2);
        bw.Write((short)2);
        bw.Write((short)16);
        bw.Write("data"u8);
        bw.Write(sampleCount * 2);

        for (int i = 0; i < sampleCount; i++)
        {
            double t = (double)i / sampleRate;
            double env = Math.Min(1.0, t / 0.004) * Math.Exp(-t * 7.5);
            double sample = env * (0.6 * Math.Sin(2 * Math.PI * 1046.5 * t) + 0.3 * Math.Sin(2 * Math.PI * 1567.98 * t));
            bw.Write((short)Math.Clamp(Math.Round(sample * 0.55 * short.MaxValue), short.MinValue, short.MaxValue));
        }
        bw.Flush();
        return ms.ToArray();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        lock (_playbackLock)
        {
            try
            {
                PlaySoundW(IntPtr.Zero, IntPtr.Zero, SND_SYNC);
            }
            catch
            {
            }

            ReleaseCachedWavLocked();
            DisposeMediaPlayerLocked();

            if (_completeHandle.IsAllocated) _completeHandle.Free();
            if (_phaseHandle.IsAllocated) _phaseHandle.Free();
            if (_errorHandle.IsAllocated) _errorHandle.Free();
        }
    }

    [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PlaySoundW(IntPtr pszSound, IntPtr hmod, uint fdwSound);
}
