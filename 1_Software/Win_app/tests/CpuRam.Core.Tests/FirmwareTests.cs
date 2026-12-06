using CpuRam.Core.Firmware;

namespace CpuRam.Core.Tests;

public class FirmwareTests
{
    private static string BundledHex => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "firmware.hex"));

    [Fact]
    public void BundledFirmwareParsesAndHasVersion()
    {
        var image = FirmwareImage.Parse(BundledHex);

        Assert.True(image.Length > 1024);
        Assert.True(image.Length <= FirmwareImage.BootloaderStart);
        Assert.Equal(new Version(3, 0), image.Version);
    }

    [Fact]
    public void ProgrammerWritesAndVerifiesBundledFirmware()
    {
        var image = FirmwareImage.Parse(BundledHex);
        var bootloader = new FakeLufaBootloader();
        var stages = new List<string>();

        new Avr109Programmer(bootloader).Program(image, new SyncProgress(p => stages.Add(p.Stage)));

        Assert.True(bootloader.Exited);
        Assert.Equal(image.Data.AsSpan(0, image.Length).ToArray(), bootloader.Flash.AsSpan(0, image.Length).ToArray());
        Assert.All(bootloader.Flash.AsSpan(image.Length, FakeLufaBootloader.BootStart - image.Length).ToArray(), b => Assert.Equal(0xFF, b));
        Assert.Equal(0xAA, bootloader.Flash[FakeLufaBootloader.BootStart]);
        Assert.Contains("Проверка", stages);
        Assert.Equal("Готово", stages[^1]);
    }

    [Fact]
    public void EmptyPagesAreSkipped()
    {
        string hex = ":020000000C94";
        hex += ((-(0x02 + 0x0C + 0x94)) & 0xFF).ToString("X2") + "\n";
        hex += ":02020000ABCD" + ((-(0x02 + 0x02 + 0xAB + 0xCD)) & 0xFF).ToString("X2") + "\n:00000001FF\n";

        var image = FirmwareImage.Parse(hex);
        var bootloader = new FakeLufaBootloader();
        new Avr109Programmer(bootloader).Program(image);

        Assert.Equal(640, image.Length);
        Assert.Equal(2, bootloader.PagesWritten);
        Assert.Equal(0xAB, bootloader.Flash[0x200]);
    }

    [Fact]
    public void HexWithBootloaderIsRejected()
    {
        var ex = Assert.Throws<FormatException>(() => FirmwareImage.Parse(":0130000000CF\n:00000001FF\n"));
        Assert.Contains("загрузчика", ex.Message);
    }

    [Fact]
    public void CorruptedChecksumIsRejected()
    {
        Assert.Throws<FormatException>(() => FirmwareImage.Parse(":0100000000FE\n:00000001FF\n"));
    }

    private sealed class SyncProgress(Action<FlashProgress> action) : IProgress<FlashProgress>
    {
        public void Report(FlashProgress value) => action(value);
    }
}
