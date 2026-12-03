namespace PhomemoLabel.Printing;

/// <summary>Everything that defines one label. PM-241-BT: 203 dpi (8 dots/mm), max 108 mm wide.</summary>
public sealed class LabelSettings
{
    public const int DotsPerMm = 8;

    public string Text { get; set; } = "";
    public string QrText { get; set; } = "";
    public double WidthMm { get; set; } = 50;
    public double HeightMm { get; set; } = 30;
    /// <summary>Gap between labels in mm. 0 = continuous media.</summary>
    public double GapMm { get; set; } = 3;
    public int FontSizePx { get; set; } = 72;
    public bool Bold { get; set; } = true;
    /// <summary>Multi-line text: first line large, following lines smaller.</summary>
    /// <summary>Scale text up to the largest size that fits the label (QR excluded).</summary>
    public bool FitToLabel { get; set; } = true;
    /// <summary>With FitToLabel: percentage of the fitted size, 30..100.</summary>
    public int ZoomPercent { get; set; } = 100;
    public bool EmphasizeFirstLine { get; set; } = true;
    public TextAlign Align { get; set; } = TextAlign.Center;
    public bool Rotate180 { get; set; }
    /// <summary>Printer feed correction: positive moves the print down the label, negative up.</summary>
    public double OffsetYMm { get; set; }
    public int Density { get; set; } = 8;   // TSPL 0..15
    public int Copies { get; set; } = 1;

    public int WidthDots => (int)Math.Round(WidthMm * DotsPerMm) / 8 * 8; // byte aligned
    public int HeightDots => (int)Math.Round(HeightMm * DotsPerMm);
}

public enum TextAlign { Left, Center, Right }
