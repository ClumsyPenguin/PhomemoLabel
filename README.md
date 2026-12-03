# Label Studio for Phomemo PM-241-BT

Cross-platform-style desktop app (Avalonia 12, .NET 11) for printing labels on a Phomemo PM-241-BT thermal label printer, over USB or classic Bluetooth. Developed and tested on macOS.

## Features
- TSPL printing at 203 dpi, live 1-bit preview that matches the print
- Text (large headline + detail lines), QR codes, fit-to-label with zoom
- CSV batch import (`line1,line2,qr,copies`) and Print all
- USB (libusb) and Bluetooth (RFCOMM via a small Swift helper)
- Vertical feed offset, size presets, remembered settings

## Build & run (macOS)
```
brew install libusb
dotnet run
```
`Native/btbridge.swift` is compiled automatically by the build (needs Xcode command line tools).

## Printer notes
- USB: VID `0x2E3C`, PID `0x5750`
- Bluetooth is classic SPP, not BLE; pair via the app's Scan / Pair buttons
- `dotnet run -- --print-test` sends one test label over USB

See `examples/m5-assortment.csv` for a sample batch.
