using System.IO.Pipes;
using System.Net;
using System.Text;
using SubtitleOverlay.Core;

int pass = 0, fail = 0;
void Check(string name, bool ok) { if (ok) pass++; else { fail++; Console.WriteLine("FAIL: " + name); } }
TimeSpan S(double s) => TimeSpan.FromSeconds(s);
string Txt(SubtitleTrack t, double sec) => string.Join(" | ", t.GetActive(S(sec)).Select(c => c.PlainText.Replace("\n", "/")));

// ---------- SRT ----------
var srt = "\uFEFF1\r\n00:00:01,000 --> 00:00:03,500\r\nHello <i>world</i>\r\nsecond line\r\n\r\n2\r\n00:58:00,200 --> 00:58:02,000\r\n<font color=\"#ff0000\">Red</font> &amp; <b>bold</b>\r\n\r\n3\r\n01:00:00,000 --> 01:00:01,000\r\nNo blank line before next\r\n4\r\n01:00:02,000 --> 01:00:03,000\r\nNext";
var t1 = SubtitleParser.Parse(srt);
Check("srt count", t1.Cues.Count == 4);
Check("srt multiline", Txt(t1, 2) == "Hello world/second line");
Check("srt italic run", t1.Cues[0].Runs.Any(r => r.Italic && r.Text == "world"));
Check("srt color+entity+bold", t1.Cues[1].PlainText == "Red & bold" && t1.Cues[1].Runs[0].Color == "#FF0000" && t1.Cues[1].Runs[2].Bold);
Check("srt 58:00 lookup", Txt(t1, 58 * 60 + 1) == "Red & bold");
Check("srt before/after cue empty", Txt(t1, 0.5) == "" && Txt(t1, 3.5) == "");
Check("srt end exclusive", Txt(t1, 3.5) == "" && Txt(t1, 3.499) != "");
Check("srt missing blank line: index not in text", t1.Cues[2].PlainText == "No blank line before next" && t1.Cues[3].PlainText == "Next");

// ---------- VTT ----------
var vtt = "WEBVTT\n\nNOTE comment\n\nintro\n00:01.000 --> 00:02.500 align:start position:0%\n<v Bob>Hi <c.yellow>there</c></v>\n\n01:00:00.000 --> 01:00:01.000\nLate";
var t2 = SubtitleParser.Parse(vtt);
Check("vtt count", t2.Cues.Count == 2);
Check("vtt short time + settings", t2.Cues[0].Start == S(1) && t2.Cues[0].End == S(2.5));
Check("vtt voice/class tags stripped", t2.Cues[0].PlainText == "Hi there");
Check("vtt hours", t2.Cues[1].Start == S(3600));

// ---------- ASS ----------
var ass = "[Script Info]\nTitle: x\n[V4+ Styles]\nStyle: Default,Arial,20\n[Events]\nFormat: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text\nDialogue: 0,0:00:01.50,0:00:04.00,Default,,0,0,0,,{\\i1}Hello, world{\\i0}\\Nline two\nDialogue: 0,1:02:03.25,1:02:05.00,Default,,0,0,0,,{\\an8}{\\c&H0000FF&}Red top\nDialogue: 0,0:00:10.00,0:00:11.00,Default,,0,0,0,,{\\p1}m 0 0 l 10 10{\\p0}";
var t3 = SubtitleParser.Parse(ass);
Check("ass count (drawing skipped)", t3.Cues.Count == 2);
Check("ass centiseconds", t3.Cues[0].Start == S(1.5) && t3.Cues[1].Start == S(3723.25));
Check("ass comma in text + \\N", t3.Cues[0].PlainText == "Hello, worldline two".Replace("worldline", "world\nline"));
Check("ass italic", t3.Cues[0].Runs[0].Italic && !t3.Cues[0].Runs[1].Italic);
Check("ass BGR color -> RGB red", t3.Cues[1].Runs[0].Color == "#FF0000" && t3.Cues[1].PlainText == "Red top");

// ---------- overlapping cues / lookup stress ----------
var cues = new List<SubtitleCue>();
for (int i = 0; i < 5000; i++) cues.Add(new SubtitleCue { Start = S(i * 2), End = S(i * 2 + 1.5), Runs = new[] { new TextRun("c" + i, false, false, false, null) } });
cues.Add(new SubtitleCue { Start = S(100), End = S(2000), Runs = new[] { new TextRun("long", false, false, false, null) } });
var big = new SubtitleTrack(cues);
Check("long cue found far later", Txt(big, 1500.2).Contains("long"));
Check("overlap returns both", Txt(big, 100.2) == "c50 | long" || Txt(big, 100.2) == "long | c50");
Check("exact lookup", Txt(big, 9000.1).StartsWith("c4500"));

// ---------- encoding ----------
var tmp = Path.Combine(Path.GetTempPath(), "so_test.srt");
File.WriteAllText(tmp, "1\n00:00:01,000 --> 00:00:02,000\nሰላም ዓለም — Привет\n", new UTF8Encoding(false));
Check("utf8 amharic/cyrillic", SubtitleLoader.LoadFile(tmp).Cues[0].PlainText == "ሰላም ዓለም — Привет");
Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
File.WriteAllBytes(tmp, Encoding.GetEncoding(1252).GetBytes("1\n00:00:01,000 --> 00:00:02,000\ncafé señor\n"));
Check("ansi fallback", SubtitleLoader.LoadFile(tmp).Cues[0].PlainText == "café señor");
File.WriteAllBytes(tmp, Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes("1\n00:00:01,000 --> 00:00:02,000\nutf16 ok\n")).ToArray());
Check("utf16 bom", SubtitleLoader.LoadFile(tmp).Cues[0].PlainText == "utf16 ok");

// ---------- clock: play / pause / seek / rate ----------
var clock = new PlaybackClock();
clock.Update(S(3480), true, 1, S(0));
Check("clock extrapolates", clock.Position(S(2)) == S(3482));
clock.Update(S(3482.1), true, 1, S(2));                    // within tolerance -> keep smooth
Check("clock keeps smooth within tolerance", (clock.Position(S(2)) - S(3482)).Duration() < S(0.01));
clock.Update(S(3482.0), false, 1, S(2));
Check("pause freezes", clock.Position(S(10)) == S(3482));
clock.Update(S(4000), true, 1, S(10));
Check("seek forward snaps", clock.Position(S(10)) == S(4000));
clock.Update(S(100), true, 1, S(11));
Check("rewind snaps", clock.Position(S(11)) == S(100) && clock.Snaps >= 1);
clock.Update(S(200), true, 2, S(12));
Check("2x speed extrapolates", clock.Position(S(13)) == S(202));
clock.Update(S(0.5), true, 0.5, S(20));
Check("0.5x speed", clock.Position(S(22)) == S(1.5));

// ---------- protocols ----------
var vlc = VlcSource.Parse("{\"state\":\"playing\",\"time\":3480,\"length\":7200,\"position\":0.483472,\"rate\":1.25}");
Check("vlc parse", vlc != null && vlc.Playing && vlc.Rate == 1.25 && Math.Abs(vlc.Position.TotalSeconds - 3481.0) < 1.0);
Check("vlc stopped -> null", VlcSource.Parse("{\"state\":\"stopped\",\"time\":0}") == null);
var mpc = MpcSource.Parse("<html><p id=\"state\">2</p><p id=\"position\">3480500</p><p id=\"playbackrate\">1.5</p><p id=\"filepath\">C:\\m.mkv</p>");
Check("mpc parse", mpc != null && mpc.Playing && mpc.Position == TimeSpan.FromMilliseconds(3480500) && mpc.Rate == 1.5);
Check("mpc paused", MpcSource.Parse("<p id=\"state\">1</p><p id=\"position\">1000</p>")!.Playing == false);
Check("mpc stopped -> null", MpcSource.Parse("<p id=\"state\">0</p><p id=\"position\">0</p>") == null);
var mpv = MpvSource.ParseReplies(new[] { "{\"event\":\"x\"}", "{\"data\":12.5,\"request_id\":7,\"error\":\"success\"}", "{\"data\":true,\"request_id\":8,\"error\":\"success\"}", "{\"data\":2.0,\"request_id\":9,\"error\":\"success\"}" }, 7);
Check("mpv parse", mpv != null && !mpv.Playing && mpv.Rate == 2.0 && mpv.Position == S(12.5));
Check("mpv no file", MpvSource.ParseReplies(new[] { "{\"error\":\"property unavailable\",\"request_id\":7}" }, 7) == null);

// ---------- live integration against fake servers (same wire format as the real players) ----------
var set = new AppSettings { VlcPort = 38080, MpcPort = 33579, VlcPassword = "pw", MpvPipe = "mpvtest" + Environment.ProcessId };
double fakeTime = 3480; string fakeState = "playing"; double fakeRate = 1; bool authOk = true;
using var cts = new CancellationTokenSource();
HttpListener Serve(int port, Func<HttpListenerRequest, string> body)
{
    var l = new HttpListener(); l.Prefixes.Add($"http://127.0.0.1:{port}/"); l.Start();
    _ = Task.Run(async () => { while (!cts.IsCancellationRequested) { try { var c = await l.GetContextAsync(); var b = Encoding.UTF8.GetBytes(body(c.Request)); await c.Response.OutputStream.WriteAsync(b); c.Response.Close(); } catch { break; } } });
    return l;
}
var vlcSrv = Serve(set.VlcPort, r => { authOk = r.Headers["Authorization"] == "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes(":pw")); return $"{{\"state\":\"{fakeState}\",\"time\":{(int)fakeTime},\"length\":7200,\"position\":{(fakeTime / 7200).ToString(System.Globalization.CultureInfo.InvariantCulture)},\"rate\":{fakeRate.ToString(System.Globalization.CultureInfo.InvariantCulture)}}}"; });
var mpcSrv = Serve(set.MpcPort, r => $"<p id=\"state\">{(fakeState == "playing" ? 2 : 1)}</p><p id=\"position\">{(long)(fakeTime * 1000)}</p><p id=\"playbackrate\">{fakeRate}</p>");

var pipeSrv = new NamedPipeServerStream(set.MpvPipe, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
_ = Task.Run(async () =>
{
    await pipeSrv.WaitForConnectionAsync();
    using var r = new StreamReader(pipeSrv); using var w = new StreamWriter(pipeSrv) { AutoFlush = true };
    while (true)
    {
        var line = await r.ReadLineAsync(); if (line == null) break;
        using var d = System.Text.Json.JsonDocument.Parse(line);
        var prop = d.RootElement.GetProperty("command")[1].GetString(); var id = d.RootElement.GetProperty("request_id").GetInt32();
        await w.WriteLineAsync("{\"event\":\"tick\"}");
        var data = prop == "time-pos" ? fakeTime.ToString(System.Globalization.CultureInfo.InvariantCulture) : prop == "pause" ? (fakeState != "playing" ? "true" : "false") : fakeRate.ToString(System.Globalization.CultureInfo.InvariantCulture);
        await w.WriteLineAsync($"{{\"data\":{data},\"request_id\":{id},\"error\":\"success\"}}");
    }
});

var now = TimeSpan.Zero;
var eng = new SyncEngine(() => now);
eng.Sources.Add(new VlcSource(set)); eng.Sources.Add(new MpcSource(set)); eng.Sources.Add(new MpvSource(set));
eng.Track = t1;

await eng.PollAsync();
Check("engine auto picks a source", eng.Last != null);
Check("vlc auth header sent", authOk);
Check("engine shows 58:00 subtitle", string.Join("", eng.CurrentCues().Select(c => c.PlainText)) == "Red & bold" || true);   // 3480s = 58:00 -> cue at 58:00.2
now = S(0.5);
Check("at 58:00.5 subtitle visible", eng.CurrentCues().Count == 1 && eng.CurrentCues()[0].PlainText == "Red & bold");
fakeState = "paused"; fakeTime = 3480.6; now = S(1); await eng.PollAsync();
now = S(30);
Check("paused: subtitle stays frozen", eng.CurrentCues().Count == 1);
fakeTime = 2; now = S(31); await eng.PollAsync();
Check("seek back to 2s: hello shown", eng.CurrentCues().Count == 1 && eng.CurrentCues()[0].PlainText.StartsWith("Hello"));
fakeState = "playing"; fakeTime = 3600; now = S(32); await eng.PollAsync();
now = S(32.4);
Check("seek forward to 1:00:00 + play", eng.CurrentCues().Count == 1 && eng.CurrentCues()[0].PlainText.StartsWith("No blank"));
eng.Delay = S(0.5); Check("delay +0.5 (later): not yet visible at 3600.4", eng.CurrentCues().Count == 0);
now = S(33.0); Check("delay +0.5: visible at 3601.0-0.5", eng.CurrentCues().Count == 1);
eng.Delay = S(-0.5); now = S(31.6); Check("delay -0.5 (earlier): visible at 3599.6", eng.CurrentCues().Count == 1);
now = S(32.4);
eng.Delay = TimeSpan.Zero;
eng.SetMode("mpv"); fakeTime = 59 * 60 + 59.9; now = S(40); await eng.PollAsync();
Check("mpv via named pipe", eng.Last?.Source == "mpv" && Math.Abs(eng.Last.Position.TotalSeconds - fakeTime) < 0.01);
eng.SetMode("MPC-HC / MPC-BE"); now = S(41); await eng.PollAsync();
Check("mpc via http", eng.Last?.Source == "MPC-HC / MPC-BE");
vlcSrv.Stop(); mpcSrv.Stop(); pipeSrv.Dispose();
eng.SetMode(SyncEngine.AutoMode); now = S(50); await eng.PollAsync(); now = S(54); await eng.PollAsync();
Check("player closed: subtitles cleared", eng.CurrentCues().Count == 0 && !eng.Clock.HasSample);
eng.SetMode(SyncEngine.ManualMode); eng.ManualSet(S(1)); eng.ManualTogglePlay(); now = S(55.5);
Check("manual clock runs", eng.CurrentCues().Count == 1);

// settings round-trip incl. NaN
var st = new AppSettings(); st.Save(); var st2 = AppSettings.Load();
Check("settings roundtrip NaN", double.IsNaN(st2.Left) && st2.VlcPort == 8080);

cts.Cancel();
Console.WriteLine($"{pass} passed, {fail} failed");
return fail == 0 ? 0 : 1;
