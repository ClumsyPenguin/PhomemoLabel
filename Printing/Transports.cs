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
/// Classic Bluetooth (RFCOMM/SPP) via the Swift helper "btbridge" next to the executable.
/// .NET has no IOBluetooth binding, so the helper owns scan / pair / send.
/// </summary>
public sealed class BluetoothTransport(string address) : IPrinterTransport
{
    public string Description => $"Bluetooth ({address})";
    private static string Helper => Path.Combine(AppContext.BaseDirectory, "btbridge");

    public static async Task<List<BtDevice>> ScanAsync(CancellationToken ct = default)
    {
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
        try { var (code, _, _) = await RunAsync(["check", address], null, ct); return code == 0; }
        catch { return false; }
    }

    public static async Task PairAsync(string address, CancellationToken ct = default)
    {
        var (code, _, stderr) = await RunAsync(["pair", address], null, ct);
        if (code != 0) throw new IOException(stderr.Trim());
    }

    public async Task SendAsync(byte[] data, CancellationToken ct = default)
    {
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
