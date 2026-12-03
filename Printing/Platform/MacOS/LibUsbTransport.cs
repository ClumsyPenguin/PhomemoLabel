using System.Runtime.Versioning;
using LibUsbDotNet;
using LibUsbDotNet.LibUsb;
using LibUsbDotNet.Main;

namespace PhomemoLabel.Printing.Platform.MacOS;

/// <summary>
/// USB printer class (iface 0, bulk OUT 0x01). PM-241-BT = 2E3C:5750.
/// Never use on Windows: libusb-1.0.dll is absent there, and a UsbContext whose constructor throws
/// DllNotFoundException later crashes the process from its finalizer (NullReferenceException on the GC thread).
/// </summary>
[UnsupportedOSPlatform("windows")]
internal sealed class LibUsbTransport : IPrinterTransport
{
    private const int Vid = 0x2E3C;
    private const int Pid = 0x5750;
    public string Description => "USB (PM241-BT)";

    public static bool IsPresent()
    {
        try
        {
            using var ctx = new UsbContext();
            using var dev = ctx.Find(new UsbDeviceFinder { Vid = Vid, Pid = Pid });
            return dev is not null;
        }
        catch (Exception ex) { Console.Error.WriteLine("USB probe: " + ex); return false; }
    }

    public Task SendAsync(byte[] data, CancellationToken ct = default) => Task.Run(() =>
    {
        using var ctx = new UsbContext();
        using var dev = ctx.Find(new UsbDeviceFinder { Vid = Vid, Pid = Pid })
                        ?? throw new InvalidOperationException("PM241-BT not found on USB.");
        dev.Open();
        var iface = dev.Configs[0].Interfaces[0];
        dev.ClaimInterface(iface.Number);
        try
        {
            var outEp = iface.Endpoints.First(e => (e.EndpointAddress & 0x80) == 0).EndpointAddress;
            var writer = dev.OpenEndpointWriter((WriteEndpointID)outEp);
            var offset = 0;
            while (offset < data.Length)
            {
                ct.ThrowIfCancellationRequested();
                var chunk = Math.Min(4096, data.Length - offset);
                var ec = writer.Write(data, offset, chunk, 5000, out var done);
                if (ec != Error.Success) throw new IOException($"USB write failed: {ec}");
                offset += done;
            }
        }
        finally { dev.ReleaseInterface(iface.Number); }
    }, ct);
}
