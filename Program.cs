using Avalonia;

namespace PhomemoLabel;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        var ri = Array.IndexOf(args, "--render");
        if (ri >= 0 && ri + 2 < args.Length)
        {
            var s = new Printing.LabelSettings { Text = args[ri + 2].Replace("\\n", "\n"), ZoomPercent = ri + 3 < args.Length ? int.Parse(args[ri + 3]) : 100 };
            var rr = Printing.LabelRenderer.Render(s);
            File.WriteAllBytes(args[ri + 1], rr.PreviewPng);
            int top = -1, bot = -1;
            for (int y = 0; y < rr.Height; y++)
                if (rr.Packed.AsSpan(y * rr.BytesPerRow, rr.BytesPerRow).IndexOfAnyExcept((byte)0) >= 0) { if (top < 0) top = y; bot = y; }
            using (var tf = Printing.LabelRenderer.ResolveTypeface(s.Bold)) Console.WriteLine($"font {tf.FamilyName}");
            Console.WriteLine($"height {rr.Height}: ink top margin {top}, bottom margin {rr.Height - 1 - bot}");
            return 0;
        }
        if (args.Contains("--print-test"))
        {
            var bi = Array.IndexOf(args, "--bt");
            Printing.IPrinterTransport transport = bi >= 0 && bi + 1 < args.Length
                ? new Printing.BluetoothTransport(args[bi + 1])
                : new Printing.UsbTransport();
            return PrintTestAsync(transport).GetAwaiter().GetResult();
        }
        if (args.Contains("--bt-scan"))
        {
            foreach (var d in Printing.BluetoothTransport.ScanAsync().GetAwaiter().GetResult()) Console.WriteLine(d);
            return 0;
        }
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    /// <summary>Headless test: one label (USB by default, or --bt ADDRESS), asymmetric so orientation is visible.</summary>
    private static async Task<int> PrintTestAsync(Printing.IPrinterTransport transport)
    {
        var s = new Printing.LabelSettings { Text = "TOP-LEFT\nPM-241-BT\n50x30 mm", QrText = "https://example.com", Align = Printing.TextAlign.Left, FontSizePx = 36 };
        var job = Printing.Tspl.BuildJob(s, Printing.LabelRenderer.Render(s));
        try { await transport.SendAsync(job); Console.WriteLine($"Sent {job.Length} bytes via {transport.Description}."); return 0; }
        catch (Exception ex) { Console.Error.WriteLine("FAILED: " + ex.Message); return 1; }
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace();
}
