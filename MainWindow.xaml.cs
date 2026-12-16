using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using SubtitleOverlay.Core;

namespace SubtitleOverlay;

public partial class MainWindow : Window
{
    [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr h, int id, uint mod, uint vk);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr h, int id);

    private static readonly (string Name, string Hex)[] Colors = { ("White", "#FFFFFF"), ("Yellow", "#FFFF00"), ("Light cyan", "#80FFFF"), ("Light green", "#A0FFA0"), ("Orange", "#FFB347") };

    private readonly AppSettings _s = AppSettings.Load();
    private readonly SyncEngine _engine = new();
    private readonly OverlayWindow _overlay = new();
    private readonly DispatcherTimer _poll = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly DispatcherTimer _paint = new() { Interval = TimeSpan.FromMilliseconds(40) };
    private readonly DispatcherTimer _top = new() { Interval = TimeSpan.FromSeconds(2) };
    private bool _ready, _running, _polling, _overlayVisible = true;

    public MainWindow()
    {
        InitializeComponent();
        _engine.Sources.Add(new VlcSource(_s));
        _engine.Sources.Add(new MpcSource(_s));
        _engine.Sources.Add(new MpvSource(_s));
        _engine.Sources.Add(new SmtcSource());

        SourceBox.Items.Add(SyncEngine.AutoMode);
        foreach (var src in _engine.Sources) SourceBox.Items.Add(src.Name);
        SourceBox.Items.Add(SyncEngine.ManualMode);
        SourceBox.SelectedItem = SourceBox.Items.Contains(_s.SourceMode) ? _s.SourceMode : SyncEngine.AutoMode;
        _engine.SetMode((string)SourceBox.SelectedItem);
        ManualPanel.Visibility = _engine.Mode == SyncEngine.ManualMode ? Visibility.Visible : Visibility.Collapsed;

        foreach (var f in Fonts.SystemFontFamilies.Select(x => x.Source).OrderBy(x => x)) FontBox.Items.Add(f);
        FontBox.SelectedItem = FontBox.Items.Contains(_s.FontFamily) ? _s.FontFamily : "Segoe UI";
        foreach (var c in Colors) ColorBox.Items.Add(c.Name);
        ColorBox.SelectedIndex = Math.Max(0, Array.FindIndex(Colors, c => c.Hex.Equals(_s.TextColor, StringComparison.OrdinalIgnoreCase)));
        SizeS.Value = _s.FontSize; OutlineS.Value = _s.Outline; BgS.Value = _s.BgOpacity; OpS.Value = _s.WindowOpacity; WidthS.Value = _s.WidthPercent;
        VlcPort.Text = _s.VlcPort.ToString(); VlcPass.Text = _s.VlcPassword; MpcPort.Text = _s.MpcPort.ToString(); MpvPipe.Text = _s.MpvPipe;
        HelpText.Text =
            "VLC: Tools > Preferences > Show settings: All > Interfaces > Main interfaces: tick 'Web'. Then Lua > Lua HTTP: set a password (put it above). Restart VLC.\n\n" +
            "MPC-HC / MPC-BE: View > Options > Player > Web Interface: tick 'Listen on port' (13579). \n\n" +
            "mpv: add the line  input-ipc-server=\\\\.\\pipe\\mpv-subs  to mpv.conf (or start mpv with --input-ipc-server=\\\\.\\pipe\\mpv-subs).\n\n" +
            "Windows media session: works automatically for Media Player / Movies & TV and for browser videos that publish a timeline (e.g. YouTube). Players that don't publish a position (Netflix in some browsers, many live streams) cannot be followed: use Manual mode.\n\n" +
            "Exclusive-fullscreen players can hide the overlay; use borderless / windowed-fullscreen mode.";

        _overlay.Moved += () => { _s.Left = _overlay.Left; _s.Top = _overlay.Top; };
        _poll.Tick += async (_, _) => await PollOnce();
        _paint.Tick += (_, _) => { _overlay.SetCues(_engine.CurrentCues()); };
        _top.Tick += (_, _) => { if (_running && _overlayVisible) _overlay.ReassertTopmost(); };
        _ready = true;
        _overlay.ApplySettings(_s);
        SourceInitialized += (_, _) => RegisterHotkeys();
        Closing += (_, _) => { _s.SourceMode = (string)SourceBox.SelectedItem; _s.Save(); UnregisterAll(); _overlay.Close(); };
        // Restore last subtitle automatically
    }

    // ---------- polling ----------
    private async Task PollOnce()
    {
        if (_polling) return; _polling = true;
        try { await _engine.PollAsync(); Status.Text = _engine.Status + (_engine.Track == null ? "  (no subtitle loaded)" : ""); }
        finally { _polling = false; }
    }

    // ---------- buttons ----------
    private void LoadSubtitle_Click(object s, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "Subtitles (*.srt;*.ass;*.ssa;*.vtt)|*.srt;*.ass;*.ssa;*.vtt|All files|*.*" };
        if (dlg.ShowDialog() != true) return;
        try
        {
            var track = SubtitleLoader.LoadFile(dlg.FileName);
            if (track.Cues.Count == 0) { MessageBox.Show("No subtitle lines were found in this file.", "Subtitle Overlay"); return; }
            _engine.Track = track; _engine.Delay = TimeSpan.Zero; DelayText.Text = "0.0 s";
            SubFile.Text = $"{System.IO.Path.GetFileName(dlg.FileName)}  ({track.Cues.Count} lines)";
        }
        catch (Exception ex) { MessageBox.Show("Could not read the file:\n" + ex.Message, "Subtitle Overlay"); }
    }

    private void Start_Click(object s, RoutedEventArgs e)
    {
        _running = !_running;
        if (_running) { _overlayVisible = true; _overlay.Show(); _poll.Start(); _paint.Start(); _top.Start(); StartBtn.Content = "Stop overlay"; }
        else { _poll.Stop(); _paint.Stop(); _top.Stop(); _overlay.Hide(); StartBtn.Content = "Start overlay"; }
    }

    private void Hide_Click(object s, RoutedEventArgs e) => ToggleVisible();
    private void ToggleVisible()
    {
        if (!_running) return;
        _overlayVisible = !_overlayVisible;
        if (_overlayVisible) _overlay.Show(); else _overlay.Hide();
    }

    private void Delay_Click(object s, RoutedEventArgs e)
    {
        var tag = (string)((Button)s).Tag;
        if (tag == "reset") SetDelay(TimeSpan.Zero);
        else SetDelay(_engine.Delay + TimeSpan.FromSeconds(double.Parse(tag, System.Globalization.CultureInfo.InvariantCulture)));
    }
    private void SetDelay(TimeSpan d) { _engine.Delay = d; DelayText.Text = $"{d.TotalSeconds:+0.0;-0.0;0.0} s"; }

    private void SourceChanged(object s, SelectionChangedEventArgs e)
    {
        if (!_ready || SourceBox.SelectedItem == null) return;
        _engine.SetMode((string)SourceBox.SelectedItem);
        ManualPanel.Visibility = _engine.Mode == SyncEngine.ManualMode ? Visibility.Visible : Visibility.Collapsed;
    }
    private void ManualSet_Click(object s, RoutedEventArgs e)
    {
        if (SubtitleParser.TryParseTime(ManualTime.Text, out var t)) _engine.ManualSet(t);
        else MessageBox.Show("Type a time like 0:58:00 or 58:00.", "Subtitle Overlay");
    }
    private void ManualToggle_Click(object s, RoutedEventArgs e) { if (!_engine.Clock.HasSample) ManualSet_Click(s, e); _engine.ManualTogglePlay(); }

    // ---------- appearance ----------
    private void Appearance_Changed(object s, EventArgs e)
    {
        if (!_ready) return;
        _s.FontFamily = (string?)FontBox.SelectedItem ?? _s.FontFamily;
        _s.FontSize = SizeS.Value; _s.Outline = OutlineS.Value; _s.BgOpacity = BgS.Value; _s.WindowOpacity = OpS.Value; _s.WidthPercent = WidthS.Value;
        if (ColorBox.SelectedIndex >= 0) _s.TextColor = Colors[ColorBox.SelectedIndex].Hex;
        _overlay.ApplySettings(_s);
    }
    private void Vertical_Changed(object s, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_ready) return;
        var area = SystemParameters.WorkArea;
        _s.Top = area.Top + (area.Height - 120) * VertS.Value / 100.0;
        if (double.IsNaN(_s.Left)) _s.Left = area.Left + (area.Width - area.Width * _s.WidthPercent / 100.0) / 2;
        _overlay.ApplySettings(_s);
    }
    private void Move_Changed(object s, RoutedEventArgs e)
    {
        if (!_ready) return;
        bool on = MoveCb.IsChecked == true;
        if (on && !_overlay.IsVisible) _overlay.Show();
        _overlay.SetMoveMode(on);
        if (!on && !_running) _overlay.Hide();
    }
    private void Players_Changed(object s, TextChangedEventArgs e)
    {
        if (!_ready) return;
        if (int.TryParse(VlcPort.Text, out var vp)) _s.VlcPort = vp;
        if (int.TryParse(MpcPort.Text, out var mp)) _s.MpcPort = mp;
        _s.VlcPassword = VlcPass.Text; _s.MpvPipe = MpvPipe.Text.Trim();
    }

    // ---------- global hotkeys ----------
    private void RegisterHotkeys()
    {
        var h = new WindowInteropHelper(this).Handle;
        RegisterHotKey(h, 1, 0x3, 0x48);   // Ctrl+Alt+H
        RegisterHotKey(h, 2, 0x3, 0x25);   // Ctrl+Alt+Left  : subtitles 0.5 s earlier
        RegisterHotKey(h, 3, 0x3, 0x27);   // Ctrl+Alt+Right : subtitles 0.5 s later
        HwndSource.FromHwnd(h)?.AddHook(WndProc);
    }
    private void UnregisterAll() { var h = new WindowInteropHelper(this).Handle; for (int i = 1; i <= 3; i++) UnregisterHotKey(h, i); }
    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == 0x0312)
        {
            switch (wParam.ToInt32())
            {
                case 1: ToggleVisible(); break;
                case 2: SetDelay(_engine.Delay - TimeSpan.FromSeconds(0.5)); break;
                case 3: SetDelay(_engine.Delay + TimeSpan.FromSeconds(0.5)); break;
            }
            handled = true;
        }
        return IntPtr.Zero;
    }
}
