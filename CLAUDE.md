# CLAUDE.md

Label Studio: Avalonia 12 / .NET 11 desktop app that prints labels on a **Phomemo PM-241-BT** (TSPL thermal printer, 203 dpi, 8 dots/mm). Built and tested on macOS. **Current goal: make it work on Windows** (see the task list at the bottom).

## Commands
```sh
dotnet build
dotnet run
dotnet run -- --print-test                              # one test label over USB (uses a real label)
dotnet run -- --render out.png "M5 × 8\nHex nut" 100    # headless render to PNG, prints ink top/bottom margins
```
No test project exists. Use `--render` and read the PNG to verify layout changes without a printer.

## Architecture
- `Program.cs` entry point and the CLI flags. `App.axaml*` theme tokens (light/dark brushes). `MainWindow.axaml*` all UI and event handling (code-behind, no MVVM). `SettingsStore.cs` persisted state (`%AppData%`/`~/Library/Application Support/PhomemoLabel/settings.json`).
- `Printing/LabelSettings.cs` the label model. `LabelRenderer.cs` SkiaSharp layout to a 1-bit raster (text hierarchy, fit-to-label + zoom, QR via QRCoder, rotation, vertical offset). `Tspl.cs` builds the job. `Transports.cs` `IPrinterTransport` with USB and Bluetooth implementations. `CsvLabels.cs` batch CSV parser.
- `Native/btbridge.swift` macOS-only Bluetooth helper (scan, pair, check, send, sdp), compiled by an MSBuild target in the csproj that is conditioned on macOS.

## Hard-won facts (do not re-derive)
- Firmware is TSPL: `SIZE`, `GAP`, `DENSITY`, `CLS`, `BITMAP x,y,widthBytes,height,0,data`, `PRINT 1,copies`. Unknown commands reply `Cmd error:`. In `BITMAP`, **0 = black**, so the packed raster (1 = black) is inverted when sent.
- USB: VID `0x2E3C`, PID `0x5750`, interface 0 is USB printer class, bulk OUT `0x01`, bulk IN `0x82`.
- Bluetooth is **classic SPP/RFCOMM, not BLE**. Printer advertises as `QR380A-241-xxxx`. It exposes two serial services (channels 1 and 23). On macOS the RFCOMM channel must be opened with the **async** open + delegate; the sync open fails with `0xe00002bc`.
- The printer printed ~5 mm too high on the author's roll; the **Vertical offset** setting (+5 mm) fixes it. The offset is applied to the pixels in `LabelRenderer`, so the preview equals what is sent. Cause not confirmed (gap calibration suspected).
- Preview must always equal the bytes sent: any print-affecting setting belongs in `LabelRenderer`/`Tspl`, not only in the UI.
- Avalonia gotchas hit so far: a `ScrollViewer` with `Padding` clips its bottom (put the spacing on the child `Margin`); name controls so they don't hide inherited members (`FontSize`).
- LibUsbDotNet registers its own native-library resolver; do not add another with `SetDllImportResolver`. It ships no macOS native lib, so the csproj copies Homebrew's libusb next to the exe.

## Windows port: task list
Why: the app should run on Windows. Windows' `usbprint` driver owns the printer, so libusb does not work without swapping the driver (breaks normal printing), and there is no IOBluetooth.

1. **Select transports per OS** (`OperatingSystem.IsWindows()` / `IsMacOS()`), keeping `IPrinterTransport`. Do not break the macOS path.
2. **USB on Windows: RAW through the print spooler.** P/Invoke `winspool.drv` (`EnumPrinters`, `OpenPrinter`, `StartDocPrinter` with datatype `"RAW"`, `StartPagePrinter`, `WritePrinter`, `EndPagePrinter`, `EndDocPrinter`, `ClosePrinter`). The connection list should show installed Windows printers (prefer one matching `PM241`/`Phomemo`). Needs the printer installed as a Windows queue; document whether the Phomemo driver or the built-in "Generic / Text Only" driver works. **Verify, do not assume.**
3. **Bluetooth on Windows: virtual COM port first.** After pairing in Windows Settings the printer exposes an outgoing COM port; add a `SerialTransport` (NuGet `System.IO.Ports`, `SerialPort.GetPortNames()`) and list COM ports in the connection picker, remembering the last one. Scan/Pair buttons are macOS-only for now: hide or disable them on Windows and show a hint. Optional second step: in-app scan/pair with 32feet.NET (`InTheHand.Net.Bluetooth`).
4. **Fonts:** `LabelRenderer` asks for `Helvetica`, which Windows lacks. Try a fallback list (`Helvetica`, `Arial`, `Segoe UI`, `DejaVu Sans`) and verify the `×` glyph renders (`--render` with `M5 × 8`).
5. **Build:** confirm `dotnet build` on Windows skips the Swift helper and the Homebrew libusb copy (both already conditioned) and that LibUsbDotNet does not fail at startup when libusb is absent (`UsbTransport.IsPresent()` already swallows the exception; keep it that way or skip USB probing on Windows).
6. **CI:** add a GitHub Actions workflow building on `macos-latest` and `windows-latest` (`dotnet build`), and ideally `dotnet publish -r win-x64 --self-contained` as an artifact.
7. **Docs:** update `README.md` (requirements, Windows setup, troubleshooting).

Acceptance: on Windows, `dotnet run` opens the window; a label prints over USB via the spooler; a label prints over Bluetooth via the COM port; the vertical offset and fit/zoom behave the same; macOS still builds and prints.

Verify print-affecting changes with `--render`; real prints use labels, so ask the user before printing more than a test label.
