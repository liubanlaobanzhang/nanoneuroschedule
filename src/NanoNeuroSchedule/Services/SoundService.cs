using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage.Streams;

namespace NanoNeuroSchedule.Services;

public sealed class SoundService : IDisposable
{
    private readonly DataService _dataService;
    private readonly byte[] _defaultDingWavBytes;
    private readonly object _playbackLock = new();
    private MediaPlayer? _player;
    private TaskCompletionSource<bool>? _activePlaybackTcs;
    private bool _disposed;

    public string MusicDirectory => Path.Combine(AppContext.BaseDirectory, "music");

    public SoundService(DataService dataService)
    {
        _dataService = dataService;
        _defaultDingWavBytes = BuildDefaultDingWavBytes();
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

    public void PlayTaskCompleted(bool forceEvenIfDisabled = false)
    {
        if (_disposed) return;
        if (!forceEvenIfDisabled && !_dataService.Store.CompletionSoundEnabled) return;

        CompleteActivePlayback();
        try
        {
            StartPlayback(out _);
        }
        catch
        {
            // Ignore audio playback errors (e.g., missing audio device or unsupported codec).
        }
    }

    public async Task PlayTaskCompletedAsync(CancellationToken cancellationToken = default)
    {
        if (_disposed) return;
        if (!_dataService.Store.CompletionSoundEnabled)
        {
            await Task.Delay(260, cancellationToken);
            return;
        }

        TaskCompletionSource<bool> tcs;
        bool isCustom;
        lock (_playbackLock)
        {
            CompleteActivePlaybackLocked();
            tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            _activePlaybackTcs = tcs;
        }

        try
        {
            isCustom = StartPlayback(out _);
        }
        catch
        {
            CompleteActivePlayback();
            return;
        }

        using var reg = cancellationToken.Register(() =>
        {
            try
            {
                _player?.Pause();
            }
            catch
            {
            }
            tcs.TrySetCanceled(cancellationToken);
        });

        var timeoutMs = isCustom ? 15000 : 3000;
        var finished = await Task.WhenAny(tcs.Task, Task.Delay(timeoutMs, cancellationToken));
        if (finished == tcs.Task && tcs.Task.IsCanceled)
        {
            throw new OperationCanceledException(cancellationToken);
        }
        cancellationToken.ThrowIfCancellationRequested();
    }

    private bool StartPlayback(out bool isCustomSound)
    {
        var player = EnsurePlayer();
        player.Pause();

        var customPath = ResolvedCustomSoundPath;
        isCustomSound = customPath is not null;
        if (customPath is not null)
        {
            player.Source = MediaSource.CreateFromUri(new Uri(customPath));
        }
        else
        {
            var stream = new InMemoryRandomAccessStream();
            stream.WriteAsync(_defaultDingWavBytes.AsBuffer()).AsTask().GetAwaiter().GetResult();
            stream.Seek(0);
            player.Source = MediaSource.CreateFromStream(stream, "audio/wav");
        }

        player.Play();
        return isCustomSound;
    }

    private void CompleteActivePlayback()
    {
        lock (_playbackLock)
        {
            CompleteActivePlaybackLocked();
        }
    }

    private void CompleteActivePlaybackLocked()
    {
        if (_activePlaybackTcs is not null)
        {
            _activePlaybackTcs.TrySetResult(true);
            _activePlaybackTcs = null;
        }
    }

    private void OnPlaybackEnded(MediaPlayer sender, object args) => CompleteActivePlayback();

    private void OnPlaybackFailed(MediaPlayer sender, MediaPlayerFailedEventArgs args) => CompleteActivePlayback();

    public string ImportCustomSound(string sourceFilePath)
    {
        if (string.IsNullOrWhiteSpace(sourceFilePath) || !File.Exists(sourceFilePath))
        {
            throw new FileNotFoundException("找不到所选音频文件。", sourceFilePath);
        }

        if (_player is not null)
        {
            _player.Pause();
            _player.Source = null;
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
        return relativePath;
    }

    public void ResetToDefaultSound()
    {
        if (_player is not null)
        {
            _player.Pause();
            _player.Source = null;
        }

        _dataService.SetCompletionSound(_dataService.Store.CompletionSoundEnabled, string.Empty);
    }

    private MediaPlayer EnsurePlayer()
    {
        if (_player is not null) return _player;
        _player = new MediaPlayer
        {
            AudioCategory = MediaPlayerAudioCategory.SoundEffects,
            AutoPlay = false,
            Volume = 0.85
        };
        _player.MediaEnded += OnPlaybackEnded;
        _player.MediaFailed += OnPlaybackFailed;
        return _player;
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

        double scale = maxAbs > 0 ? (0.75 * short.MaxValue) / maxAbs : 0;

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
        CompleteActivePlayback();
        if (_player is not null)
        {
            _player.MediaEnded -= OnPlaybackEnded;
            _player.MediaFailed -= OnPlaybackFailed;
            _player.Dispose();
            _player = null;
        }
    }
}
