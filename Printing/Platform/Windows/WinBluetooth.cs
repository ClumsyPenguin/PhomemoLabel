using System.Runtime.Versioning;
using InTheHand.Net;
using InTheHand.Net.Bluetooth;
using InTheHand.Net.Sockets;

namespace PhomemoLabel.Printing.Platform.Windows;

/// <summary>
/// Classic Bluetooth through 32feet.NET (Win32 Bluetooth APIs). Printing connects straight to the printer's
/// RFCOMM Serial Port service, so no virtual COM port is needed.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class WinBluetooth : IBluetoothPrinting
{
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(10);

    public Task<List<BtDevice>> ScanAsync(CancellationToken ct = default) => Task.Run(() =>
    {
        using var cli = new BluetoothClient();
        // Inquiry finds discoverable devices; PairedDevices adds paired printers that are not discoverable right now.
        return cli.DiscoverDevices().Concat(cli.PairedDevices)
            .GroupBy(d => d.DeviceAddress)
            .Select(g => g.First())
            .Select(d => new BtDevice(Format(d.DeviceAddress), string.IsNullOrWhiteSpace(d.DeviceName) ? "(unnamed)" : d.DeviceName, d.Authenticated))
            .ToList();
    }, ct);

    public Task PairAsync(string address, CancellationToken ct = default) => Task.Run(() =>
    {
        // null PIN: let Windows use Secure Simple Pairing (or show its own PIN prompt).
        if (!BluetoothSecurity.PairRequest(Parse(address), null))
            throw new IOException("Pairing failed. Is the printer on and not connected to another device?");
    }, ct);

    public async Task<bool> IsAvailableAsync(string address, CancellationToken ct = default)
    {
        try { using var cli = await ConnectAsync(address, ct); return cli.Connected; }
        catch { return false; }
    }

    public IPrinterTransport Open(string address) => new Transport(address);

    private sealed class Transport(string address) : IPrinterTransport
    {
        public string Description => $"Bluetooth ({address})";

        public async Task SendAsync(byte[] data, CancellationToken ct = default)
        {
            using var cli = await ConnectAsync(address, ct);
            var stream = cli.GetStream();
            for (int offset = 0; offset < data.Length; offset += 4096)
                await stream.WriteAsync(data.AsMemory(offset, Math.Min(4096, data.Length - offset)), ct);
            await stream.FlushAsync(ct);
            // Give the RFCOMM link time to drain before the socket closes; closing at once can cut off the job's tail.
            await Task.Delay(TimeSpan.FromMilliseconds(500), ct);
        }
    }

    private static async Task<BluetoothClient> ConnectAsync(string address, CancellationToken ct)
    {
        var cli = new BluetoothClient();
        var addr = Parse(address);
        try
        {
            // Not cli.ConnectAsync: on Win32 it fails with SocketException "An invalid argument was supplied"
            // (32feet 4.2.5), while the synchronous Connect works. Run it on the thread pool; on timeout the
            // client is disposed, which aborts the pending connect.
            var connect = Task.Run(() => cli.Connect(addr, BluetoothService.SerialPort), CancellationToken.None);
            await connect.WaitAsync(ConnectTimeout, ct);
            return cli;
        }
        catch (TimeoutException) { cli.Dispose(); throw new IOException("Bluetooth printer did not answer (off or out of range?)."); }
        catch { cli.Dispose(); throw; }
    }

    private static BluetoothAddress Parse(string address) =>
        BluetoothAddress.Parse(address.Replace(":", "").Replace("-", ""));

    private static string Format(BluetoothAddress a)
    {
        var hex = a.ToUInt64().ToString("X12");
        return string.Join(":", Enumerable.Range(0, 6).Select(i => hex.Substring(i * 2, 2)));
    }
}
