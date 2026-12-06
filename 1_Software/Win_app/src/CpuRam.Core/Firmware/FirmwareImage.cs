namespace CpuRam.Core.Firmware;

/// <summary>Образ прошивки из Intel HEX, проверенный на совместимость с загрузчиком.</summary>
public sealed class FirmwareImage
{
    /// <summary>Начало загрузчика: прошивка не должна туда заходить.</summary>
    public const int BootloaderStart = 0x3000;

    public const int PageSize = 128;

    private FirmwareImage(byte[] data, int length, Version? version)
    {
        Data = data;
        Length = length;
        Version = version;
    }

    /// <summary>Содержимое флеша от адреса 0, незаполненные байты = 0xFF.</summary>
    public byte[] Data { get; }

    /// <summary>Длина до последнего записанного байта, округлённая до страницы.</summary>
    public int Length { get; }

    /// <summary>Версия из USB-дескриптора устройства в образе (bcdDevice), если удалось найти.</summary>
    public Version? Version { get; }

    public static FirmwareImage Load(string path) => Parse(File.ReadAllText(path));

    public static FirmwareImage Load(Stream stream)
    {
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd());
    }

    public static FirmwareImage Parse(string hex)
    {
        var data = new byte[BootloaderStart];
        Array.Fill(data, (byte)0xFF);

        int baseAddress = 0;
        int highest = -1;
        bool sawEnd = false;
        int lineNumber = 0;

        foreach (string rawLine in hex.Split('\n'))
        {
            lineNumber++;
            string line = rawLine.Trim();
            if (line.Length == 0)
                continue;

            if (line[0] != ':' || line.Length < 11 || line.Length % 2 == 0)
                throw new FormatException($"Строка {lineNumber}: это не Intel HEX");

            byte[] record = Convert.FromHexString(line.AsSpan(1));
            int count = record[0];
            if (record.Length != count + 5)
                throw new FormatException($"Строка {lineNumber}: неверная длина записи");

            byte checksum = 0;
            foreach (byte b in record)
                checksum += b;
            if (checksum != 0)
                throw new FormatException($"Строка {lineNumber}: неверная контрольная сумма");

            int offset = (record[1] << 8) | record[2];
            byte type = record[3];

            switch (type)
            {
                case 0x00:
                    for (int i = 0; i < count; i++)
                    {
                        int address = baseAddress + offset + i;
                        if (address >= BootloaderStart)
                            throw new FormatException(
                                $"Прошивка заходит в область загрузчика (адрес 0x{address:X4}). " +
                                "Это не прошивка приложения или в ней есть загрузчик.");

                        data[address] = record[4 + i];
                        highest = Math.Max(highest, address);
                    }
                    break;

                case 0x01:
                    sawEnd = true;
                    break;

                case 0x02:
                    baseAddress = ((record[4] << 8) | record[5]) << 4;
                    break;

                case 0x04:
                    baseAddress = ((record[4] << 8) | record[5]) << 16;
                    break;

                case 0x03:
                case 0x05:
                    break;

                default:
                    throw new FormatException($"Строка {lineNumber}: неизвестный тип записи {type:X2}");
            }

            if (sawEnd)
                break;
        }

        if (highest < 0)
            throw new FormatException("Файл прошивки пуст");

        int length = (highest / PageSize + 1) * PageSize;
        return new FirmwareImage(data, length, FindVersion(data, highest + 1));
    }

    /// <summary>
    /// Ищет USB device descriptor прошивки (12 01 .. .. 00 00 00 08 EB 03 FE 20)
    /// и берёт из него bcdDevice — так версия читается прямо из hex.
    /// </summary>
    private static Version? FindVersion(byte[] data, int length)
    {
        ReadOnlySpan<byte> tail = [0x00, 0x00, 0x00, 0x08, 0xEB, 0x03, 0xFE, 0x20];

        for (int i = 0; i + 14 <= length; i++)
        {
            if (data[i] == 0x12 && data[i + 1] == 0x01 && data.AsSpan(i + 4, tail.Length).SequenceEqual(tail))
            {
                // LUFA VERSION_BCD(major, minor, rev): старший байт = major, младший = minor << 4 | rev.
                int major = data[i + 13];
                int minor = data[i + 12] >> 4;
                return new Version(major, minor);
            }
        }

        return null;
    }
}
