namespace CazadorYTM.Gui.Services;

using System;
using System.IO;
using System.Windows.Media;
using System.Windows.Threading;
using CazadorYTM.Core;

public enum PlaybackRepeatMode
{
    Off = 0,
    All = 1,
    One = 2
}

public interface IAudioPlayerService
{
    event Action? StateChanged;
    event Action<TimeSpan, TimeSpan>? PositionChanged;

    bool IsPlaying { get; }
    bool IsPaused { get; }
    string? CurrentFilePath { get; }
    double Volume { get; set; }
    TimeSpan Position { get; set; }
    TimeSpan Duration { get; }
    double SpeedRatio { get; set; }

    IReadOnlyList<string> Queue { get; }
    int CurrentQueueIndex { get; }
    bool HasNext { get; }
    bool HasPrevious { get; }
    bool IsShuffle { get; set; }
    PlaybackRepeatMode RepeatMode { get; set; }

    void Play(string filePath);
    void SetQueue(IEnumerable<string> tracks, int startIndex = 0);
    void UpdateQueueWithoutRestarting(IEnumerable<string> tracks, int currentIndex);
    void PlayNext();
    void PlayPrevious();
    void Pause();
    void Resume();
    void Stop();
    void Seek(TimeSpan position);
}

public class AudioPlayerService : IAudioPlayerService
{
    private static readonly Lazy<AudioPlayerService> _instance = new(() =>
    {
        var app = System.Windows.Application.Current;
        if (app?.Dispatcher != null && !app.Dispatcher.CheckAccess())
        {
            return app.Dispatcher.Invoke(() => new AudioPlayerService());
        }
        return new AudioPlayerService();
    });
    public static AudioPlayerService Instance => _instance.Value;

    private readonly MediaPlayer _mediaPlayer = new();
    private readonly DispatcherTimer _timer = new();
    private readonly List<string> _queue = new();
    private readonly List<int> _shuffleHistory = new();
    private readonly HashSet<int> _shufflePlayed = new();
    private readonly Random _random = new();

    private readonly AudioTranscodeCache _transcodeCache = new();
    private CancellationTokenSource? _playCts;

    private bool _isFallbackAttempt;
    private int _consecutiveFailures;

    public event Action? StateChanged;
    public event Action<TimeSpan, TimeSpan>? PositionChanged;

    public bool IsPlaying { get; private set; }
    public bool IsPaused { get; private set; }
    public string? CurrentFilePath { get; private set; }

    public IReadOnlyList<string> Queue => _queue.AsReadOnly();
    public int CurrentQueueIndex { get; private set; } = -1;

    public bool IsShuffle { get; set; } = false;
    public PlaybackRepeatMode RepeatMode { get; set; } = PlaybackRepeatMode.Off;

    private double _speedRatio = 1.0;
    public double SpeedRatio
    {
        get => _speedRatio;
        set
        {
            _speedRatio = Math.Clamp(value, 0.25, 4.0);
            try
            {
                _mediaPlayer.SpeedRatio = _speedRatio;
            }
            catch { }
            StateChanged?.Invoke();
        }
    }

    public bool HasNext => _queue.Count > 0 && (
        RepeatMode == PlaybackRepeatMode.All ||
        (IsShuffle ? _shufflePlayed.Count < _queue.Count : CurrentQueueIndex < _queue.Count - 1));
    public bool HasPrevious => _queue.Count > 0 && (
        Position.TotalSeconds > 3 ||
        (IsShuffle ? _shuffleHistory.Count > 0 : CurrentQueueIndex > 0) ||
        RepeatMode == PlaybackRepeatMode.All);

    public double Volume
    {
        get => _mediaPlayer.Volume;
        set
        {
            _mediaPlayer.Volume = Math.Clamp(value, 0.0, 1.0);
            StateChanged?.Invoke();
        }
    }

    public TimeSpan Position
    {
        get => _mediaPlayer.Position;
        set
        {
            _mediaPlayer.Position = value;
            PositionChanged?.Invoke(_mediaPlayer.Position, Duration);
        }
    }

    public TimeSpan Duration => _mediaPlayer.NaturalDuration.HasTimeSpan ? _mediaPlayer.NaturalDuration.TimeSpan : TimeSpan.Zero;

    public AudioPlayerService()
    {
        _timer.Interval = TimeSpan.FromMilliseconds(250);
        _timer.Tick += (s, e) =>
        {
            if (IsPlaying && !IsPaused)
            {
                PositionChanged?.Invoke(_mediaPlayer.Position, Duration);
            }
        };

        _mediaPlayer.MediaOpened += (s, e) =>
        {
            _consecutiveFailures = 0;
            try { _mediaPlayer.SpeedRatio = _speedRatio; } catch { }
            StateChanged?.Invoke();
            PositionChanged?.Invoke(TimeSpan.Zero, Duration);
        };

        _mediaPlayer.MediaEnded += (s, e) =>
        {
            OnTrackEnded();
        };

        _mediaPlayer.MediaFailed += async (s, e) =>
        {
            var failedPath = CurrentFilePath;
            var playCts = _playCts;
            if (failedPath == null || playCts == null || playCts.IsCancellationRequested)
            {
                return;
            }
            var ct = playCts.Token;
            try
            {
                if (failedPath != null && !Helpers.IsUrl(failedPath) && !_isFallbackAttempt && !ct.IsCancellationRequested)
                {
                    _isFallbackAttempt = true;
                    var transcoded = await _transcodeCache.TryTranscodeToTempWavAsync(failedPath, ct);
                    if (!ct.IsCancellationRequested && transcoded != null && CurrentFilePath == failedPath)
                    {
                        LogService.Instance.Info($"Reproduciendo mediante decodificador universal FFmpeg: {Path.GetFileName(failedPath)}");
                        _mediaPlayer.Open(new Uri(transcoded, UriKind.Absolute));
                        _mediaPlayer.Play();
                        return;
                    }
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                LogService.Instance.Error($"Error en fallback de audio: {ex.Message}");
            }

            if (!ct.IsCancellationRequested)
            {
                _isFallbackAttempt = false;
                _consecutiveFailures++;
                LogService.Instance.Error($"Error al reproducir audio: {e.ErrorException?.Message ?? "Formato o códec no soportado"}");
                if (HasNext && _consecutiveFailures < _queue.Count)
                {
                    PlayNext();
                }
                else
                {
                    _consecutiveFailures = 0;
                    Stop();
                }
            }
        };
    }

    private void OnTrackEnded()
    {
        if (RepeatMode == PlaybackRepeatMode.One)
        {
            Seek(TimeSpan.Zero);
            _mediaPlayer.Play();
            IsPlaying = true;
            IsPaused = false;
            _timer.Start();
            StateChanged?.Invoke();
            return;
        }

        if (HasNext)
        {
            PlayNext();
        }
        else
        {
            Stop();
        }
    }

    public void SetQueue(IEnumerable<string> tracks, int startIndex = 0)
    {
        var sourceList = tracks.ToList();
        var startTrack = (startIndex >= 0 && startIndex < sourceList.Count) ? sourceList[startIndex] : null;

        _queue.Clear();
        _shuffleHistory.Clear();
        _shufflePlayed.Clear();
        _queue.AddRange(sourceList.Where(t => File.Exists(t) || Helpers.IsUrl(t)));

        if (_queue.Count > 0)
        {
            var remapped = startTrack != null ? _queue.IndexOf(startTrack) : -1;
            var idx = remapped >= 0 ? remapped : Math.Clamp(startIndex, 0, _queue.Count - 1);
            _shufflePlayed.Add(idx);
            PlayTrackAtIndex(idx);
        }
        else
        {
            CurrentQueueIndex = -1;
            Stop();
        }
    }

    public void UpdateQueueWithoutRestarting(IEnumerable<string> tracks, int currentIndex)
    {
        var sourceList = tracks.ToList();
        var currentTrack = (currentIndex >= 0 && currentIndex < sourceList.Count) ? sourceList[currentIndex] : null;

        _queue.Clear();
        _shuffleHistory.Clear();
        _shufflePlayed.Clear();
        _queue.AddRange(sourceList.Where(t => Helpers.IsUrl(t) || (Path.IsPathRooted(t) && File.Exists(t))));

        if (_queue.Count > 0)
        {
            var remappedIndex = currentTrack != null ? _queue.IndexOf(currentTrack) : -1;
            CurrentQueueIndex = remappedIndex >= 0
                ? remappedIndex
                : Math.Clamp(currentIndex, 0, _queue.Count - 1);
            _shufflePlayed.Add(CurrentQueueIndex);
            StateChanged?.Invoke();
        }
        else
        {
            CurrentQueueIndex = -1;
        }
    }

    public void Play(string filePath)
    {
        var isRemote = Helpers.IsUrl(filePath);
        if (!isRemote && !File.Exists(filePath))
        {
            LogService.Instance.Error($"Archivo de audio no encontrado: {filePath}");
            return;
        }

        // Single track play adds/finds it in queue
        var existingIdx = _queue.IndexOf(filePath);
        if (existingIdx >= 0)
        {
            CurrentQueueIndex = existingIdx;
            _shufflePlayed.Add(existingIdx);
        }
        else
        {
            _queue.Clear();
            _shuffleHistory.Clear();
            _shufflePlayed.Clear();
            _queue.Add(filePath);
            CurrentQueueIndex = 0;
            _shufflePlayed.Add(0);
        }

        StartPlayback(filePath);
    }

    private void PlayTrackAtIndex(int index)
    {
        if (index >= 0 && index < _queue.Count)
        {
            CurrentQueueIndex = index;
            StartPlayback(_queue[index]);
        }
    }

    private void StartPlayback(string filePath)
    {
        _ = PlayInternalAsync(filePath);
    }

    private async Task PlayInternalAsync(string filePath)
    {
        _playCts?.Cancel();
        _playCts?.Dispose();
        _playCts = new CancellationTokenSource();
        var ct = _playCts.Token;

        try
        {
            _isFallbackAttempt = false;
            _mediaPlayer.Close();
            CurrentFilePath = filePath;

            var isRemote = Helpers.IsUrl(filePath);
            var ext = isRemote ? string.Empty : Path.GetExtension(filePath).ToLowerInvariant();
            var targetUri = filePath;

            // Direct transcode for formats notoriously unsupported by default Windows Media Foundation (.opus, .ogg, .webm)
            if (!isRemote && (ext == ".opus" || ext == ".ogg" || ext == ".webm"))
            {
                var transcoded = await _transcodeCache.TryTranscodeToTempWavAsync(filePath, ct);
                if (ct.IsCancellationRequested) return;

                if (transcoded != null)
                {
                    targetUri = transcoded;
                    _isFallbackAttempt = true;
                }
            }

            if (ct.IsCancellationRequested || CurrentFilePath != filePath) return;

            _mediaPlayer.Open(new Uri(targetUri, UriKind.Absolute));
            _mediaPlayer.Play();
            IsPlaying = true;
            IsPaused = false;
            _timer.Start();
            StateChanged?.Invoke();
            var safeTrackLabel = isRemote ? "(stream remoto)" : Path.GetFileName(filePath);
            LogService.Instance.Info($"Reproduciendo: {safeTrackLabel}");
        }
        catch (OperationCanceledException)
        {
            // Cancelado por cambio rápido de pista
        }
        catch (Exception ex)
        {
            if (!ct.IsCancellationRequested)
            {
                LogService.Instance.Error($"No se pudo abrir el archivo de audio: {ex.Message}");
                Stop();
            }
        }
    }

    public void PlayNext()
    {
        if (_queue.Count == 0) return;

        if (IsShuffle && _queue.Count > 1)
        {
            if (CurrentQueueIndex >= 0 && CurrentQueueIndex < _queue.Count)
            {
                _shufflePlayed.Add(CurrentQueueIndex);
                _shuffleHistory.Add(CurrentQueueIndex);
            }

            var unplayed = Enumerable.Range(0, _queue.Count).Where(i => !_shufflePlayed.Contains(i)).ToList();
            if (unplayed.Count == 0)
            {
                if (RepeatMode == PlaybackRepeatMode.All)
                {
                    _shufflePlayed.Clear();
                    if (CurrentQueueIndex >= 0 && CurrentQueueIndex < _queue.Count)
                    {
                        _shufflePlayed.Add(CurrentQueueIndex);
                    }
                    unplayed = Enumerable.Range(0, _queue.Count).Where(i => i != CurrentQueueIndex).ToList();
                }
                else
                {
                    Stop();
                    return;
                }
            }

            var nextIdx = unplayed[_random.Next(unplayed.Count)];
            _shufflePlayed.Add(nextIdx);
            PlayTrackAtIndex(nextIdx);
            return;
        }

        if (CurrentQueueIndex < _queue.Count - 1)
        {
            PlayTrackAtIndex(CurrentQueueIndex + 1);
        }
        else if (RepeatMode == PlaybackRepeatMode.All)
        {
            PlayTrackAtIndex(0);
        }
        else
        {
            Stop();
        }
    }

    public void PlayPrevious()
    {
        if (_queue.Count == 0) return;

        // If played more than 3 seconds, replay current track from start
        if (Position.TotalSeconds > 3)
        {
            Seek(TimeSpan.Zero);
            return;
        }

        if (IsShuffle && _shuffleHistory.Count > 0)
        {
            var prevIdx = _shuffleHistory[^1];
            _shuffleHistory.RemoveAt(_shuffleHistory.Count - 1);
            if (prevIdx >= 0 && prevIdx < _queue.Count)
            {
                PlayTrackAtIndex(prevIdx);
                return;
            }
        }

        if (CurrentQueueIndex > 0)
        {
            PlayTrackAtIndex(CurrentQueueIndex - 1);
        }
        else if (RepeatMode == PlaybackRepeatMode.All)
        {
            PlayTrackAtIndex(_queue.Count - 1);
        }
        else
        {
            Seek(TimeSpan.Zero);
        }
    }

    public void Pause()
    {
        if (IsPlaying && !IsPaused)
        {
            _mediaPlayer.Pause();
            IsPaused = true;
            _timer.Stop();
            StateChanged?.Invoke();
        }
    }

    public void Resume()
    {
        if (IsPlaying && IsPaused)
        {
            _mediaPlayer.Play();
            IsPaused = false;
            _timer.Start();
            StateChanged?.Invoke();
        }
    }

    public void Stop()
    {
        _playCts?.Cancel();
        _playCts?.Dispose();
        _playCts = null;

        try
        {
            _mediaPlayer.Stop();
            _mediaPlayer.Close();
        }
        catch { }

        _isFallbackAttempt = false;
        _timer.Stop();
        IsPlaying = false;
        IsPaused = false;
        CurrentFilePath = null;
        StateChanged?.Invoke();
        PositionChanged?.Invoke(TimeSpan.Zero, TimeSpan.Zero);
    }

    public void Seek(TimeSpan position)
    {
        if (Duration > TimeSpan.Zero)
        {
            _mediaPlayer.Position = position;
            PositionChanged?.Invoke(position, Duration);
        }
    }

    public async Task<string?> TryTranscodeToTempWavAsync(string sourcePath, System.Threading.CancellationToken cancellationToken = default) =>
        await _transcodeCache.TryTranscodeToTempWavAsync(sourcePath, cancellationToken);

    public void CleanupAllTempCache() => _transcodeCache.CleanupAllTempCache();
}
