using System.Diagnostics;

namespace SubtitleOverlay.Core;

public sealed record PlayerSample(TimeSpan Position, bool Playing, double Rate, string Source, string? Title = null);

public interface IPlayerSource
{
    string Name { get; }
    /// <summary>Returns the current playback state, or null if this player is not running / not usable.</summary>
    Task<PlayerSample?> PollAsync(CancellationToken ct);
}

/// <summary>Extrapolates the playback position between polls so subtitles stay smooth, and snaps on seeks.</summary>
public sealed class PlaybackClock
{
    private TimeSpan _pos, _at; private double _rate = 1; private bool _playing, _has;
    public static readonly TimeSpan SnapTolerance = TimeSpan.FromMilliseconds(250);
    public bool HasSample => _has;
    public bool Playing => _playing;
    public double Rate => _rate;
    public int Snaps { get; private set; }

    public TimeSpan Position(TimeSpan now)
    {
        if (!_has) return TimeSpan.Zero;
        var p = _playing ? _pos + (now - _at) * _rate : _pos;
        return p < TimeSpan.Zero ? TimeSpan.Zero : p;
    }

    /// <summary>Feed a fresh reading. Small differences are ignored (coarse timers like VLC's), larger ones snap (seek).</summary>
    public void Update(TimeSpan position, bool playing, double rate, TimeSpan now)
    {
        if (!(rate > 0) || double.IsInfinity(rate)) rate = 1;
        if (_has && _playing && playing && Math.Abs(rate - _rate) < 1e-6)
        {
            var predicted = Position(now);
            if ((position - predicted).Duration() < SnapTolerance) { _pos = predicted; _at = now; return; }
            Snaps++;
        }
        Set(position, playing, rate, now);
    }

    public void Set(TimeSpan position, bool playing, double rate, TimeSpan now)
    { _pos = position; _at = now; _playing = playing; _rate = rate > 0 ? rate : 1; _has = true; }

    public void Clear() => _has = false;
}

public sealed class SyncEngine
{
    public const string AutoMode = "Auto", ManualMode = "Manual";
    private readonly Func<TimeSpan> _now;
    private TimeSpan _lastSampleAt;

    public List<IPlayerSource> Sources { get; } = new();
    public PlaybackClock Clock { get; } = new();
    public SubtitleTrack? Track { get; set; }
    /// <summary>Positive = subtitles appear later; negative = earlier.</summary>
    public TimeSpan Delay { get; set; }
    public string Mode { get; private set; } = AutoMode;
    public string Status { get; private set; } = "Idle";
    public PlayerSample? Last { get; private set; }

    public SyncEngine(Func<TimeSpan>? now = null)
    {
        var sw = Stopwatch.StartNew();
        _now = now ?? (() => sw.Elapsed);
    }

    public TimeSpan Now => _now();
    public TimeSpan PlaybackPosition => Clock.Position(_now());

    public void SetMode(string mode) { if (mode != Mode) { Mode = mode; Clock.Clear(); Last = null; } }

    public void ManualSet(TimeSpan t) => Clock.Set(t, Clock.Playing, 1, _now());
    public void ManualTogglePlay() { var n = _now(); Clock.Set(Clock.Position(n), !Clock.Playing, 1, n); }

    public async Task PollAsync(CancellationToken ct = default)
    {
        var now = _now();
        if (Mode == ManualMode)
        {
            Status = Clock.HasSample ? $"Manual: {TimeFormat.Format(Clock.Position(now))} ({(Clock.Playing ? "running" : "stopped")})" : "Manual: enter a time and press Set";
            return;
        }
        var cands = Mode == AutoMode ? Sources.ToList() : Sources.Where(s => s.Name == Mode).ToList();
        var results = await Task.WhenAll(cands.Select(async s => { try { return await s.PollAsync(ct); } catch { return null; } }));
        var pick = results.FirstOrDefault(r => r is { Playing: true }) ?? results.FirstOrDefault(r => r != null);
        now = _now();
        if (pick != null)
        {
            Clock.Update(pick.Position, pick.Playing, pick.Rate, now);
            _lastSampleAt = now; Last = pick;
            Status = $"{pick.Source}: {TimeFormat.Format(Clock.Position(now))}, {(pick.Playing ? "playing" : "paused")}, {pick.Rate:0.##}x";
        }
        else if (Clock.HasSample && now - _lastSampleAt > TimeSpan.FromSeconds(2))
        { Clock.Clear(); Last = null; Status = "Player lost. Waiting..."; }
        else if (!Clock.HasSample)
            Status = Mode == AutoMode ? "No supported player found yet. Start a movie (see Help)." : $"Waiting for {Mode}...";
    }

    public IReadOnlyList<SubtitleCue> CurrentCues()
    {
        if (Track == null || !Clock.HasSample) return Array.Empty<SubtitleCue>();
        return Track.GetActive(Clock.Position(_now()) - Delay);
    }
}

public static class TimeFormat
{
    public static string Format(TimeSpan t) => $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}";
}
