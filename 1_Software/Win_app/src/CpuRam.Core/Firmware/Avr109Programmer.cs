using System.Text;

namespace CpuRam.Core.Firmware;

public sealed record FlashProgress(string Stage, double Fraction);

/// <summary>
/// Прошивка через загрузчик LUFA CDC (протокол AVR109 / «butterfly», как у avrdude -c avr109).
/// Работает с любым потоком, поэтому тестируется без железа.
/// </summary>
public sealed class Avr109Programmer
{
    /// <summary>Сигнатура ATmega16U2 в порядке, в котором её отдаёт команда 's'.</summary>
    private static readonly byte[] ExpectedSignature = [0x89, 0x94, 0x1E];

    private readonly Stream _port;

    public Avr109Programmer(Stream port)
    {
        _port = port;
    }

    public void Program(FirmwareImage image, IProgress<FlashProgress>? progress = null, CancellationToken cancellation = default)
    {
        progress?.Report(new FlashProgress("Проверка загрузчика", 0));

        // Сбросить возможный «хвост» прошлой сессии.
        Write((byte)0x1B);
        Thread.Sleep(50);
        Drain();

        Write((byte)'S');
        string id = Encoding.ASCII.GetString(ReadExact(7));
        if (!id.StartsWith("LUFA", StringComparison.Ordinal) && !id.StartsWith("CATERIN", StringComparison.Ordinal))
            throw new InvalidOperationException($"Неизвестный загрузчик: «{id}»");

        Write((byte)'s');
        byte[] signature = ReadExact(3);
        if (!signature.AsSpan().SequenceEqual(ExpectedSignature))
            throw new InvalidOperationException(
                $"Это не ATmega16U2 (сигнатура {signature[2]:X2} {signature[1]:X2} {signature[0]:X2})");

        Write((byte)'b');
        byte[] block = ReadExact(3);
        if (block[0] != (byte)'Y')
            throw new InvalidOperationException("Загрузчик не поддерживает блочную запись");

        int blockSize = (block[1] << 8) | block[2];
        if (blockSize < FirmwareImage.PageSize)
            throw new InvalidOperationException($"Неожиданный размер блока загрузчика: {blockSize}");

        Command('P');

        progress?.Report(new FlashProgress("Стирание", 0));
        Command('e', timeoutMs: 5000);

        int pages = image.Length / FirmwareImage.PageSize;
        for (int page = 0; page < pages; page++)
        {
            cancellation.ThrowIfCancellationRequested();

            int address = page * FirmwareImage.PageSize;
            var data = image.Data.AsSpan(address, FirmwareImage.PageSize);

            // После стирания флеш и так 0xFF: пустые страницы не пишем.
            if (!data.ContainsAnyExcept((byte)0xFF))
                continue;

            SetAddress(address);

            var packet = new byte[4 + FirmwareImage.PageSize];
            packet[0] = (byte)'B';
            packet[1] = (byte)(FirmwareImage.PageSize >> 8);
            packet[2] = (byte)(FirmwareImage.PageSize & 0xFF);
            packet[3] = (byte)'F';
            data.CopyTo(packet.AsSpan(4));
            _port.Write(packet);
            ExpectCarriageReturn(2000);

            progress?.Report(new FlashProgress("Запись", (page + 1) / (double)pages));
        }

        for (int page = 0; page < pages; page++)
        {
            cancellation.ThrowIfCancellationRequested();

            int address = page * FirmwareImage.PageSize;
            SetAddress(address);

            _port.Write([(byte)'g', (byte)(FirmwareImage.PageSize >> 8), (byte)(FirmwareImage.PageSize & 0xFF), (byte)'F']);
            byte[] actual = ReadExact(FirmwareImage.PageSize, 2000);

            if (!actual.AsSpan().SequenceEqual(image.Data.AsSpan(address, FirmwareImage.PageSize)))
                throw new InvalidOperationException($"Проверка не прошла: страница 0x{address:X4} отличается");

            progress?.Report(new FlashProgress("Проверка", (page + 1) / (double)pages));
        }

        Command('L');

        // Выход из загрузчика: устройство перезагрузится в новую прошивку.
        Write((byte)'E');
        try
        {
            ExpectCarriageReturn(1000);
        }
        catch (Exception ex) when (ex is TimeoutException or IOException)
        {
            // Порт может исчезнуть раньше, чем придёт ответ.
        }

        progress?.Report(new FlashProgress("Готово", 1));
    }

    private void SetAddress(int byteAddress)
    {
        int word = byteAddress / 2;
        _port.Write([(byte)'A', (byte)(word >> 8), (byte)(word & 0xFF)]);
        ExpectCarriageReturn(1000);
    }

    private void Command(char command, int timeoutMs = 1000)
    {
        Write((byte)command);
        ExpectCarriageReturn(timeoutMs);
    }

    private void Write(byte value) => _port.Write([value]);

    private void ExpectCarriageReturn(int timeoutMs)
    {
        byte reply = ReadExact(1, timeoutMs)[0];
        if (reply != (byte)'\r')
            throw new InvalidOperationException($"Загрузчик ответил 0x{reply:X2} вместо подтверждения");
    }

    private byte[] ReadExact(int count, int timeoutMs = 1000)
    {
        var buffer = new byte[count];
        int offset = 0;
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);

        while (offset < count)
        {
            if (DateTime.UtcNow > deadline)
                throw new TimeoutException("Загрузчик не отвечает");

            int read;
            try
            {
                read = _port.Read(buffer, offset, count - offset);
            }
            catch (TimeoutException)
            {
                continue;
            }

            if (read == 0)
                Thread.Sleep(1);

            offset += read;
        }

        return buffer;
    }

    private void Drain()
    {
        if (_port is { CanSeek: false } && _port.CanTimeout)
        {
            int saved = _port.ReadTimeout;
            _port.ReadTimeout = 20;
            var buffer = new byte[64];
            try
            {
                while (_port.Read(buffer, 0, buffer.Length) > 0)
                {
                }
            }
            catch (TimeoutException)
            {
            }
            finally
            {
                _port.ReadTimeout = saved;
            }
        }
    }
}
