using System.Reflection;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using PhomemoLabel.Printing;
using PhomemoLabel.Printing.Platform;

namespace PhomemoLabel;

public partial class MainWindow : Window
{
    /// <summary>OS adapter (USB + Bluetooth). The window never checks the OS itself.</summary>
    private static readonly IPrinterPlatform Platform = PrinterPlatform.Current;

    /// <summary>A connection choice: a wired printer from the platform, or a Bluetooth device.</summary>
    private sealed record Conn(string Label, BtDevice? Bt, WiredPrinter? Wired = null)
    {
        public bool IsUsb => Bt is null;
        public override string ToString() => Label;
    }

    private static readonly (string Name, double W, double H)[] Presets =
    [
        ("50 × 30 mm", 50, 30), ("40 × 30 mm", 40, 30), ("40 × 20 mm", 40, 20),
        ("30 × 20 mm", 30, 20), ("60 × 40 mm", 60, 40), ("70 × 50 mm", 70, 50), ("100 × 150 mm", 100, 150),
    ];
    private const string CustomPreset = "Custom";

    private static string AppVersion =>
        typeof(MainWindow).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "dev";

    private readonly DispatcherTimer _debounce = new() { Interval = TimeSpan.FromMilliseconds(150) };
    private readonly List<string> _history = [];
    private AppState _state = new();
    private bool _loading = true;
    private bool _usbPresent;

    public MainWindow()
    {
        InitializeComponent();
        Title = $"Label Studio {AppVersion} · Phomemo PM-241-BT";

        _debounce.Tick += (_, _) => { _debounce.Stop(); RefreshPreview(); SaveState(); };

        TextInput.TextChanged += (_, _) => Changed();
        QrInput.TextChanged += (_, _) => Changed();
        FontSlider.PropertyChanged += (_, e) =>
        {
            if (e.Property != RangeBase.ValueProperty)
            {
                return;
            }
            FontValue.Text = ((int)FontSlider.Value).ToString(); Changed();
        };
        DensitySlider.PropertyChanged += (_, e) =>
        {
            if (e.Property != RangeBase.ValueProperty)
            {
                return;
            }
            DensityValue.Text = ((int)DensitySlider.Value).ToString(); Changed();
        };
        WidthBox.ValueChanged += (_, _) => { SyncPresetFromSize(); Changed(); };
        HeightBox.ValueChanged += (_, _) => { SyncPresetFromSize(); Changed(); };
        GapBox.ValueChanged += (_, _) => Changed();
        OffsetYBox.ValueChanged += (_, _) => Changed();
        CopiesBox.ValueChanged += (_, _) => Changed();
        BoldCheck.IsCheckedChanged += (_, _) => Changed();
        RotateCheck.IsCheckedChanged += (_, _) => Changed();
        EmphasizeCheck.IsCheckedChanged += (_, _) => Changed();
        FitCheck.IsCheckedChanged += (_, _) => { UpdateFitUi(); Changed(); };
        ZoomSlider.PropertyChanged += (_, e) =>
        {
            if (e.Property != RangeBase.ValueProperty)
            {
                return;
            }
            ZoomValue.Text = $"{(int)ZoomSlider.Value}%"; Changed();
        };
        PresetBox.ItemsSource = Presets.Select(p => p.Name).Append(CustomPreset).ToList();
        PresetBox.SelectionChanged += (_, _) => ApplyPreset();
        foreach (var (btn, idx) in new[] { (AlignLeft, 0), (AlignCenter, 1), (AlignRight, 2) })
        { 
            btn.Click += (_, _) => { SetAlign(idx); Changed(); };
        }
        ConnectionBox.SelectionChanged += (_, _) => { UpdateStatusDot(); Changed(); };
        RefreshBtn.Click += (_, _) => RefreshUsb();
        ScanBtn.Click += async (_, _) => await ScanBluetoothAsync();
        PairBtn.Click += async (_, _) => await PairAsync();
        PrintBtn.Click += async (_, _) => await PrintAsync();
        CalibrateBtn.Click += async (_, _) => await CalibrateAsync();
        LogBtn.Click += (_, _) => ShowLog();
        ImportBtn.Click += async (_, _) => await ImportCsvAsync();
        BatchClearBtn.Click += (_, _) => { BatchList.ItemsSource = null; BatchCard.IsVisible = false; };
        BatchList.SelectionChanged += (_, _) => LoadSelectedRow();
        PrintAllBtn.Click += async (_, _) => await PrintAllAsync();

        Opened += async (_, _) => { LoadState(); RefreshUsb(); _loading = false; RefreshPreview(); await AutoSelectBluetoothAsync(); };
        Closing += (_, _) => SaveState();
    }

    // ---- state ---------------------------------------------------------------

    private void Changed()
    {
        if (_loading) return;
        _debounce.Stop();
        _debounce.Start();
    }

    private void LoadState()
    {
        _state = SettingsStore.Load();
        TextInput.Text = _state.Text;
        QrInput.Text = _state.QrText;
        FontSlider.Value = _state.FontSize;
        FontValue.Text = _state.FontSize.ToString();
        DensitySlider.Value = _state.Density;
        DensityValue.Text = _state.Density.ToString();
        WidthBox.Value = (decimal)_state.WidthMm;
        HeightBox.Value = (decimal)_state.HeightMm;
        GapBox.Value = (decimal)_state.GapMm;
        OffsetYBox.Value = (decimal)_state.OffsetY;
        CopiesBox.Value = _state.Copies;
        BoldCheck.IsChecked = _state.Bold;
        RotateCheck.IsChecked = _state.Rotate180;
        EmphasizeCheck.IsChecked = _state.Emphasize;
        FitCheck.IsChecked = _state.Fit;
        ZoomSlider.Value = _state.Zoom;
        ZoomValue.Text = $"{_state.Zoom}%";
        UpdateFitUi();
        SetAlign(_state.Align);
        SyncPresetFromSize();
    }

    private void SaveState()
    {
        if (_loading)
        {
            return;
        }
        var s = ReadSettings();
        _state.Text = s.Text; _state.QrText = s.QrText; _state.FontSize = s.FontSizePx;
        _state.Align = (int)s.Align; _state.Bold = s.Bold; _state.Rotate180 = s.Rotate180; _state.Emphasize = s.EmphasizeFirstLine; _state.Fit = s.FitToLabel; _state.Zoom = s.ZoomPercent;
        _state.WidthMm = s.WidthMm; _state.HeightMm = s.HeightMm; _state.GapMm = s.GapMm; _state.OffsetY = s.OffsetYMm;
        _state.Density = s.Density; _state.Copies = s.Copies;
        if (ConnectionBox.SelectedItem is Conn c)
        {
            _state.UseBluetooth = !c.IsUsb;
            if (c.Bt is { } bt) { _state.BtAddress = bt.Address; _state.BtName = bt.Name; }
            if (c.Wired is { Available: true } w) _state.PrinterName = w.Id;
        }
        SettingsStore.Save(_state);
    }

    private LabelSettings ReadSettings() => new()
    {
        Text = TextInput.Text ?? "",
        QrText = QrInput.Text ?? "",
        FontSizePx = (int)FontSlider.Value,
        Bold = BoldCheck.IsChecked == true,
        Rotate180 = RotateCheck.IsChecked == true,
        EmphasizeFirstLine = EmphasizeCheck.IsChecked == true,
        FitToLabel = FitCheck.IsChecked == true,
        ZoomPercent = (int)ZoomSlider.Value,
        Align = (TextAlign)CurrentAlign(),
        WidthMm = (double)(WidthBox.Value ?? 50),
        HeightMm = (double)(HeightBox.Value ?? 30),
        GapMm = (double)(GapBox.Value ?? 3),
        OffsetYMm = (double)(OffsetYBox.Value ?? 0),
        Density = (int)DensitySlider.Value,
        Copies = (int)(CopiesBox.Value ?? 1),
    };

    /// <summary>Fit mode: zoom controls size, the manual font size slider is disabled (and vice versa).</summary>
    private void UpdateFitUi()
    {
        var fit = FitCheck.IsChecked == true;
        ZoomSlider.IsEnabled = fit;
        FontSlider.IsEnabled = !fit;
    }

    // ---- alignment / presets ---------------------------------------------------

    private int CurrentAlign() => AlignLeft.IsChecked == true ? 0 : AlignRight.IsChecked == true ? 2 : 1;

    private void SetAlign(int idx)
    {
        AlignLeft.IsChecked = idx == 0;
        AlignCenter.IsChecked = idx == 1;
        AlignRight.IsChecked = idx == 2;
    }

    private void ApplyPreset()
    {
        if (_loading || PresetBox.SelectedItem is not string name) return;
        var p = Presets.FirstOrDefault(x => x.Name == name);
        if (p.Name is null) return;
        _loading = true;
        WidthBox.Value = (decimal)p.W;
        HeightBox.Value = (decimal)p.H;
        _loading = false;
        Changed();
    }

    private void SyncPresetFromSize()
    {
        double w = (double)(WidthBox.Value ?? 0), h = (double)(HeightBox.Value ?? 0);
        var match = Presets.FirstOrDefault(p => Math.Abs(p.W - w) < 0.01 && Math.Abs(p.H - h) < 0.01);
        var wasLoading = _loading;
        _loading = true;
        PresetBox.SelectedItem = match.Name ?? CustomPreset;
        _loading = wasLoading;
    }

    // ---- preview ---------------------------------------------------------------

    private void RefreshPreview()
    {
        try
        {
            var s = ReadSettings();
            var raster = LabelRenderer.Render(s);
            // Bitmap wraps native (unmanaged) memory; dispose the previous one or every refresh leaks it.
            var old = PreviewImage.Source as IDisposable;
            using (var png = new MemoryStream(raster.PreviewPng)) PreviewImage.Source = new Bitmap(png);
            old?.Dispose();
            PreviewImage.Width = raster.Width;
            PreviewImage.Height = raster.Height;
            PreviewInfo.Text = $"{s.WidthMm:0.#} × {s.HeightMm:0.#} mm  ·  {raster.Width} × {raster.Height} dots";
            JobInfo.Text = $"{s.Copies} × label  ·  darkness {s.Density}  ·  {(s.GapMm > 0 ? $"gap {s.GapMm:0.#} mm" : "continuous")}";
        }
        catch (Exception ex) { SetStatus($"Preview error: {ex.Message}", Severity.Error); }
    }

    // ---- connection ------------------------------------------------------------

    private void RefreshUsb()
    {
        var usbConns = UsbConnections();
        var keepBt = ConnectionBox.Items.OfType<Conn>().Where(c => !c.IsUsb).ToList();
        if (keepBt.Count == 0 && !string.IsNullOrEmpty(_state.BtAddress))
            keepBt.Add(new Conn($"Bluetooth · {_state.BtName ?? _state.BtAddress}", new BtDevice(_state.BtAddress!, _state.BtName ?? "Printer", true)));

        var wasLoading = _loading;
        _loading = true;
        ConnectionBox.Items.Clear();
        foreach (var c in usbConns) ConnectionBox.Items.Add(c);
        foreach (var c in keepBt) ConnectionBox.Items.Add(c);
        ConnectionBox.SelectedItem = _state.UseBluetooth && keepBt.Count > 0
            ? keepBt[0]
            : usbConns.FirstOrDefault(c => c.Wired?.Id == _state.PrinterName) ?? usbConns.FirstOrDefault();
        _loading = wasLoading;

        UpdateStatusDot();
        SetStatus(_usbPresent ? "USB printer detected." : "USB printer not detected.", _usbPresent ? Severity.Ok : Severity.Warn);
    }

    /// <summary>Wired printers from the OS adapter (macOS: the libusb device; Windows: printer queues, label printer first).</summary>
    private List<Conn> UsbConnections()
    {
        var printers = Platform.Wired.List();
        _usbPresent = printers.Any(p => p.Detected);
        return printers.Select(p => new Conn(p.Label, null, p)).ToList();
    }

    /// <summary>If the remembered Bluetooth printer is reachable, switch to it; otherwise stay on the current connection.</summary>
    private async Task AutoSelectBluetoothAsync()
    {
        if (string.IsNullOrEmpty(_state.BtAddress)) return;
        var bt = ConnectionBox.Items.OfType<Conn>().FirstOrDefault(c => c.Bt?.Address == _state.BtAddress);
        if (bt is null) return;
        SetStatus($"Checking Bluetooth printer {bt.Bt!.Name}…", Severity.Info);
        if (await Platform.Bluetooth.IsAvailableAsync(_state.BtAddress))
        {
            ConnectionBox.SelectedItem = bt;
            SetStatus($"Bluetooth printer {bt.Bt.Name} available, selected.", Severity.Ok);
        }
        else
        {
            SetStatus("Bluetooth printer not reachable, using USB.", Severity.Warn);
        }
    }

    private void UpdateStatusDot()
    {
        var key = ConnectionBox.SelectedItem switch
        {
            Conn { Wired: { } w } => w.Detected ? "OkColor" : w.Available ? "WarnColor" : "ErrColor",
            Conn { Bt.Paired: true } => "OkColor",
            Conn { Bt: not null } => "WarnColor",
            _ => "IdleColor",
        };
        if (this.TryFindResource(key, ActualThemeVariant, out var res) && res is Color col)
            StatusDot.Fill = new SolidColorBrush(col);
    }

    private async Task ScanBluetoothAsync()
    {
        SetBusy(true);
        SetStatus("Scanning Bluetooth (~10 s)…", Severity.Info);
        try
        {
            var devices = await Platform.Bluetooth.ScanAsync();
            var usbConns = ConnectionBox.Items.OfType<Conn>().Where(c => c.IsUsb).ToList();
            var usb = ConnectionBox.SelectedItem is Conn { IsUsb: true } sel ? sel : usbConns.FirstOrDefault();
            _loading = true;
            ConnectionBox.Items.Clear();
            foreach (var c in usbConns) ConnectionBox.Items.Add(c);
            static bool Likely(BtDevice d) => d.LooksLikeLabelPrinter;
            foreach (var d in devices.OrderByDescending(Likely).ThenBy(d => d.Name))
                ConnectionBox.Items.Add(new Conn($"Bluetooth · {d.Name}{(d.Paired ? "" : "  (not paired)")}", d));
            var likely = ConnectionBox.Items.OfType<Conn>().FirstOrDefault(c => c.Bt is { } b && Likely(b));
            ConnectionBox.SelectedItem = likely ?? usb;
            _loading = false;
            UpdateStatusDot();
            SetStatus(likely is not null ? $"Found {likely.Bt!.Name}." : $"{devices.Count} device(s) found, no printer among them.",
                likely is not null ? Severity.Ok : Severity.Warn);
            Changed();
        }
        catch (Exception ex) { _loading = false; SetStatus($"Scan failed: {ex.Message}", Severity.Error); }
        finally { SetBusy(false); }
    }

    private async Task PairAsync()
    {
        if (ConnectionBox.SelectedItem is not Conn { Bt: { } bt }) { SetStatus("Select a Bluetooth printer first.", Severity.Warn); return; }
        SetBusy(true);
        SetStatus($"Pairing with {bt.Name}…", Severity.Info);
        try
        {
            await Platform.Bluetooth.PairAsync(bt.Address);
            var idx = ConnectionBox.SelectedIndex;
            _loading = true;
            ConnectionBox.Items[idx] = new Conn($"Bluetooth · {bt.Name}", bt with { Paired = true });
            ConnectionBox.SelectedIndex = idx;
            _loading = false;
            UpdateStatusDot();
            SetStatus("Paired.", Severity.Ok);
            Changed();
        }
        catch (Exception ex) { _loading = false; SetStatus($"Pairing failed: {ex.Message}", Severity.Error); }
        finally { SetBusy(false); }
    }

    // ---- CSV batch -------------------------------------------------------------

    private async Task ImportCsvAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Import labels from CSV",
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("CSV") { Patterns = ["*.csv", "*.txt"] }],
        });
        if (files.Count == 0) return;
        try
        {
            await using var stream = await files[0].OpenReadAsync();
            using var reader = new StreamReader(stream);
            var rows = CsvLabels.Parse(await reader.ReadToEndAsync());
            if (rows.Count == 0) { SetStatus("CSV has no label rows.", Severity.Warn); return; }
            BatchList.ItemsSource = rows;
            BatchTitle.Text = $"BATCH · {rows.Count} LABELS";
            BatchCard.IsVisible = true;
            BatchList.SelectedIndex = 0;
            SetStatus($"Imported {rows.Count} labels from {files[0].Name}.", Severity.Ok);
        }
        catch (Exception ex) { SetStatus($"Import failed: {ex.Message}", Severity.Error); }
    }

    private void LoadSelectedRow()
    {
        if (BatchList.SelectedItem is not LabelRow row) return;
        _loading = true;
        TextInput.Text = row.Text;
        QrInput.Text = row.Qr;
        CopiesBox.Value = row.Copies;
        _loading = false;
        RefreshPreview();
    }

    private async Task PrintAllAsync()
    {
        if (BatchList.ItemsSource is not IEnumerable<LabelRow> rows) return;
        var transport = CurrentTransport();
        if (transport is null) { SetStatus("No connection selected.", Severity.Warn); return; }
        var list = rows.ToList();
        using var ms = new MemoryStream();
        foreach (var row in list)
        {
            var s = ReadSettings();
            s.Text = row.Text; s.QrText = row.Qr; s.Copies = row.Copies;
            ms.Write(Tspl.BuildJob(s, LabelRenderer.Render(s)));
        }
        var total = list.Sum(r => r.Copies);
        await SendAsync(transport, ms.ToArray(), $"Printing {list.Count} labels ({total} total) via {transport.Description}…", $"Batch sent: {total} labels.");
    }

    // ---- printing --------------------------------------------------------------

    private IPrinterTransport? CurrentTransport() => ConnectionBox.SelectedItem switch
    {
        Conn { Wired: { } w } => Platform.Wired.Open(w),
        Conn { Bt: { } bt } => Platform.Bluetooth.Open(bt.Address),
        _ => null,
    };

    private async Task PrintAsync()
    {
        var transport = CurrentTransport();
        if (transport is null) { SetStatus("No connection selected.", Severity.Warn); return; }
        var s = ReadSettings();
        var job = Tspl.BuildJob(s, LabelRenderer.Render(s));
        await SendAsync(transport, job, $"Printing {s.Copies}× via {transport.Description}…", "Print job sent.");
    }

    private async Task CalibrateAsync()
    {
        var transport = CurrentTransport();
        if (transport is null) { SetStatus("No connection selected.", Severity.Warn); return; }
        await SendAsync(transport, Tspl.Calibrate(ReadSettings()), "Calibrating gap sensor…", "Calibration sent.");
    }

    private async Task SendAsync(IPrinterTransport transport, byte[] data, string busyMsg, string okMsg)
    {
        SetBusy(true);
        SetStatus(busyMsg, Severity.Info);
        try { await transport.SendAsync(data); SetStatus(okMsg, Severity.Ok); }
        catch (Exception ex) { SetStatus($"Failed: {ex.Message}", Severity.Error); }
        finally { SetBusy(false); }
    }

    // ---- status / log ----------------------------------------------------------

    private enum Severity { Info, Ok, Warn, Error }

    private void SetBusy(bool busy)
    {
        Busy.IsVisible = busy;
        foreach (var b in new Button[] { PrintAllBtn, ImportBtn, PrintBtn, ScanBtn, PairBtn, RefreshBtn, CalibrateBtn }) b.IsEnabled = !busy;
    }

    private void SetStatus(string msg, Severity sev)
    {
        StatusText.Text = msg;
        var key = sev switch { Severity.Ok => "OkColor", Severity.Warn => "WarnColor", Severity.Error => "ErrColor", _ => null };
        if (key is not null && this.TryFindResource(key, ActualThemeVariant, out var res) && res is Color col)
            StatusText.Foreground = new SolidColorBrush(col);
        else
            StatusText.ClearValue(TextBlock.ForegroundProperty);
        _history.Insert(0, $"{DateTime.Now:HH:mm:ss}  {msg}");
        if (_history.Count > 200) _history.RemoveAt(_history.Count - 1);
    }

    private void ShowLog()
    {
        new Window
        {
            Title = "Activity log", Width = 560, Height = 360,
            Content = new TextBox
            {
                IsReadOnly = true, AcceptsReturn = true, Text = string.Join('\n', _history),
                FontFamily = new FontFamily("Menlo,Consolas,monospace"), FontSize = 12, Margin = new Avalonia.Thickness(12),
            },
        }.Show(this);
    }
}
