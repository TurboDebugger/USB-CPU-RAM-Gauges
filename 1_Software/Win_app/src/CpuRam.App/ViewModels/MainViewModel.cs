using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CpuRam.App.Services;
using CpuRam.Core.Device;
using CpuRam.Core.Firmware;
using CpuRam.Core.Lighting;
using CpuRam.Core.Settings;
using Microsoft.Win32;

namespace CpuRam.App.ViewModels;

public enum ConnectionState
{
    Connected,
    Disconnected,
    Attention,
}

public sealed partial class MainViewModel : ObservableObject, IDisposable
{
    private readonly AppSettings _settings;
    private readonly GaugeDevice _device = new();
    private readonly MetricsProvider _metrics = new();
    private readonly FirmwareUpdater _updater;
    private readonly Dispatcher _ui;
    private readonly CancellationTokenSource _stop = new();
    private readonly double?[] _override = new double?[Protocol.GaugeCount];

    private volatile bool _paused;
    private volatile bool _needsSetup;
    private Task? _loop;

    public MainViewModel(AppSettings settings)
    {
        _settings = settings;

        // Режим «по нагрузке» убран в 3.02.
        if (_settings.Lighting == LightingMode.ByLoad)
            _settings.Lighting = LightingMode.Static;
        _ui = Dispatcher.CurrentDispatcher;
        _updater = new FirmwareUpdater(_device, new BootloaderPort());
        _device.StatusChanged += (_, _) => _ui.BeginInvoke(OnDeviceStatusChanged);

        Swatches = ["#00A8FF", "#3D5AFE", "#7C4DFF", "#E040FB", "#FF4081", "#FF1744",
                    "#FF9100", "#FFEA00", "#76FF03", "#00E676", "#1DE9B6", "#FFFFFF"];

        _autostart = Autostart.IsEnabled;
        Hue = HueOf(_settings.ColorRgb);

        OnDeviceStatusChanged();
    }

    // ------------------------------------------------------------------ Стрелки

    [ObservableProperty] private double _leftValue;
    [ObservableProperty] private double _rightValue;

    // Шкалы на устройстве подписаны CPU и RAM, поэтому источники фиксированы.
    public string LeftTitle => "CPU";
    public string RightTitle => "RAM";

    public int Smoothing
    {
        get => _settings.Smoothing;
        set
        {
            if (_settings.Smoothing == value)
                return;
            _settings.Smoothing = value;
            SaveSettings();
            OnPropertyChanged();
            _device.Send(Protocol.Config(value, 3));
        }
    }

    /// <summary>"live", "0", "50" или "100" — проверка стрелок (по ней же подстраивают резисторы на плате).</summary>
    [ObservableProperty] private string _testMode = "live";

    partial void OnTestModeChanged(string value)
    {
        double? forced = double.TryParse(value, System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out double percent) ? percent : null;
        _override[0] = forced;
        _override[1] = forced;
    }

    // ------------------------------------------------------------------ Подсветка

    public IReadOnlyList<string> Swatches { get; }

    public LightingMode Lighting
    {
        get => _settings.Lighting;
        set
        {
            if (_settings.Lighting == value)
                return;
            _settings.Lighting = value;
            SaveSettings();
            OnPropertyChanged();
        }
    }

    public double Brightness
    {
        get => _settings.BrightnessPercent;
        set
        {
            _settings.BrightnessPercent = Math.Round(value);
            SaveSettings();
            OnPropertyChanged();
        }
    }

    [ObservableProperty] private double _hue;

    private bool _settingColor;

    partial void OnHueChanged(double value)
    {
        if (_settingColor)
            return;
        SetColor(Rgb.FromHue(value), updateHue: false);
    }

    public string ColorHex
    {
        get => _settings.Color;
        set
        {
            if (Rgb.TryParse(value, out Rgb rgb))
                SetColor(rgb, updateHue: true);
        }
    }

    public Brush ColorBrush
    {
        get
        {
            Rgb c = _settings.ColorRgb;
            var brush = new SolidColorBrush(Color.FromRgb(c.R, c.G, c.B));
            brush.Freeze();
            return brush;
        }
    }

    [RelayCommand]
    private void PickSwatch(string hex)
    {
        if (Rgb.TryParse(hex, out Rgb rgb))
            SetColor(rgb, updateHue: true);
    }

    private void SetColor(Rgb rgb, bool updateHue)
    {
        _settings.ColorRgb = rgb;
        SaveSettings();

        if (updateHue)
        {
            _settingColor = true;
            Hue = HueOf(rgb);
            _settingColor = false;
        }

        OnPropertyChanged(nameof(ColorHex));
        OnPropertyChanged(nameof(ColorBrush));
    }

    private static double HueOf(Rgb c)
    {
        var color = System.Drawing.Color.FromArgb(c.R, c.G, c.B);
        return color.GetHue();
    }

    // ------------------------------------------------------------------ Устройство и прошивка

    [ObservableProperty] private ConnectionState _connection = ConnectionState.Disconnected;
    [ObservableProperty] private string _statusText = "";
    [ObservableProperty] private string _deviceFirmwareText = "—";
    [ObservableProperty] private string _deviceSerialText = "—";
    [ObservableProperty] private bool _isConnected;

    [ObservableProperty] private bool _isFlashing;
    [ObservableProperty] private double _flashPercent;
    [ObservableProperty] private string _flashStage = "";
    [ObservableProperty] private string _flashMessage = "";
    [ObservableProperty] private bool _resetButtonHint;

    private void OnDeviceStatusChanged()
    {
        DeviceInfo? info = _device.Info;
        IsConnected = _device.Status == DeviceStatus.Connected;

        (Connection, StatusText) = _device.Status switch
        {
            DeviceStatus.Connected => (ConnectionState.Connected, $"Подключено · прошивка {info?.FirmwareVersion}"),
            DeviceStatus.LegacyFirmware => (ConnectionState.Attention, "Старая прошивка · нужно обновление"),
            DeviceStatus.Bootloader => (ConnectionState.Attention, "Режим прошивки"),
            _ => (ConnectionState.Disconnected, "Устройство не подключено"),
        };

        DeviceFirmwareText = info?.FirmwareVersion.ToString() ?? "—";
        DeviceSerialText = IsConnected ? _device.SerialNumber ?? "—" : "—";

        if (IsConnected)
            _needsSetup = true;
    }

    /// <summary>Выбрать hex-файл и прошить устройство.</summary>
    [RelayCommand]
    private async Task UpdateFirmware()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Файл прошивки",
            Filter = "Прошивка Intel HEX (*.hex)|*.hex|Все файлы|*.*",
        };

        if (dialog.ShowDialog() != true)
            return;

        try
        {
            await FlashAsync(FirmwareImage.Load(dialog.FileName));
        }
        catch (FormatException ex)
        {
            FlashMessage = "Файл не подходит: " + ex.Message;
        }
    }

    private async Task FlashAsync(FirmwareImage? image)
    {
        if (image == null || IsFlashing)
            return;

        IsFlashing = true;
        _paused = true;
        FlashMessage = "";
        ResetButtonHint = false;

        var progress = new Progress<FlashProgress>(p =>
        {
            FlashStage = p.Stage;
            FlashPercent = p.Fraction * 100;
        });

        EventHandler resetHandler = (_, _) => _ui.BeginInvoke(() => ResetButtonHint = true);
        _updater.ResetButtonRequired += resetHandler;

        try
        {
            await _updater.UpdateAsync(image, progress, _stop.Token);
            FlashMessage = $"Готово. Прошивка {image.Version} установлена.";
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            FlashMessage = "Не удалось обновить прошивку: " + ex.Message;
        }
        finally
        {
            _updater.ResetButtonRequired -= resetHandler;
            ResetButtonHint = false;
            IsFlashing = false;
            _paused = false;
            OnDeviceStatusChanged();
        }
    }

    // ------------------------------------------------------------------ Программа

    private bool _autostart;

    public bool StartWithWindows
    {
        get => _autostart;
        set
        {
            Autostart.Set(value);
            SetProperty(ref _autostart, value);
        }
    }

    public bool StartMinimized
    {
        get => _settings.StartMinimized;
        set
        {
            _settings.StartMinimized = value;
            SaveSettings();
            OnPropertyChanged();
        }
    }

    public bool ParkOnLock
    {
        get => _settings.ParkOnLock;
        set
        {
            _settings.ParkOnLock = value;
            SaveSettings();
            OnPropertyChanged();
        }
    }

    public ThemeMode Theme
    {
        get => _settings.Theme;
        set
        {
            _settings.Theme = value;
            SaveSettings();
            OnPropertyChanged();
            ThemeManager.Apply(value);
        }
    }

    public int UpdateInterval
    {
        get => _settings.UpdateIntervalMs;
        set
        {
            _settings.UpdateIntervalMs = value;
            SaveSettings();
            OnPropertyChanged();
        }
    }

    /// <summary>Версия программы в формате истории версий (3.01, 3.02, ...).</summary>
    public string AppVersion =>
        Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "";

    // ------------------------------------------------------------------ Цикл опроса

    public void Start()
    {
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        SystemEvents.SessionSwitch += OnSessionSwitch;
        _loop = Task.Run(() => LoopAsync(_stop.Token));
    }

    private async Task LoopAsync(CancellationToken cancellation)
    {
        while (!cancellation.IsCancellationRequested)
        {
            int interval = _settings.UpdateIntervalMs;

            try
            {
                Step();
            }
            catch (Exception)
            {
                // Ошибка одного шага (счётчик, устройство) не должна останавливать программу.
            }

            try
            {
                await Task.Delay(interval, cancellation);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private void Step()
    {
        double left = _metrics.Read(MetricSource.Cpu);
        double right = _metrics.Read(MetricSource.Ram);

        double shownLeft = _override[0] ?? left;
        double shownRight = _override[1] ?? right;

        _ui.BeginInvoke(() =>
        {
            LeftValue = shownLeft;
            RightValue = shownRight;
        });

        if (_paused || !_device.EnsureConnected())
            return;

        if (_needsSetup)
        {
            _needsSetup = false;
            _device.Send(Protocol.Config(_settings.Smoothing, 3));
        }

        byte[] rgb = LightingEngine.Compute(_settings.Lighting, _settings.ColorRgb, _settings.LedGauge, [shownLeft, shownRight]);
        byte brightness = _settings.Lighting == LightingMode.Off ? (byte)0 : LightingEngine.Brightness(_settings.BrightnessPercent);

        _device.Send(Protocol.State(Protocol.PercentToByte(shownLeft), Protocol.PercentToByte(shownRight), brightness, rgb));
    }

    private void Park()
    {
        _device.Send(Protocol.Command(Protocol.Park));
    }

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Suspend)
        {
            _paused = true;
            Park();
        }
        else if (e.Mode == PowerModes.Resume && !IsFlashing)
        {
            _paused = false;
        }
    }

    private void OnSessionSwitch(object? sender, SessionSwitchEventArgs e)
    {
        if (!_settings.ParkOnLock || IsFlashing)
            return;

        if (e.Reason == SessionSwitchReason.SessionLock)
        {
            _paused = true;
            Park();
        }
        else if (e.Reason == SessionSwitchReason.SessionUnlock)
        {
            _paused = false;
        }
    }

    private void SaveSettings()
    {
        try
        {
            _settings.Save();
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    public void Dispose()
    {
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        SystemEvents.SessionSwitch -= OnSessionSwitch;

        _stop.Cancel();
        try
        {
            _loop?.Wait(1000);
        }
        catch (AggregateException)
        {
        }

        // Плавно увести стрелки в ноль при выходе из программы.
        Park();
        _device.Dispose();
        _metrics.Dispose();
    }
}
