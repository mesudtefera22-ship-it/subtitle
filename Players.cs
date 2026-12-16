using System.Globalization;
using System.IO.Pipes;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace SubtitleOverlay.Core;

public sealed class VlcSource : IPlayerSource
{
    private static readonly HttpClient Http = new(new SocketsHttpHandler { UseProxy = false });
    private readonly AppSettings _s;
    public VlcSource(AppSettings s) => _s = s;
    public string Name => "VLC";

    public async Task<PlayerSample?> PollAsync(CancellationToken ct)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct); cts.CancelAfter(400);
            using var req = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{_s.VlcPort}/requests/status.json");
            req.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(":" + _s.VlcPassword)));
            using var resp = await Http.SendAsync(req, cts.Token);
            if (!resp.IsSuccessStatusCode) return null;
            return Parse(await resp.Content.ReadAsStringAsync(cts.Token));
        }
        catch { return null; }
    }

    public static PlayerSample? Parse(string json)
    {
        using var d = JsonDocument.Parse(json);
        var r = d.RootElement;
        var state = r.TryGetProperty("state", out var st) ? st.GetString() : null;
        if (state is not ("playing" or "paused")) return null;
        double time = r.TryGetProperty("time", out var t) ? t.GetDouble() : 0;
        double len = r.TryGetProperty("length", out var l) ? l.GetDouble() : 0;
        double frac = r.TryGetProperty("position", out var p) ? p.GetDouble() : 0;
        double rate = r.TryGetProperty("rate", out var rt) ? rt.GetDouble() : 1;
        double fine = frac * len;                        // VLC's "time" is whole seconds; position*length is finer
        double pos = len > 0 && Math.Abs(fine - time) <= 1.5 ? fine : time;
        return new PlayerSample(TimeSpan.FromSeconds(pos), state == "playing", rate, "VLC");
    }
}

public sealed class MpcSource : IPlayerSource
{
    private static readonly HttpClient Http = new(new SocketsHttpHandler { UseProxy = false });
    private static readonly Regex Rx = new(@"<p id=""(?<k>[A-Za-z]+)"">(?<v>[^<]*)</p>", RegexOptions.Compiled);
    private readonly AppSettings _s;
    public MpcSource(AppSettings s) => _s = s;
    public string Name => "MPC-HC / MPC-BE";

    public async Task<PlayerSample?> PollAsync(CancellationToken ct)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct); cts.CancelAfter(400);
            using var resp = await Http.GetAsync($"http://127.0.0.1:{_s.MpcPort}/variables.html", cts.Token);
            if (!resp.IsSuccessStatusCode) return null;
            return Parse(await resp.Content.ReadAsStringAsync(cts.Token));
        }
        catch { return null; }
    }

    public static PlayerSample? Parse(string html)
    {
        var v = Rx.Matches(html).ToDictionary(m => m.Groups["k"].Value.ToLowerInvariant(), m => m.Groups["v"].Value.Trim(), StringComparer.Ordinal);
        if (!v.TryGetValue("state", out var st) || st is not ("1" or "2")) return null;   // 1 paused, 2 playing
        if (!v.TryGetValue("position", out var pos) || !double.TryParse(pos, NumberStyles.Float, CultureInfo.InvariantCulture, out var ms)) return null;
        double rate = v.TryGetValue("playbackrate", out var pr) && double.TryParse(pr, NumberStyles.Float, CultureInfo.InvariantCulture, out var r) ? r : 1;
        return new PlayerSample(TimeSpan.FromMilliseconds(ms), st == "2", rate, "MPC-HC / MPC-BE", v.GetValueOrDefault("filepath"));
    }
}

public sealed class MpvSource : IPlayerSource, IDisposable
{
    private readonly AppSettings _s;
    private NamedPipeClientStream? _pipe; private StreamReader? _r; private StreamWriter? _w; private int _id = 100;
    public MpvSource(AppSettings s) => _s = s;
    public string Name => "mpv";

    public async Task<PlayerSample?> PollAsync(CancellationToken ct)
    {
        try
        {
            if (_pipe is not { IsConnected: true })
            {
                Reset();
                var p = new NamedPipeClientStream(".", _s.MpvPipe, PipeDirection.InOut, PipeOptions.Asynchronous);
                using var cc = CancellationTokenSource.CreateLinkedTokenSource(ct); cc.CancelAfter(300);
                try { await p.ConnectAsync(cc.Token); } catch { p.Dispose(); return null; }
                _pipe = p; _r = new StreamReader(p, new UTF8Encoding(false)); _w = new StreamWriter(p, new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
            }
            int b = _id; _id += 3;
            string[] props = { "time-pos", "pause", "speed" };
            for (int i = 0; i < 3; i++) await _w!.WriteLineAsync($"{{\"command\":[\"get_property\",\"{props[i]}\"],\"request_id\":{b + i}}}");
            var lines = new List<string>();
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct); cts.CancelAfter(500);
            int got = 0;
            while (got < 3)
            {
                var line = await _r!.ReadLineAsync(cts.Token);
                if (line == null) { Reset(); return null; }
                lines.Add(line);
                if (line.Contains("\"request_id\"")) got++;
            }
            return ParseReplies(lines, b);
        }
        catch { Reset(); return null; }
    }

    public static PlayerSample? ParseReplies(IEnumerable<string> lines, int baseId)
    {
        var data = new Dictionary<int, JsonElement>(); var ok = new HashSet<int>();
        foreach (var line in lines)
        {
            try
            {
                using var d = JsonDocument.Parse(line);
                var r = d.RootElement;
                if (!r.TryGetProperty("request_id", out var id)) continue;
                if (r.TryGetProperty("error", out var e) && e.GetString() != "success") continue;
                if (r.TryGetProperty("data", out var dd)) { data[id.GetInt32()] = dd.Clone(); ok.Add(id.GetInt32()); }
            }
            catch (JsonException) { }
        }
        if (!ok.Contains(baseId) || data[baseId].ValueKind != JsonValueKind.Number) return null;   // no file loaded
        bool paused = ok.Contains(baseId + 1) && data[baseId + 1].ValueKind == JsonValueKind.True;
        double speed = ok.Contains(baseId + 2) && data[baseId + 2].ValueKind == JsonValueKind.Number ? data[baseId + 2].GetDouble() : 1;
        return new PlayerSample(TimeSpan.FromSeconds(data[baseId].GetDouble()), !paused, speed, "mpv");
    }

    private void Reset() { try { _pipe?.Dispose(); } catch { } _pipe = null; _r = null; _w = null; }
    public void Dispose() => Reset();
}
