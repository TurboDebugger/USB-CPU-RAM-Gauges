namespace CpuRam.Core.Tests;

/// <summary>
/// Эмулятор загрузчика LUFA CDC (AVR109) для ATmega16U2: та же логика команд,
/// что в BootloaderCDC.c, включая запись страницы с предварительным стиранием.
/// </summary>
internal sealed class FakeLufaBootloader : Stream
{
    public const int FlashSize = 0x4000;
    public const int BootStart = 0x3000;
    private const int PageSize = 128;

    private readonly Queue<byte> _input = new();
    private readonly Queue<byte> _output = new();
    private int _address;

    public byte[] Flash { get; } = Enumerable.Repeat((byte)0xAA, FlashSize).ToArray();
    public bool Exited { get; private set; }
    public int PagesWritten { get; private set; }

    public override void Write(byte[] buffer, int offset, int count)
    {
        for (int i = 0; i < count; i++)
            _input.Enqueue(buffer[offset + i]);
        Process();
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        int n = 0;
        while (n < count && _output.Count > 0)
            buffer[offset + n++] = _output.Dequeue();
        return n;
    }

    private void Process()
    {
        while (_input.Count > 0)
        {
            byte command = _input.Peek();
            int needed = command switch
            {
                (byte)'A' => 3,
                (byte)'B' or (byte)'g' => 4,
                _ => 1,
            };

            if (command == (byte)'B' && _input.Count >= 3)
            {
                byte[] head = _input.Take(3).ToArray();
                needed = 4 + ((head[1] << 8) | head[2]);
            }

            if (_input.Count < needed)
                return;

            byte[] packet = new byte[needed];
            for (int i = 0; i < needed; i++)
                packet[i] = _input.Dequeue();

            Execute(packet);
        }
    }

    private void Execute(byte[] p)
    {
        switch ((char)p[0])
        {
            case (char)0x1B:
                break;
            case 'S':
                Reply("LUFACDC"u8.ToArray());
                break;
            case 's':
                Reply([0x89, 0x94, 0x1E]);
                break;
            case 'b':
                Reply([(byte)'Y', 0, PageSize]);
                break;
            case 'P':
            case 'L':
                Reply([(byte)'\r']);
                break;
            case 'e':
                Array.Fill(Flash, (byte)0xFF, 0, BootStart);
                Reply([(byte)'\r']);
                break;
            case 'A':
                _address = ((p[1] << 8) | p[2]) * 2;
                Reply([(byte)'\r']);
                break;
            case 'B':
            {
                int size = (p[1] << 8) | p[2];
                if (p[3] != 'F' || size > PageSize || _address % PageSize != 0 || _address >= BootStart)
                    throw new InvalidOperationException("Некорректная запись блока");

                Array.Fill(Flash, (byte)0xFF, _address, PageSize);
                Array.Copy(p, 4, Flash, _address, size);
                _address += size;
                PagesWritten++;
                Reply([(byte)'\r']);
                break;
            }
            case 'g':
            {
                int size = (p[1] << 8) | p[2];
                Reply(Flash.AsSpan(_address, size).ToArray());
                _address += size;
                break;
            }
            case 'E':
                Exited = true;
                Reply([(byte)'\r']);
                break;
            default:
                Reply([(byte)'?']);
                break;
        }
    }

    private void Reply(byte[] data)
    {
        foreach (byte b in data)
            _output.Enqueue(b);
    }

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
}
