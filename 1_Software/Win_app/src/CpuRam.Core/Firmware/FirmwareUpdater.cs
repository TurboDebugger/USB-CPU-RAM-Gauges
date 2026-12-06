using CpuRam.Core.Device;

namespace CpuRam.Core.Firmware;

/// <summary>Платформенная часть: поиск COM-порта загрузчика и его открытие.</summary>
public interface IBootloaderPort
{
    /// <summary>Имя COM-порта загрузчика (VID 03EB PID 204A) или null.</summary>
    string? Find();

    Stream Open(string portName);
}

/// <summary>
/// Обновление прошивки целиком: перевод в загрузчик, поиск порта, запись, ожидание перезапуска.
/// </summary>
public sealed class FirmwareUpdater
{
    private readonly GaugeDevice _device;
    private readonly IBootloaderPort _port;

    public FirmwareUpdater(GaugeDevice device, IBootloaderPort port)
    {
        _device = device;
        _port = port;
    }

    /// <summary>Сообщение для пользователя, когда нужно нажать кнопку сброса.</summary>
    public event EventHandler? ResetButtonRequired;

    public async Task UpdateAsync(FirmwareImage image, IProgress<FlashProgress> progress, CancellationToken cancellation)
    {
        progress.Report(new FlashProgress("Переход в режим прошивки", 0));

        string? portName = _port.Find();

        if (portName == null)
        {
            bool requested = _device.RequestBootloader();
            if (!requested)
                _device.BeginBootloaderMode();

            if (requested)
                portName = await WaitForPortAsync(TimeSpan.FromSeconds(10), cancellation);

            if (portName == null)
            {
                ResetButtonRequired?.Invoke(this, EventArgs.Empty);
                progress.Report(new FlashProgress("Нажмите кнопку сброса на устройстве", 0));
                portName = await WaitForPortAsync(TimeSpan.FromSeconds(60), cancellation);
            }
        }
        else
        {
            _device.BeginBootloaderMode();
        }

        try
        {
            if (portName == null)
                throw new TimeoutException("Загрузчик не появился. Проверьте кабель и попробуйте ещё раз.");

            // Windows нужно немного времени, чтобы настроить новый COM-порт.
            await Task.Delay(700, cancellation);

            await Task.Run(() =>
            {
                using Stream stream = _port.Open(portName);
                new Avr109Programmer(stream).Program(image, progress, cancellation);
            }, cancellation);
        }
        finally
        {
            _device.EndBootloaderMode();
        }

        progress.Report(new FlashProgress("Перезапуск устройства", 1));

        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (DateTime.UtcNow < deadline)
        {
            cancellation.ThrowIfCancellationRequested();
            if (await Task.Run(_device.EnsureConnected, cancellation))
                return;
            await Task.Delay(300, cancellation);
        }

        throw new TimeoutException("Прошивка записана, но устройство не подключилось после перезапуска.");
    }

    private async Task<string?> WaitForPortAsync(TimeSpan timeout, CancellationToken cancellation)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            string? port = _port.Find();
            if (port != null)
                return port;
            await Task.Delay(250, cancellation);
        }
        return null;
    }
}
