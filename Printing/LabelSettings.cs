namespace PhomemoLabel.Printing;

/// <summary>Everything that defines one label. PM-241-BT: 203 dpi (8 dots/mm), max 108 mm wide.</summary>
public sealed class LabelSettings
{
    public const int DotsPerMm = 8;

    public string Text { get; set; } = "";
    public string QrText { get; set; } = "";
    public double WidthMm { get; init; } = 50;
    public double HeightMm { get; init; } = 30;
    /// <summary>Gap between labels in mm. 0 = continuous media.</summary>
    public double GapMm { get; init; } = 3;
    public int FontSizePx { get; init; } = 72;
    public bool Bold { get; init; } = true;
    /// <summary>Multi-line text: first line large, following lines smaller.</summary>
    /// <summary>Scale text up to the largest size that fits the label (QR excluded).</summary>
    public bool FitToLabel { get; init; } = true;
    /// <summary>With FitToLabel: percentage of the fitted size, 30..100.</summary>
    public int ZoomPercent { get; init; } = 100;
    public bool EmphasizeFirstLine { get; init; } = true;
    public TextAlign Align { get; init; } = TextAlign.Center;
    public bool Rotate180 { get; init; }
    /// <summary>Printer feed correction: positive moves the print down the label, negative up.</summary>
    public double OffsetYMm { get; init; }
    public int Density { get; init; } = 8;   // TSPL 0..15
    public int Copies { get; set; } = 1;

    public int WidthDots => (int)Math.Round(WidthMm * DotsPerMm) / 8 * 8; // byte aligned
    public int HeightDots => (int)Math.Round(HeightMm * DotsPerMm);
}

public enum TextAlign { Left, Center, Right }
