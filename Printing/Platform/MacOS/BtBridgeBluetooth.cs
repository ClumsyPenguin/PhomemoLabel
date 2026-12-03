using System.Diagnostics;
using System.Runtime.Versioning;

namespace PhomemoLabel.Printing.Platform.MacOS;

/// <summary>
/// Classic Bluetooth (RFCOMM/SPP) via the Swift helper "btbridge" next to the executable.
/// .NET has no IOBluetooth binding, so the helper owns scan / pair / check / send.
/// </summary>
[UnsupportedOSPlatform("windows")]
internal sealed class BtBridgeBluetooth : IBluetoothPrinting
{
    private static string Helper => Path.Combine(AppContext.BaseDirectory, "btbridge");

    public async Task<List<BtDevice>> ScanAsync(CancellationToken ct = default)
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

    public async Task<bool> IsAvailableAsync(string address, CancellationToken ct = default)
    {
        try { var (code, _, _) = await RunAsync(["check", address], null, ct); return code == 0; }
        catch { return false; }
    }

    public async Task PairAsync(string address, CancellationToken ct = default)
    {
        var (code, _, stderr) = await RunAsync(["pair", address], null, ct);
        if (code != 0) throw new IOException(stderr.Trim());
    }

    public IPrinterTransport Open(string address) => new Transport(address);

    private sealed class Transport(string address) : IPrinterTransport
    {
        public string Description => $"Bluetooth ({address})";

        public async Task SendAsync(byte[] data, CancellationToken ct = default)
        {
            var (code, _, stderr) = await RunAsync(["send", address], data, ct);
            if (code != 0) throw new IOException(stderr.Trim());
        }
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
