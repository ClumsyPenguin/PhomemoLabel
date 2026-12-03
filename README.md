<p align="center"><img src="assets/icon-256.png" width="128" alt="Label Studio logo"></p>

<h1 align="center">Label Studio for Phomemo PM-241-BT</h1>

A desktop app for designing and printing labels on a **Phomemo PM-241-BT** thermal label printer, over **USB** or **classic Bluetooth**. Built with [Avalonia](https://avaloniaui.net/) 12 on .NET 11.

> Developed and tested on **macOS** (Apple Silicon) with 50 × 30 mm labels. The Bluetooth path is macOS-only. The USB path uses libusb and may work elsewhere, but is untested. Not affiliated with Phomemo.

## Features

- **Live preview** that is the exact 1-bit bitmap sent to the printer
- **Text layout**: large headline with smaller detail lines, alignment, bold, 180° rotation
- **Fit to label** with a **zoom** slider, and automatic centring of single-line labels
- **QR codes** placed beside the text
- **CSV batch import** and *Print all*
- **USB and Bluetooth** printing, with the saved Bluetooth printer auto-selected on launch when reachable
- **Media settings**: size presets, gap, darkness, copies, and a vertical feed offset
- **Remembered settings** between launches
- Light and dark theme

## Download

Grab the latest build from the [Releases](https://github.com/ClumsyPenguin/PhomemoLabel/releases) page:

- **macOS (Apple Silicon):** `LabelStudio-<version>-macos-arm64.dmg`. The app is not notarized yet, so the first time, right-click it and choose **Open**.
- **Windows:** `LabelStudio-<version>-windows-x64.exe` (portable, no installer). Windows support is in progress; see [CLAUDE.md](CLAUDE.md).

## Requirements (building from source)

- macOS with the .NET 11 SDK
- Xcode command line tools (`swiftc`, used to build the Bluetooth helper)
- [Homebrew](https://brew.sh/) `libusb` for USB: `brew install libusb`

## Build and run

```sh
git clone https://github.com/ClumsyPenguin/PhomemoLabel.git
cd PhomemoLabel
dotnet run
```

The build compiles `Native/btbridge.swift` into the output folder and copies the Homebrew `libusb` next to the executable.

## Usage

### Connecting
- **USB**: plug in the printer; it appears as `USB · PM241-BT`.
- **Bluetooth**: click **Scan Bluetooth**, pick the printer (named like `QR380A-241-xxxx`), click **Pair**. macOS may ask for Bluetooth permission the first time. After pairing, the app remembers the printer and selects it automatically when it is reachable.

The coloured dot next to the connection picker shows green when ready, amber when a Bluetooth printer is not yet paired, and red when USB is not detected.

### Designing a label
Enter text (the first line is the headline) and optional QR content. With **Fit text to label** on, the text grows to the largest size that fits and **Zoom** scales it back down. Turn Fit off to use the manual font size.

### CSV import
Click **Import CSV…**, choose a file, click a row to preview it, then **Print all** to send the whole batch as one job. Columns:

| Column | Meaning |
|---|---|
| `line1` | Headline |
| `line2` | Detail text (may contain line breaks inside quotes) |
| `qr` | QR code content (optional) |
| `copies` | Number of copies (optional, default 1) |

The header row is optional and commas or semicolons are accepted. See [`examples/m5-assortment.csv`](examples/m5-assortment.csv).

### Tuning your printer
- **Calibrate gap sensor** feeds labels so the printer learns your roll.
- **Vertical offset (mm)** shifts the print down (+) or up (−). If your labels print off-centre, calibrate first, then use this. The preview shows the shifted result, so it will look slightly off-centre when the paper is correct.
- Set **Width / Height / Gap** to match the real label. Gap `0` means continuous media.

## How it works

- The printer firmware speaks **TSPL**. A label is rendered with SkiaSharp to a 1-bit raster (QR codes via QRCoder) and sent as a `BITMAP` command between `SIZE`/`GAP`/`DENSITY` setup and `PRINT`. TSPL bitmaps use 0 for black.
- **USB** uses the printer-class interface (VID `0x2E3C`, PID `0x5750`, bulk OUT `0x01`) through LibUsbDotNet.
- **Bluetooth** is classic SPP/RFCOMM (not BLE). .NET has no IOBluetooth binding, so a small Swift helper, `btbridge`, handles `scan`, `pair`, `check`, `send` and `sdp`. RFCOMM must be opened asynchronously with a delegate; the synchronous open fails on macOS.

## Command line

```sh
dotnet run -- --print-test                      # print one test label over USB
dotnet run -- --render out.png "M5 × 8\nHex nut" 100   # render a label to PNG, zoom %, prints ink margins
```

## Project layout

```
Program.cs, App.axaml*        entry point and theme
MainWindow.axaml*             UI and event handling
SettingsStore.cs              persisted settings
Printing/
  LabelSettings.cs            label model
  LabelRenderer.cs            text/QR layout, fit, offset, 1-bit packing
  Tspl.cs                     TSPL job builder
  Transports.cs               USB and Bluetooth transports
  CsvLabels.cs                CSV parser
Native/btbridge.swift         macOS Bluetooth helper
examples/                     sample CSV
```

## Troubleshooting

| Problem | Try |
|---|---|
| USB not detected | `brew install libusb`, replug the printer, click **Refresh** |
| Bluetooth open fails | Make sure the printer is on and paired; close other apps connected to it (e.g. a phone app) |
| Prints too high or low | **Calibrate gap sensor**, then adjust **Vertical offset** |
| Image upside down | Tick **Rotate 180°** |
| Faint print | Raise **Darkness** |

Settings are stored in `~/Library/Application Support/PhomemoLabel/settings.json`.

## Releases

Versions follow [Semantic Versioning](https://semver.org/) and are automated with [release-please](https://github.com/googleapis/release-please):

1. Commit to `main` using [Conventional Commits](https://www.conventionalcommits.org/): `fix:` bumps the patch version, `feat:` the minor version, and `feat!:` or a `BREAKING CHANGE:` footer the major version (while below 1.0.0, breaking changes bump the minor).
2. release-please keeps a "release PR" open with the next version and `CHANGELOG.md`.
3. Merging that PR creates the tag and GitHub release; the workflow then builds the `.dmg` and `.exe` and attaches them. A Linux build is planned.

Build a macOS package locally with `build/package-macos.sh <version>`.

The logo source is `assets/icon.svg`.

## License

[MIT](LICENSE)
