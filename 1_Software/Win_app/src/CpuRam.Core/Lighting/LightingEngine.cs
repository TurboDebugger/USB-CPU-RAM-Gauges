using CpuRam.Core.Device;

namespace CpuRam.Core.Lighting;

public enum LightingMode
{
    Off,
    Static,
    ByLoad,
}

/// <summary>Расчёт цветов четырёх светодиодов подсветки.</summary>
public static class LightingEngine
{
    private static readonly Rgb Calm = new(0, 200, 90);
    private static readonly Rgb Busy = new(255, 170, 0);
    private static readonly Rgb Hot = new(255, 30, 20);

    /// <summary>Цвет по нагрузке: зелёный до 50 %, жёлтый к 75 %, красный от 95 %.</summary>
    public static Rgb LoadColor(double percent)
    {
        if (percent <= 50)
            return Calm;
        if (percent <= 75)
            return Rgb.Lerp(Calm, Busy, (percent - 50) / 25);
        return Rgb.Lerp(Busy, Hot, (percent - 75) / 20);
    }

    /// <summary>Яркость в процентах (0..100) -> байт с гамма-коррекцией, чтобы шаги слайдера были равномерны на глаз.</summary>
    public static byte Brightness(double percent)
    {
        double p = Math.Clamp(percent, 0, 100) / 100;
        return (byte)Math.Round(255 * Math.Pow(p, 2.2));
    }

    /// <param name="ledGauge">Для каждого светодиода: к какой стрелке он относится (0 или 1).</param>
    /// <param name="gaugePercent">Текущие значения стрелок в процентах.</param>
    public static byte[] Compute(LightingMode mode, Rgb staticColor, IReadOnlyList<int> ledGauge, IReadOnlyList<double> gaugePercent)
    {
        var rgb = new byte[Protocol.LedCount * 3];

        for (int led = 0; led < Protocol.LedCount; led++)
        {
            Rgb color = mode switch
            {
                LightingMode.Static => staticColor,
                LightingMode.ByLoad => LoadColor(gaugePercent[Math.Clamp(ledGauge[led], 0, gaugePercent.Count - 1)]),
                _ => default,
            };

            rgb[led * 3 + 0] = color.R;
            rgb[led * 3 + 1] = color.G;
            rgb[led * 3 + 2] = color.B;
        }

        return rgb;
    }
}
