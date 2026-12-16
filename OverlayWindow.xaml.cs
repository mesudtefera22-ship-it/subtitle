using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using SubtitleOverlay.Core;

namespace SubtitleOverlay;

public partial class OverlayWindow : Window
{
    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr h, int i, int v);
    private const int GWL_EXSTYLE = -20, WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;

    private readonly List<TextBlock> _outline = new();
    private readonly TextBlock _main = new();
    private AppSettings _s = new();
    private bool _moveMode;
    private string _key = "\u0001";
    private IReadOnlyList<SubtitleCue> _cues = Array.Empty<SubtitleCue>();
    public event Action? Moved;

    public OverlayWindow()
    {
        InitializeComponent();
        var offs = new (double, double)[] { (-1, 0), (1, 0), (0, -1), (0, 1), (-.7, -.7), (.7, -.7), (-.7, .7), (.7, .7) };
        foreach (var (dx, dy) in offs)
        {
            var tb = NewBlock(); tb.Tag = (dx, dy); _outline.Add(tb); Stack.Children.Add(tb);
        }
        _main = NewBlock(); Stack.Children.Add(_main);
        SourceInitialized += (_, _) => ApplyClickThrough();
        MouseLeftButtonDown += (_, e) => { if (_moveMode && e.ButtonState == MouseButtonState.Pressed) { try { DragMove(); } catch { } Moved?.Invoke(); } };
    }

    private static TextBlock NewBlock() => new() { TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, HorizontalAlignment = HorizontalAlignment.Center };

    private void ApplyClickThrough()
    {
        var h = new WindowInteropHelper(this).Handle; if (h == IntPtr.Zero) return;
        int ex = GetWindowLong(h, GWL_EXSTYLE) | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
        ex = _moveMode ? ex & ~WS_EX_TRANSPARENT : ex | WS_EX_TRANSPARENT;       // click-through unless moving
        SetWindowLong(h, GWL_EXSTYLE, ex);
    }

    public void ApplySettings(AppSettings s)
    {
        _s = s;
        var area = SystemParameters.WorkArea;
        Width = Math.Max(300, area.Width * s.WidthPercent / 100.0);
        Opacity = Math.Clamp(s.WindowOpacity / 100.0, 0.1, 1.0);
        if (double.IsNaN(s.Left) || double.IsNaN(s.Top)) { Left = area.Left + (area.Width - Width) / 2; Top = area.Top + area.Height * 0.78; }
        else { Left = Math.Min(s.Left, area.Right - 100); Top = Math.Min(s.Top, area.Bottom - 50); }
        Box.Background = new SolidColorBrush(Color.FromArgb((byte)Math.Round(255 * Math.Clamp(s.BgOpacity, 0, 100) / 100.0), 0, 0, 0));
        foreach (var tb in _outline) { double o = s.Outline; var (dx, dy) = ((double, double))tb.Tag; tb.RenderTransform = new TranslateTransform(dx * o, dy * o); tb.Visibility = o <= 0 ? Visibility.Collapsed : Visibility.Visible; }
        _key = "\u0001"; Render();
    }

    public void SetMoveMode(bool on)
    {
        _moveMode = on;
        ApplyClickThrough();
        Render();
    }

    public void SetCues(IReadOnlyList<SubtitleCue> cues)
    {
        var key = string.Join("\u0002", cues.Select(c => c.PlainText));
        if (key == _key) return;
        _key = key; _cues = cues; Render();
    }

    public void ReassertTopmost() { Topmost = false; Topmost = true; }

    private void Render()
    {
        var cues = _moveMode && _cues.Count == 0
            ? new[] { new SubtitleCue { Runs = new[] { new TextRun("Drag me to position the subtitles", false, false, false, null) } } }
            : _cues;
        Background = _moveMode ? new SolidColorBrush(Color.FromArgb(0x30, 0x40, 0x80, 0xFF)) : Brushes.Transparent;
        if (cues.Count == 0) { Box.Visibility = Visibility.Collapsed; return; }
        Box.Visibility = Visibility.Visible;
        var fill = (Color)ColorConverter.ConvertFromString(_s.TextColor);
        var family = new FontFamily(_s.FontFamily);
        foreach (var tb in _outline.Append(_main))
        {
            bool isMain = tb == _main;
            tb.FontFamily = family; tb.FontSize = _s.FontSize; tb.FontWeight = FontWeights.SemiBold;
            tb.Foreground = isMain ? new SolidColorBrush(fill) : Brushes.Black;
            tb.Inlines.Clear();
            bool firstCue = true;
            foreach (var cue in cues)
            {
                if (!firstCue) tb.Inlines.Add(new LineBreak());
                firstCue = false;
                foreach (var run in cue.Runs)
                {
                    var parts = run.Text.Split('\n');
                    for (int i = 0; i < parts.Length; i++)
                    {
                        if (i > 0) tb.Inlines.Add(new LineBreak());
                        var r = new Run(parts[i]);
                        if (run.Bold) r.FontWeight = FontWeights.Bold;
                        if (run.Italic) r.FontStyle = FontStyles.Italic;
                        if (run.Underline) r.TextDecorations = TextDecorations.Underline;
                        if (isMain && run.Color != null) { try { r.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(run.Color)); } catch { } }
                        tb.Inlines.Add(r);
                    }
                }
            }
        }
    }
}
