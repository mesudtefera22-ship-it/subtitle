using System.Text.Json;
using System.Text.Json.Serialization;

namespace SubtitleOverlay.Core;

public sealed class AppSettings
{
    public int VlcPort { get; set; } = 8080;
    public string VlcPassword { get; set; } = "";
    public int MpcPort { get; set; } = 13579;
    public string MpvPipe { get; set; } = "mpv-subs";
    public string FontFamily { get; set; } = "Segoe UI";
    public double FontSize { get; set; } = 40;
    public string TextColor { get; set; } = "#FFFFFF";
    public double Outline { get; set; } = 2;
    public double BgOpacity { get; set; } = 35;
    public double WindowOpacity { get; set; } = 100;
    public double WidthPercent { get; set; } = 80;
    public double Left { get; set; } = double.NaN;
    public double Top { get; set; } = double.NaN;
    public string SourceMode { get; set; } = SyncEngine.AutoMode;

    private static readonly JsonSerializerOptions Opt = new() { WriteIndented = true, NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals };
    public static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SubtitleOverlay", "settings.json");

    public static AppSettings Load()
    {
        try { return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), Opt) ?? new(); } catch { return new(); }
    }
    public void Save()
    {
        try { Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!); File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Opt)); } catch { }
    }
}
