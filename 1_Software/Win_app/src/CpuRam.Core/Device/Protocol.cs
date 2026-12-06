namespace CpuRam.Core.Device;

/// <summary>
/// Протокол обмена с устройством. Повторяет firmware/include/protocol.h.
/// Все отчёты длиной <see cref="ReportSize"/> байт, байт 0 — код команды.
/// </summary>
public static class Protocol
{
    public const ushort VendorId = 0x03EB;
    public const ushort ProductId = 0x20FE;

    /// <summary>PID старой прошивки v2 (работала через драйвер libusb).</summary>
    public const ushort LegacyProductId = 0x20FF;

    public const ushort BootloaderVendorId = 0x03EB;
    public const ushort BootloaderProductId = 0x204A;

    public const int Version = 3;
    public const int ReportSize = 16;
    public const int CalibrationPoints = 11;
    public const int GaugeCount = 2;
    public const int LedCount = 4;

    public const byte SetState = 0x01;
    public const byte GetInfo = 0x02;
    public const byte SetConfig = 0x03;
    public const byte SetCalibration = 0x04;
    public const byte GetCalibration = 0x05;
    public const byte Save = 0x06;
    public const byte ResetCalibration = 0x07;
    public const byte Park = 0x7E;
    public const byte EnterBootloader = 0x7F;

    public const byte FlagBootloaderJump = 1 << 0;
    public const byte FlagSettingsSaved = 1 << 1;

    public static byte[] Command(byte command, params byte[] payload)
    {
        if (payload.Length > ReportSize - 1)
            throw new ArgumentException("Слишком длинная команда", nameof(payload));

        var report = new byte[ReportSize];
        report[0] = command;
        payload.CopyTo(report, 1);
        return report;
    }

    /// <param name="cpu">Значение стрелки CPU 0..255.</param>
    /// <param name="ram">Значение стрелки RAM 0..255.</param>
    /// <param name="brightness">Яркость 0..255.</param>
    /// <param name="rgb">Цвета светодиодов: <see cref="LedCount"/> троек R, G, B.</param>
    public static byte[] State(byte cpu, byte ram, byte brightness, ReadOnlySpan<byte> rgb)
    {
        if (rgb.Length != LedCount * 3)
            throw new ArgumentException("Нужно 4 цвета по 3 байта", nameof(rgb));

        var report = new byte[ReportSize];
        report[0] = SetState;
        report[1] = cpu;
        report[2] = ram;
        report[3] = brightness;
        rgb.CopyTo(report.AsSpan(4));
        return report;
    }

    public static byte[] Config(int smoothing, int timeoutSeconds) =>
        Command(SetConfig, (byte)Math.Clamp(smoothing, 0, 3), (byte)Math.Clamp(timeoutSeconds, 1, 60));

    public static byte[] Calibration(int gauge, ReadOnlySpan<byte> points)
    {
        if (points.Length != CalibrationPoints)
            throw new ArgumentException("Нужно 11 точек калибровки", nameof(points));

        var report = new byte[ReportSize];
        report[0] = SetCalibration;
        report[1] = (byte)gauge;
        points.CopyTo(report.AsSpan(2));
        return report;
    }

    public static byte[] BootloaderRequest() => Command(EnterBootloader, (byte)'B', (byte)'O', (byte)'O', (byte)'T');

    /// <summary>Значение в процентах 0..100 -> байт 0..255.</summary>
    public static byte PercentToByte(double percent) =>
        (byte)Math.Round(Math.Clamp(percent, 0, 100) * 255 / 100, MidpointRounding.AwayFromZero);
}

public sealed record DeviceInfo(
    int ProtocolVersion,
    int FirmwareMajor,
    int FirmwareMinor,
    bool CanEnterBootloader,
    bool SettingsSaved,
    int Smoothing,
    int TimeoutSeconds)
{
    public Version FirmwareVersion => new(FirmwareMajor, FirmwareMinor);

    public static DeviceInfo Parse(ReadOnlySpan<byte> report)
    {
        if (report.Length < 7 || report[0] != Protocol.GetInfo)
            throw new FormatException("Это не ответ GET_INFO");

        return new DeviceInfo(
            report[1],
            report[2],
            report[3],
            (report[4] & Protocol.FlagBootloaderJump) != 0,
            (report[4] & Protocol.FlagSettingsSaved) != 0,
            report[5],
            report[6]);
    }
}
