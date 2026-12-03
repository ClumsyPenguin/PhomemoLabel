using System.Runtime.Versioning;

namespace PhomemoLabel.Printing.Platform.Windows;

/// <summary>
/// Windows: USB through the print spooler (the usbprint driver owns the device, so libusb cannot claim it),
/// Bluetooth through the Win32 Bluetooth APIs (32feet.NET).
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsPlatform : IPrinterPlatform
{
    public string Name => "Windows";
    public IWiredPrinting Wired { get; } = new SpoolerPrinting();
    public IBluetoothPrinting Bluetooth { get; } = new WinBluetooth();
}

[SupportedOSPlatform("windows")]
internal sealed class SpoolerPrinting : IWiredPrinting
{
    public IReadOnlyList<WiredPrinter> List()
    {
        List<string> names;
        try { names = SpoolerTransport.ListPrinters(); }
        catch (Exception ex) { Console.Error.WriteLine("EnumPrinters: " + ex.Message); names = []; }
        if (names.Count == 0) return [new WiredPrinter("", "USB · no Windows printer installed", false, false)];
        return names
            .OrderByDescending(IsLikelyLabelPrinter).ThenBy(n => n, StringComparer.OrdinalIgnoreCase)
            .Select(n => new WiredPrinter(n, $"Printer · {n}", IsLikelyLabelPrinter(n), true))
            .ToList();
    }

    public IPrinterTransport Open(WiredPrinter printer) =>
        string.IsNullOrEmpty(printer.Id)
            ? throw new InvalidOperationException("No Windows printer queue for the label printer. See README: Windows setup.")
            : new SpoolerTransport(printer.Id);

    public static bool IsLikelyLabelPrinter(string name) =>
        name.Contains("PM241", StringComparison.OrdinalIgnoreCase) || name.Contains("PM-241", StringComparison.OrdinalIgnoreCase)
        || name.Contains("Phomemo", StringComparison.OrdinalIgnoreCase);
}
