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
    private readonly byte[] _defaultDingWavBytes;
    private GCHandle _defaultDingHandle;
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
        _defaultDingWavBytes = BuildDefaultDingWavBytes();
        _defaultDingHandle = GCHandle.Alloc(_defaultDingWavBytes, GCHandleType.Pinned);

        var customPath = ResolvedCustomSoundPath;
        if (customPath is not null && !IsWavPath(customPath))
        {
            _ = Task.Run(() => PrewarmCustomNonWav(customPath));
        }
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

    public void PlayTaskCompleted(bool forceEvenIfDisabled = false)
    {
        if (_disposed) return;
        if (!forceEvenIfDisabled && !_dataService.Store.CompletionSoundEnabled) return;

        var customPath = ResolvedCustomSoundPath;
        if (customPath is null || IsWavPath(customPath))
        {
            ThreadPool.QueueUserWorkItem(_ => PlayWavOnWorker(customPath));
            return;
        }

        ThreadPool.QueueUserWorkItem(_ => PlayCustomMediaOnWorker(customPath));
    }

    public Task PlayTaskCompletedAsync(CancellationToken cancellationToken = default)
    {
        if (_disposed) return Task.CompletedTask;
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled(cancellationToken);
        }

        PlayTaskCompleted();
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

    private void PlayWavOnWorker(string? customWavPath)
    {
        if (_disposed) return;

        lock (_playbackLock)
        {
            if (_disposed) return;

            try
            {
                if (_player is not null)
                {
                    _player.Pause();
                }

                if (customWavPath is not null && TryGetPinnedCustomWavPtr(customWavPath, out var customPtr))
                {
                    PlaySoundW(customPtr, IntPtr.Zero, SND_ASYNC | SND_NODEFAULT | SND_MEMORY);
                    return;
                }

                if (customWavPath is not null)
                {
                    // Custom WAV exceeded size limit or failed to load into memory: fall back to MediaPlayer.
                    PlayCustomMediaLocked(customWavPath);
                    return;
                }

                if (_defaultDingHandle.IsAllocated)
                {
                    PlaySoundW(_defaultDingHandle.AddrOfPinnedObject(), IntPtr.Zero, SND_ASYNC | SND_NODEFAULT | SND_MEMORY);
                }
            }
            catch
            {
                // Ignore audio playback errors (e.g., missing audio device).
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
                // Ignore audio playback errors (e.g., missing audio device or unsupported codec).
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

    private static byte[] BuildDefaultDingWavBytes()
    {
        const int sampleRate = 44100;
        const double durationSec = 0.58;
        int sampleCount = (int)(sampleRate * durationSec);
        var floatSamples = new double[sampleCount];

        const double attackSec = 0.004;
        const double secondNoteStart = 0.055;
        double maxAbs = 0;

        for (int i = 0; i < sampleCount; i++)
        {
            double t = (double)i / sampleRate;

            // Note 1: warm crystal chime (C6 + E6 + soft C7 shimmer)
            double env1 = (t < attackSec ? t / attackSec : 1.0) * Math.Exp(-t * 6.5);
            double wave1 =
                0.55 * Math.Sin(2.0 * Math.PI * 1046.50 * t) +
                0.28 * Math.Sin(2.0 * Math.PI * 1318.51 * t) +
                0.15 * Math.Sin(2.0 * Math.PI * 2093.00 * t);
            double sample = env1 * wave1;

            // Note 2: bright fifth (G6 + soft G7) entering smoothly
            if (t >= secondNoteStart)
            {
                double dt = t - secondNoteStart;
                double env2 = (dt < attackSec ? dt / attackSec : 1.0) * Math.Exp(-dt * 6.0);
                double wave2 =
                    0.65 * Math.Sin(2.0 * Math.PI * 1567.98 * dt) +
                    0.18 * Math.Sin(2.0 * Math.PI * 3135.96 * dt);
                sample += env2 * wave2;
            }

            floatSamples[i] = sample;
            double abs = Math.Abs(sample);
            if (abs > maxAbs) maxAbs = abs;
        }

        // 0.64 ~= 0.75 * 0.85 to preserve perceived volume without MediaPlayer overhead
        double scale = maxAbs > 0 ? (0.64 * short.MaxValue) / maxAbs : 0;

        using var ms = new MemoryStream(44 + sampleCount * 2);
        using var bw = new BinaryWriter(ms);

        // RIFF WAVE header (16-bit mono PCM)
        bw.Write("RIFF"u8);
        bw.Write(36 + sampleCount * 2);
        bw.Write("WAVE"u8);
        bw.Write("fmt "u8);
        bw.Write(16);
        bw.Write((short)1); // PCM
        bw.Write((short)1); // Mono
        bw.Write(sampleRate);
        bw.Write(sampleRate * 2);
        bw.Write((short)2);
        bw.Write((short)16);
        bw.Write("data"u8);
        bw.Write(sampleCount * 2);

        for (int i = 0; i < sampleCount; i++)
        {
            short pcm = (short)Math.Clamp(Math.Round(floatSamples[i] * scale), short.MinValue, short.MaxValue);
            bw.Write(pcm);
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

            if (_defaultDingHandle.IsAllocated)
            {
                _defaultDingHandle.Free();
            }
        }
    }

    [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PlaySoundW(IntPtr pszSound, IntPtr hmod, uint fdwSound);
}
