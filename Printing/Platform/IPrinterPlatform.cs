namespace PhomemoLabel.Printing.Platform;

// OS-neutral printing contracts. The UI and CLI only use these; each OS provides an adapter
// (MacOS/, Windows/) and PrinterPlatform.Current picks one at startup. No OS checks outside this folder.

/// <summary>Sends a finished TSPL job (see <see cref="Tspl"/>) to the printer, byte for byte.</summary>
public interface IPrinterTransport
{
    string Description { get; }
    Task SendAsync(byte[] data, CancellationToken ct = default);
}

/// <summary>
/// A wired (USB) printer choice. <paramref name="Id"/> is adapter-specific (a Windows queue name, or "usb").
/// <paramref name="Detected"/>: this is the label printer. <paramref name="Available"/>: printing to it can be attempted.
/// </summary>
public sealed record WiredPrinter(string Id, string Label, bool Detected, bool Available);

/// <summary>A classic Bluetooth device. Address is AA:BB:CC:DD:EE:FF on every OS.</summary>
public sealed record BtDevice(string Address, string Name, bool Paired)
{
    public override string ToString() => $"{Name} ({Address}){(Paired ? "" : " - not paired")}";

    /// <summary>The PM-241-BT advertises as QR380A-241-xxxx.</summary>
    public bool LooksLikeLabelPrinter => Name.Contains("241") || Name.StartsWith("QR");
}

/// <summary>USB printing: how the OS exposes the printer and how bytes get to it.</summary>
public interface IWiredPrinting
{
    /// <summary>Wired printers to offer, best match first. Never empty: returns a "not detected" entry instead.</summary>
    IReadOnlyList<WiredPrinter> List();
    IPrinterTransport Open(WiredPrinter printer);
}

/// <summary>Classic Bluetooth (SPP/RFCOMM) printing.</summary>
public interface IBluetoothPrinting
{
    Task<List<BtDevice>> ScanAsync(CancellationToken ct = default);
    Task PairAsync(string address, CancellationToken ct = default);
    /// <summary>True when the printer is paired and answers right now (powered on, in range).</summary>
    Task<bool> IsAvailableAsync(string address, CancellationToken ct = default);
    IPrinterTransport Open(string address);
}

public interface IPrinterPlatform
{
    string Name { get; }
    IWiredPrinting Wired { get; }
    IBluetoothPrinting Bluetooth { get; }
}

public static class PrinterPlatform
{
    /// <summary>The adapter for this OS. Linux uses the macOS adapter's libusb path (Bluetooth there needs btbridge, which is macOS-only).</summary>
    public static IPrinterPlatform Current { get; } = OperatingSystem.IsWindows()
        ? new Windows.WindowsPlatform()
        : new MacOS.MacPlatform();
}
