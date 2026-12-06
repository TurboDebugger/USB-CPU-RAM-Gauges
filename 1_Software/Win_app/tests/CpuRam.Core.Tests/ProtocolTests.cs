using CpuRam.Core.Device;
using CpuRam.Core.Lighting;

namespace CpuRam.Core.Tests;

public class ProtocolTests
{
    [Fact]
    public void StateReportLayoutMatchesFirmware()
    {
        byte[] rgb = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12];
        byte[] report = Protocol.State(200, 100, 50, rgb);

        Assert.Equal(Protocol.ReportSize, report.Length);
        Assert.Equal(new byte[] { 0x01, 200, 100, 50, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12 }, report);
    }

    [Fact]
    public void BootloaderRequestCarriesMagic()
    {
        Assert.Equal(new byte[] { 0x7F, (byte)'B', (byte)'O', (byte)'O', (byte)'T', 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 },
            Protocol.BootloaderRequest());
    }

    [Fact]
    public void InfoIsParsed()
    {
        byte[] reply = [0x02, 3, 3, 0, 0x03, 2, 3, 0, 0, 0, 0, 0, 0, 0, 0, 0];
        var info = DeviceInfo.Parse(reply);

        Assert.Equal(new Version(3, 0), info.FirmwareVersion);
        Assert.True(info.CanEnterBootloader);
        Assert.True(info.SettingsSaved);
        Assert.Equal(2, info.Smoothing);
        Assert.Equal(3, info.TimeoutSeconds);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(50, 128)]
    [InlineData(100, 255)]
    [InlineData(140, 255)]
    public void PercentMapsToByte(double percent, byte expected) => Assert.Equal(expected, Protocol.PercentToByte(percent));

    [Fact]
    public void ByLoadLightingFollowsEachGauge()
    {
        byte[] rgb = LightingEngine.Compute(LightingMode.ByLoad, default, [0, 0, 1, 1], [10, 100]);

        Assert.Equal(new byte[] { 0, 200, 90 }, rgb[..3]);
        Assert.Equal(new byte[] { 255, 30, 20 }, rgb[9..12]);
    }

    [Fact]
    public void OffLightingIsBlack() =>
        Assert.All(LightingEngine.Compute(LightingMode.Off, new Rgb(255, 255, 255), [0, 0, 1, 1], [50, 50]), b => Assert.Equal(0, b));

    [Fact]
    public void HueAndHexRoundTrip()
    {
        Assert.Equal(new Rgb(255, 0, 0), Rgb.FromHue(0));
        Assert.Equal(new Rgb(0, 0, 255), Rgb.FromHue(240));
        Assert.True(Rgb.TryParse("#00a8ff", out Rgb c));
        Assert.Equal("#00A8FF", c.ToHex());
    }
}
