using System.Diagnostics;
using System.Runtime.InteropServices;
using LibUsbDotNet;
using LibUsbDotNet.LibUsb;
using LibUsbDotNet.Main;

namespace PhomemoLabel.Printing;

public interface IPrinterTransport
{
    string Description { get; }
    Task SendAsync(byte[] data, CancellationToken ct = default);
}

/// <summary>USB printer class (iface 0, bulk OUT 0x01). PM-241-BT = 2E3C:5750.</summary>
public sealed class UsbTransport : IPrinterTransport
{
    public const int Vid = 0x2E3C, Pid = 0x5750;
    public string Description => "USB (PM241-BT)";

    /// <summary>
    /// libusb is only usable on macOS/Linux. On Windows the usbprint driver owns the printer and libusb-1.0.dll
    /// is absent. Never construct a UsbContext there: when its constructor throws DllNotFoundException, the
    /// half-built object's finalizer later throws NullReferenceException on the GC thread and kills the process.
    /// </summary>
    public static bool IsSupported => !OperatingSystem.IsWindows();

    public static bool IsPresent()
    {
        if (!IsSupported) return false;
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
        if (!IsSupported) throw new PlatformNotSupportedException("Direct USB (libusb) is not used on Windows; print through the Windows printer queue.");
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
            int offset = 0;
            while (offset < data.Length)
            {
                ct.ThrowIfCancellationRequested();
                int chunk = Math.Min(4096, data.Length - offset);
                var ec = writer.Write(data, offset, chunk, 5000, out int done);
                if (ec != Error.Success) throw new IOException($"USB write failed: {ec}");
                offset += done;
            }
        }
        finally { dev.ReleaseInterface(iface.Number); }
    }, ct);
}

public sealed record BtDevice(string Address, string Name, bool Paired)
{
    public override string ToString() => $"{Name} ({Address}){(Paired ? "" : " - not paired")}";
}

/// <summary>
/// Classic Bluetooth (RFCOMM/SPP). macOS: the Swift helper "btbridge" next to the executable
/// (.NET has no IOBluetooth binding). Windows: 32feet.NET (Win32 Bluetooth APIs), connecting
/// straight to the printer's Serial Port service, so no virtual COM port is needed.
/// </summary>
public sealed class BluetoothTransport(string address) : IPrinterTransport
{
    public string Description => $"Bluetooth ({address})";
    private static string Helper => Path.Combine(AppContext.BaseDirectory, "btbridge");

    public static async Task<List<BtDevice>> ScanAsync(CancellationToken ct = default)
    {
        if (OperatingSystem.IsWindows()) return await WinBluetooth.ScanAsync(ct);
        var (code, stdout, stderr) = await RunAsync(["scan"], null, ct);
        if (code != 0) throw new IOException(stderr.Trim());
        var list = new List<BtDevice>();
        foreach (var line in stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var p = line.Trim().Split('|');
            if (p.Length == 3) list.Add(new BtDevice(p[0], p[1], p[2] == "1"));
        }
        return list;
    }

    /// <summary>True when the printer is paired and answers right now (powered on, in range).</summary>
    public static async Task<bool> IsAvailableAsync(string address, CancellationToken ct = default)
    {
        if (OperatingSystem.IsWindows()) return await WinBluetooth.IsAvailableAsync(address, ct);
        try { var (code, _, _) = await RunAsync(["check", address], null, ct); return code == 0; }
        catch { return false; }
    }

    public static async Task PairAsync(string address, CancellationToken ct = default)
    {
        if (OperatingSystem.IsWindows()) { await WinBluetooth.PairAsync(address, ct); return; }
        var (code, _, stderr) = await RunAsync(["pair", address], null, ct);
        if (code != 0) throw new IOException(stderr.Trim());
    }

    public async Task SendAsync(byte[] data, CancellationToken ct = default)
    {
        if (OperatingSystem.IsWindows()) { await WinBluetooth.SendAsync(address, data, ct); return; }
        var (code, _, stderr) = await RunAsync(["send", address], data, ct);
        if (code != 0) throw new IOException(stderr.Trim());
    }

    private static async Task<(int, string, string)> RunAsync(string[] args, byte[]? stdin, CancellationToken ct)
    {
        if (!File.Exists(Helper)) throw new FileNotFoundException("btbridge helper missing (build on macOS with swiftc).", Helper);
        var psi = new ProcessStartInfo(Helper)
        {
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var proc = Process.Start(psi)!;
        var outTask = proc.StandardOutput.ReadToEndAsync(ct);
        var errTask = proc.StandardError.ReadToEndAsync(ct);
        if (stdin is not null) await proc.StandardInput.BaseStream.WriteAsync(stdin, ct);
        proc.StandardInput.Close();
        await proc.WaitForExitAsync(ct);
        return (proc.ExitCode, await outTask, await errTask);
    }
}

/// <summary>Windows classic Bluetooth through 32feet.NET. Addresses use the same AA:BB:CC:DD:EE:FF form as macOS.</summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
internal static class WinBluetooth
{
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(10);

    public static Task<List<BtDevice>> ScanAsync(CancellationToken ct) => Task.Run(() =>
    {
        using var cli = new InTheHand.Net.Sockets.BluetoothClient();
        // Inquiry finds discoverable devices; PairedDevices adds paired printers that are not discoverable right now.
        var found = cli.DiscoverDevices().Concat(cli.PairedDevices);
        return found
            .GroupBy(d => d.DeviceAddress)
            .Select(g => g.First())
            .Select(d => new BtDevice(Format(d.DeviceAddress), string.IsNullOrWhiteSpace(d.DeviceName) ? "(unnamed)" : d.DeviceName, d.Authenticated))
            .ToList();
    }, ct);

    public static Task PairAsync(string address, CancellationToken ct) => Task.Run(() =>
    {
        var addr = Parse(address);
        // null PIN: let Windows use Secure Simple Pairing (or show its own PIN prompt).
        if (!InTheHand.Net.Bluetooth.BluetoothSecurity.PairRequest(addr, null))
            throw new IOException("Pairing failed. Is the printer on and not connected to another device?");
    }, ct);

    public static async Task<bool> IsAvailableAsync(string address, CancellationToken ct)
    {
        try { using var cli = await ConnectAsync(address, ct); return cli.Connected; }
        catch { return false; }
    }

    public static async Task SendAsync(string address, byte[] data, CancellationToken ct)
    {
        using var cli = await ConnectAsync(address, ct);
        var stream = cli.GetStream();
        for (int offset = 0; offset < data.Length; offset += 4096)
            await stream.WriteAsync(data.AsMemory(offset, Math.Min(4096, data.Length - offset)), ct);
        await stream.FlushAsync(ct);
        // Give the RFCOMM link time to drain before the socket closes; closing at once can cut off the job's tail.
        await Task.Delay(TimeSpan.FromMilliseconds(500), ct);
    }

    private static async Task<InTheHand.Net.Sockets.BluetoothClient> ConnectAsync(string address, CancellationToken ct)
    {
        var cli = new InTheHand.Net.Sockets.BluetoothClient();
        var addr = Parse(address);
        try
        {
            // Not cli.ConnectAsync: on Win32 it fails with SocketException "An invalid argument was supplied"
            // (32feet 4.2.5), while the synchronous Connect works. Run it on the thread pool; on timeout the
            // client is disposed, which aborts the pending connect.
            var connect = Task.Run(() => cli.Connect(addr, InTheHand.Net.Bluetooth.BluetoothService.SerialPort), CancellationToken.None);
            await connect.WaitAsync(ConnectTimeout, ct);
            return cli;
        }
        catch (TimeoutException) { cli.Dispose(); throw new IOException("Bluetooth printer did not answer (off or out of range?)."); }
        catch { cli.Dispose(); throw; }
    }

    private static InTheHand.Net.BluetoothAddress Parse(string address) =>
        InTheHand.Net.BluetoothAddress.Parse(address.Replace(":", "").Replace("-", ""));

    private static string Format(InTheHand.Net.BluetoothAddress a)
    {
        var hex = a.ToUInt64().ToString("X12");
        return string.Join(":", Enumerable.Range(0, 6).Select(i => hex.Substring(i * 2, 2)));
    }
}
