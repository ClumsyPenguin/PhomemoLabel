using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace PhomemoLabel.Printing.Platform.Windows;

/// <summary>
/// Raw TSPL through the Windows print spooler (winspool.drv, datatype "RAW"), so the bytes reach the printer unchanged.
/// Needs a Windows printer queue on the printer's USBxxx port. RAW jobs bypass the driver's rendering, so the driver
/// only has to exist (see README for which drivers were verified).
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class SpoolerTransport(string printerName) : IPrinterTransport
{
    public string Description => $"Windows printer ({printerName})";

    /// <summary>Installed local and connected printer queue names.</summary>
    public static List<string> ListPrinters()
    {
        const int PRINTER_ENUM_LOCAL = 0x2, PRINTER_ENUM_CONNECTIONS = 0x4;
        const int flags = PRINTER_ENUM_LOCAL | PRINTER_ENUM_CONNECTIONS;
        EnumPrinters(flags, null, 4, IntPtr.Zero, 0, out int needed, out _);
        if (needed == 0) return [];
        var buf = Marshal.AllocHGlobal(needed);
        try
        {
            if (!EnumPrinters(flags, null, 4, buf, needed, out _, out int count))
                throw new Win32Exception();
            var names = new List<string>();
            int size = Marshal.SizeOf<PRINTER_INFO_4>();
            for (int i = 0; i < count; i++)
            {
                var info = Marshal.PtrToStructure<PRINTER_INFO_4>(buf + i * size);
                if (info.pPrinterName is { } n) names.Add(n);
            }
            return names;
        }
        finally { Marshal.FreeHGlobal(buf); }
    }

    public Task SendAsync(byte[] data, CancellationToken ct = default) => Task.Run(() =>
    {
        if (!OpenPrinter(printerName, out var h, IntPtr.Zero))
            throw new IOException($"Cannot open printer \"{printerName}\": {new Win32Exception().Message}");
        try
        {
            var doc = new DOC_INFO_1 { pDocName = "Label Studio", pDatatype = "RAW" };
            if (StartDocPrinter(h, 1, ref doc) == 0) throw Fail("StartDocPrinter");
            try
            {
                if (!StartPagePrinter(h)) throw Fail("StartPagePrinter");
                try
                {
                    int offset = 0;
                    while (offset < data.Length)
                    {
                        ct.ThrowIfCancellationRequested();
                        int chunk = Math.Min(64 * 1024, data.Length - offset);
                        if (!WritePrinter(h, ref data[offset], chunk, out int written) || written == 0)
                            throw Fail("WritePrinter");
                        offset += written;
                    }
                }
                finally { EndPagePrinter(h); }
            }
            finally { EndDocPrinter(h); }
        }
        finally { ClosePrinter(h); }
    }, ct);

    private static IOException Fail(string call) => new($"{call} failed: {new Win32Exception().Message}");

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PRINTER_INFO_4 { public string? pPrinterName; public string? pServerName; public int Attributes; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DOC_INFO_1 { public string? pDocName; public string? pOutputFile; public string? pDatatype; }

    [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "EnumPrintersW")]
    private static extern bool EnumPrinters(int flags, string? name, int level, IntPtr pPrinterEnum, int cbBuf, out int pcbNeeded, out int pcReturned);
    [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "OpenPrinterW")]
    private static extern bool OpenPrinter(string pPrinterName, out IntPtr phPrinter, IntPtr pDefault);
    [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "StartDocPrinterW")]
    private static extern int StartDocPrinter(IntPtr hPrinter, int level, ref DOC_INFO_1 pDocInfo);
    [DllImport("winspool.drv", SetLastError = true)] private static extern bool StartPagePrinter(IntPtr hPrinter);
    [DllImport("winspool.drv", SetLastError = true)] private static extern bool WritePrinter(IntPtr hPrinter, ref byte pBuf, int cbBuf, out int pcWritten);
    [DllImport("winspool.drv", SetLastError = true)] private static extern bool EndPagePrinter(IntPtr hPrinter);
    [DllImport("winspool.drv", SetLastError = true)] private static extern bool EndDocPrinter(IntPtr hPrinter);
    [DllImport("winspool.drv", SetLastError = true)] private static extern bool ClosePrinter(IntPtr hPrinter);
}
