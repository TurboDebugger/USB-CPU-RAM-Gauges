using System.Text.Json;
using System.Text.Json.Serialization;
using CpuRam.Core.Lighting;

namespace CpuRam.Core.Settings;

public enum MetricSource
{
    Cpu,
    Ram,
    Gpu,
}

public enum ThemeMode
{
    System,
    Dark,
    Light,
}

public sealed class AppSettings
{
    public MetricSource LeftGauge { get; set; } = MetricSource.Cpu;
    public MetricSource RightGauge { get; set; } = MetricSource.Ram;

    public LightingMode Lighting { get; set; } = LightingMode.Static;
    public string Color { get; set; } = "#00A8FF";
    public double BrightnessPercent { get; set; } = 60;

    /// <summary>Какой стрелке принадлежит каждый из 4 светодиодов (для режима «по нагрузке»).</summary>
    public int[] LedGauge { get; set; } = [0, 0, 1, 1];

    /// <summary>Сглаживание стрелок в прошивке: 0 — выкл, 1 — быстро, 2 — обычно, 3 — плавно.</summary>
    public int Smoothing { get; set; } = 2;

    public int UpdateIntervalMs { get; set; } = 200;
    public bool ParkOnLock { get; set; }
    public bool StartMinimized { get; set; } = true;
    public ThemeMode Theme { get; set; } = ThemeMode.System;

    /// <summary>Высота и положение окна (ширина фиксированная). null — по умолчанию, по центру экрана.</summary>
    public double? WindowHeight { get; set; }
    public double? WindowLeft { get; set; }
    public double? WindowTop { get; set; }

    [JsonIgnore]
    public Rgb ColorRgb
    {
        get => Rgb.TryParse(Color, out Rgb rgb) ? rgb : new Rgb(0, 168, 255);
        set => Color = value.ToHex();
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "USB CPU-RAM", "settings.json");

    public static AppSettings Load(string? path = null)
    {
        path ??= DefaultPath;
        try
        {
            if (File.Exists(path))
                return Normalize(JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), JsonOptions) ?? new AppSettings());
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            // Повреждённый файл настроек: начинаем с настроек по умолчанию.
        }

        return new AppSettings();
    }

    public void Save(string? path = null)
    {
        path ??= DefaultPath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(this, JsonOptions));
        File.Move(temp, path, overwrite: true);
    }

    private static AppSettings Normalize(AppSettings settings)
    {
        if (settings.LedGauge is not { Length: 4 })
            settings.LedGauge = [0, 0, 1, 1];

        settings.Smoothing = Math.Clamp(settings.Smoothing, 0, 3);
        settings.UpdateIntervalMs = Math.Clamp(settings.UpdateIntervalMs, 50, 2000);
        settings.BrightnessPercent = Math.Clamp(settings.BrightnessPercent, 0, 100);
        return settings;
    }
}
