using System.Text.Json;

namespace PhomemoLabel;

/// <summary>Remembered between launches (~/Library/Application Support/PhomemoLabel/settings.json on macOS, %AppData%\PhomemoLabel\settings.json on Windows).</summary>
public sealed class AppState
{
    public string Text { get; set; } = "Hello\nPM-241-BT";
    public string QrText { get; set; } = "";
    public int FontSize { get; set; } = 72;
    public bool Emphasize { get; set; } = true;
    public bool Fit { get; set; } = true;
    public int Zoom { get; set; } = 100;
    public int Align { get; set; } = 1;
    public bool Bold { get; set; } = true;
    public bool Rotate180 { get; set; }
    public double WidthMm { get; set; } = 50;
    public double HeightMm { get; set; } = 30;
    public double GapMm { get; set; } = 3;
    public double OffsetY { get; set; }
    public int Density { get; set; } = 8;
    public int Copies { get; set; } = 1;
    public string? BtAddress { get; set; }
    public string? BtName { get; set; }
    public bool UseBluetooth { get; set; }
    /// <summary>Windows only: the printer queue last used for USB printing.</summary>
    public string? PrinterName { get; set; }
}

public static class SettingsStore
{
    private static string PathFile => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PhomemoLabel", "settings.json");

    public static AppState Load()
    {
        try { return JsonSerializer.Deserialize<AppState>(File.ReadAllText(PathFile)) ?? new(); }
        catch { return new AppState(); }
    }

    public static void Save(AppState s)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(PathFile)!);
            File.WriteAllText(PathFile, JsonSerializer.Serialize(s, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { /* non-fatal */ }
    }
}
