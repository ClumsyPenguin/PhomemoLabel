using System.Runtime.Versioning;

namespace PhomemoLabel.Printing.Platform.MacOS;

/// <summary>macOS: USB through libusb (the OS does not claim the printer), Bluetooth through the btbridge Swift helper.</summary>
[UnsupportedOSPlatform("windows")]
public sealed class MacPlatform : IPrinterPlatform
{
    public string Name => "macOS";
    public IWiredPrinting Wired { get; } = new LibUsbPrinting();
    public IBluetoothPrinting Bluetooth { get; } = new BtBridgeBluetooth();
}

[UnsupportedOSPlatform("windows")]
internal sealed class LibUsbPrinting : IWiredPrinting
{
    public IReadOnlyList<WiredPrinter> List()
    {
        bool present = LibUsbTransport.IsPresent();
        return [new WiredPrinter("usb", present ? "USB · PM241-BT" : "USB · not detected", present, present)];
    }

    public IPrinterTransport Open(WiredPrinter printer) => new LibUsbTransport();
}
