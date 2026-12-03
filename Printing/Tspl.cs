using System.Text;

namespace PhomemoLabel.Printing;

/// <summary>Builds TSPL job bytes. Firmware confirmed TSPL-style (SIZE/GAP/CLS accepted, unknown = "Cmd error:").</summary>
public static class Tspl
{
    public static byte[] BuildJob(LabelSettings s, LabelRaster raster)
    {
        using var ms = new MemoryStream();
        void Line(string t) => ms.Write(Encoding.ASCII.GetBytes(t + "\r\n"));

        Line($"SIZE {Mm(s.WidthMm)} mm,{Mm(s.HeightMm)} mm");
        Line(s.GapMm > 0 ? $"GAP {Mm(s.GapMm)} mm,0 mm" : "GAP 0 mm,0 mm");
        Line($"DENSITY {Math.Clamp(s.Density, 0, 15)}");
        Line("SPEED 4");
        Line("DIRECTION 0,0");
        Line("REFERENCE 0,0");
        Line("CLS");

        // TSPL BITMAP: 0 = black dot, 1 = white. Our packed raster is 1 = black, so invert.
        // Feed offset is already baked into the raster (see LabelRenderer), so preview == print.
        var data = new byte[raster.Packed.Length];
        for (int i = 0; i < data.Length; i++) data[i] = (byte)~raster.Packed[i];

        ms.Write(Encoding.ASCII.GetBytes($"BITMAP 0,0,{raster.BytesPerRow},{raster.Height},0,"));
        ms.Write(data);
        ms.Write("\r\n"u8);

        Line($"PRINT 1,{Math.Max(1, s.Copies)}");
        return ms.ToArray();
    }

    /// <summary>Feeds and measures media to learn the gap. Moves labels.</summary>
    public static byte[] Calibrate(LabelSettings s) =>
        Encoding.ASCII.GetBytes($"SIZE {Mm(s.WidthMm)} mm,{Mm(s.HeightMm)} mm\r\nGAPDETECT\r\n");

    private static string Mm(double v) => v.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
}
