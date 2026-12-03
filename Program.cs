using Avalonia;
using PhomemoLabel.Printing.Platform;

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
            var platform = PrinterPlatform.Current;
            var bt = ArgAfter(args, "--bt");
            var name = ArgAfter(args, "--printer");
            IPrinterTransport transport;
            if (bt is not null) transport = platform.Bluetooth.Open(bt);
            else
            {
                var printers = platform.Wired.List();
                var wired = name is not null
                    ? printers.FirstOrDefault(p => p.Id == name) ?? throw new InvalidOperationException($"No printer \"{name}\". Have: {string.Join(", ", printers.Select(p => p.Id))}")
                    : printers.FirstOrDefault(p => p.Detected) ?? throw new InvalidOperationException("Label printer not detected on USB (Windows: pass --printer NAME).");
                transport = platform.Wired.Open(wired);
            }
            return PrintTestAsync(transport).GetAwaiter().GetResult();
        }
        if (args.Contains("--list"))
        {
            var platform = PrinterPlatform.Current;
            Console.WriteLine($"Platform: {platform.Name}");
            foreach (var p in platform.Wired.List()) Console.WriteLine($"  wired  {p.Label}{(p.Detected ? "  [label printer]" : "")}");
            return 0;
        }

        if (!args.Contains("--bt-scan"))
        {
            return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        
        foreach (var d in PrinterPlatform.Current.Bluetooth.ScanAsync().GetAwaiter().GetResult()) Console.WriteLine(d);
        return 0;
    }

    private static string? ArgAfter(string[] args, string flag)
    {
        var i = Array.IndexOf(args, flag);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    /// <summary>Headless test: one label (USB by default, --printer NAME, or --bt ADDRESS), asymmetric so orientation is visible.</summary>
    private static async Task<int> PrintTestAsync(IPrinterTransport transport)
    {
        var s = new Printing.LabelSettings { Text = "TOP-LEFT\nPM-241-BT\n50x30 mm", QrText = "https://example.com", Align = Printing.TextAlign.Left, FontSizePx = 36 };
        var job = Printing.Tspl.BuildJob(s, Printing.LabelRenderer.Render(s));
        try { await transport.SendAsync(job); Console.WriteLine($"Sent {job.Length} bytes via {transport.Description}."); return 0; }
        catch (Exception ex) { await Console.Error.WriteLineAsync("FAILED: " + ex.Message); return 1; }
    }

    // Must stay public static: Avalonia's XAML previewer (Rider/VS designer) finds it by name via reflection.
    // ReSharper disable once MemberCanBePrivate.Global
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace();
}
