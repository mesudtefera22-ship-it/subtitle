using Windows.Media.Control;
using SubtitleOverlay.Core;

namespace SubtitleOverlay;

/// <summary>Reads Windows' own media session (System Media Transport Controls): Media Player, Movies &amp; TV, and browsers/sites that publish a timeline.</summary>
public sealed class SmtcSource : IPlayerSource
{
    private GlobalSystemMediaTransportControlsSessionManager? _mgr;
    public string Name => "Windows media session";

    public async Task<PlayerSample?> PollAsync(CancellationToken ct)
    {
        try
        {
            _mgr ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            PlayerSample? best = null;
            foreach (var s in _mgr.GetSessions())
            {
                var info = s.GetPlaybackInfo();
                var tl = s.GetTimelineProperties();
                var status = info.PlaybackStatus;
                if (status != GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing &&
                    status != GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused) continue;
                if (tl.EndTime <= TimeSpan.Zero) continue;                      // no timeline published (live stream, music apps...)
                bool playing = status == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
                double rate = info.PlaybackRate ?? 1.0;
                var pos = tl.Position;
                if (playing)
                {
                    var age = DateTimeOffset.Now - tl.LastUpdatedTime;           // position is as of LastUpdatedTime
                    if (age > TimeSpan.Zero && age < TimeSpan.FromHours(1)) pos += age * rate;
                }
                var sample = new PlayerSample(pos, playing, rate, Name, s.SourceAppUserModelId);
                if (best == null || (playing && !best.Playing)) best = sample;
            }
            return best;
        }
        catch { _mgr = null; return null; }
    }
}
