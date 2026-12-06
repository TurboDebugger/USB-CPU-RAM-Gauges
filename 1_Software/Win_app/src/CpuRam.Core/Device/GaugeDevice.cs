using HidSharp;

namespace CpuRam.Core.Device;

public enum DeviceStatus
{
    /// <summary>Устройство не найдено.</summary>
    Disconnected,

    /// <summary>Подключено, прошивка 3.x.</summary>
    Connected,

    /// <summary>Найдено устройство со старой прошивкой v2: нужно обновление.</summary>
    LegacyFirmware,

    /// <summary>Устройство в режиме загрузчика (COM-порт), идёт прошивка.</summary>
    Bootloader,
}

/// <summary>
/// Связь с устройством через штатный HID-драйвер ОС (без libusb и без COM-порта).
/// Потокобезопасен: все операции с потоком под одной блокировкой.
/// </summary>
public sealed class GaugeDevice : IDisposable
{
    private readonly object _sync = new();
    private HidStream? _stream;
    private DeviceStatus _status = DeviceStatus.Disconnected;
    private volatile bool _scanRequested = true;
    private DateTime _lastScan = DateTime.MinValue;

    public GaugeDevice()
    {
        DeviceList.Local.Changed += (_, _) => _scanRequested = true;
    }

    public DeviceStatus Status => _status;

    public DeviceInfo? Info { get; private set; }

    /// <summary>Серийный номер из USB-дескриптора (уникален для каждого ATmega16U2).</summary>
    public string? SerialNumber { get; private set; }

    public event EventHandler? StatusChanged;

    /// <summary>
    /// Найти и открыть устройство, если оно ещё не открыто. Дёшево вызывать часто:
    /// реальный поиск идёт только после изменения списка USB-устройств.
    /// </summary>
    public bool EnsureConnected()
    {
        lock (_sync)
        {
            if (_stream != null)
                return true;

            if (_status == DeviceStatus.Bootloader)
                return false;

            // Событие изменения списка USB приходит не всегда (например, после сна),
            // поэтому раз в 3 секунды ищем устройство и без него.
            if (!_scanRequested && DateTime.UtcNow - _lastScan < TimeSpan.FromSeconds(3))
                return false;

            _scanRequested = false;
            _lastScan = DateTime.UtcNow;

            var device = DeviceList.Local.GetHidDevices(Protocol.VendorId, Protocol.ProductId)
                .FirstOrDefault(d => SafeMaxOutputLength(d) >= Protocol.ReportSize + 1);

            if (device == null)
            {
                bool legacy = DeviceList.Local.GetHidDevices(Protocol.VendorId, Protocol.LegacyProductId).Any();
                SetStatus(legacy ? DeviceStatus.LegacyFirmware : DeviceStatus.Disconnected);
                return false;
            }

            if (!device.TryOpen(out HidStream stream))
            {
                SetStatus(DeviceStatus.Disconnected);
                return false;
            }

            stream.ReadTimeout = 500;
            stream.WriteTimeout = 500;
            _stream = stream;
            SerialNumber = SafeSerial(device);

            Info = QueryInfoLocked();
            if (Info == null)
            {
                CloseLocked();
                SetStatus(DeviceStatus.Disconnected);
                return false;
            }

            SetStatus(DeviceStatus.Connected);
            return true;
        }
    }

    /// <summary>Отправить команду без ответа. При ошибке связь закрывается.</summary>
    public bool Send(byte[] report)
    {
        lock (_sync)
        {
            if (_stream == null)
                return false;

            try
            {
                _stream.Write(WithReportId(report));
                return true;
            }
            catch (Exception ex) when (ex is IOException or TimeoutException or ObjectDisposedException)
            {
                CloseLocked();
                SetStatus(DeviceStatus.Disconnected);
                _scanRequested = true;
                return false;
            }
        }
    }

    /// <summary>Отправить команду и дождаться ответа с тем же кодом.</summary>
    public byte[]? Request(byte[] report, int timeoutMs = 500)
    {
        lock (_sync)
        {
            if (_stream == null)
                return null;

            return RequestLocked(report, timeoutMs);
        }
    }

    public DeviceInfo? RefreshInfo()
    {
        lock (_sync)
        {
            if (_stream == null)
                return null;

            Info = QueryInfoLocked() ?? Info;
            return Info;
        }
    }

    public byte[]? ReadCalibration(int gauge)
    {
        byte[]? reply = Request(Protocol.Command(Protocol.GetCalibration, (byte)gauge));
        if (reply == null || reply[1] != gauge)
            return null;

        return reply.AsSpan(2, Protocol.CalibrationPoints).ToArray();
    }

    public bool SaveToEeprom() => Request(Protocol.Command(Protocol.Save), 1000) is { } reply && reply[1] == 1;

    /// <summary>
    /// Попросить прошивку перейти в загрузчик. Возвращает false, если прошивка
    /// не умеет этого (тогда нужна кнопка сброса).
    /// </summary>
    public bool RequestBootloader()
    {
        lock (_sync)
        {
            if (_stream == null || Info is not { CanEnterBootloader: true })
                return false;

            try
            {
                _stream.Write(WithReportId(Protocol.BootloaderRequest()));
            }
            catch (Exception ex) when (ex is IOException or TimeoutException)
            {
                // Устройство могло отключиться раньше, чем завершилась запись: это нормально.
            }

            CloseLocked();
            SetStatus(DeviceStatus.Bootloader);
            return true;
        }
    }

    /// <summary>Режим прошивки: не искать HID-устройство, пока не будет вызван <see cref="EndBootloaderMode"/>.</summary>
    public void BeginBootloaderMode()
    {
        lock (_sync)
        {
            CloseLocked();
            SetStatus(DeviceStatus.Bootloader);
        }
    }

    public void EndBootloaderMode()
    {
        lock (_sync)
        {
            _scanRequested = true;
            SetStatus(DeviceStatus.Disconnected);
        }
    }

    public void Dispose()
    {
        lock (_sync)
            CloseLocked();
    }

    private DeviceInfo? QueryInfoLocked()
    {
        byte[]? reply = RequestLocked(Protocol.Command(Protocol.GetInfo), 500);
        if (reply == null)
            return null;

        try
        {
            return DeviceInfo.Parse(reply);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private byte[]? RequestLocked(byte[] report, int timeoutMs)
    {
        var stream = _stream!;
        var buffer = new byte[Protocol.ReportSize + 1];

        try
        {
            stream.Write(WithReportId(report));

            var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            while (DateTime.UtcNow < deadline)
            {
                stream.ReadTimeout = Math.Max(1, (int)(deadline - DateTime.UtcNow).TotalMilliseconds);
                int count = stream.Read(buffer, 0, buffer.Length);

                // buffer[0] — номер отчёта (0), дальше данные.
                if (count > 1 && buffer[1] == report[0])
                    return buffer.AsSpan(1, Protocol.ReportSize).ToArray();
            }
        }
        catch (TimeoutException)
        {
            return null;
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            CloseLocked();
            SetStatus(DeviceStatus.Disconnected);
            _scanRequested = true;
        }

        return null;
    }

    private void CloseLocked()
    {
        _stream?.Dispose();
        _stream = null;
    }

    private void SetStatus(DeviceStatus status)
    {
        if (_status == status)
            return;

        _status = status;
        if (status != DeviceStatus.Connected)
            Info = null;

        StatusChanged?.Invoke(this, EventArgs.Empty);
    }

    private static byte[] WithReportId(byte[] report)
    {
        var data = new byte[Protocol.ReportSize + 1];
        report.AsSpan(0, Math.Min(report.Length, Protocol.ReportSize)).CopyTo(data.AsSpan(1));
        return data;
    }

    private static int SafeMaxOutputLength(HidDevice device)
    {
        try
        {
            return device.GetMaxOutputReportLength();
        }
        catch (Exception)
        {
            return 0;
        }
    }

    private static string? SafeSerial(HidDevice device)
    {
        try
        {
            return device.GetSerialNumber();
        }
        catch (Exception)
        {
            return null;
        }
    }
}
