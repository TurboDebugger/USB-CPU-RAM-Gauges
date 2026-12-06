using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using CpuRam.Core.Settings;

namespace CpuRam.App.Services;

/// <summary>
/// Загрузка CPU, RAM и GPU без драйверов и прав администратора.
/// CPU считается так же, как в Диспетчере задач Windows 10/11 (% Processor Utility).
/// </summary>
public sealed class MetricsProvider : IDisposable
{
    private readonly PerformanceCounter? _cpu;
    private List<PerformanceCounter> _gpu = new();
    private DateTime _gpuRefresh = DateTime.MinValue;

    public MetricsProvider()
    {
        try
        {
            _cpu = new PerformanceCounter("Processor Information", "% Processor Utility", "_Total", true);
            _cpu.NextValue();
        }
        catch (Exception)
        {
            _cpu?.Dispose();
            try
            {
                _cpu = new PerformanceCounter("Processor", "% Processor Time", "_Total", true);
                _cpu.NextValue();
            }
            catch (Exception)
            {
                _cpu = null;
            }
        }
    }

    public bool GpuAvailable => PerformanceCounterCategory.Exists("GPU Engine");

    public double Read(MetricSource source) => source switch
    {
        MetricSource.Cpu => Cpu(),
        MetricSource.Ram => Ram(),
        MetricSource.Gpu => Gpu(),
        _ => 0,
    };

    private double Cpu()
    {
        try
        {
            double value = _cpu?.NextValue() ?? 0;
            // % Processor Utility учитывает турбо-частоту и может быть больше 100.
            return Math.Clamp(value, 0, 100);
        }
        catch (Exception)
        {
            return 0;
        }
    }

    private static double Ram()
    {
        var status = new MemoryStatusEx();
        if (!GlobalMemoryStatusEx(status) || status.TotalPhys == 0)
            return 0;

        return (status.TotalPhys - status.AvailPhys) * 100.0 / status.TotalPhys;
    }

    /// <summary>Самый загруженный 3D-движок среди всех видеокарт (как в Диспетчере задач).</summary>
    private double Gpu()
    {
        try
        {
            if (DateTime.UtcNow - _gpuRefresh > TimeSpan.FromSeconds(10))
                RefreshGpuCounters();

            var perAdapter = new Dictionary<string, double>();
            foreach (PerformanceCounter counter in _gpu)
            {
                double value;
                try
                {
                    value = counter.NextValue();
                }
                catch (Exception)
                {
                    continue;
                }

                string adapter = AdapterOf(counter.InstanceName);
                perAdapter[adapter] = perAdapter.GetValueOrDefault(adapter) + value;
            }

            return perAdapter.Count == 0 ? 0 : Math.Clamp(perAdapter.Values.Max(), 0, 100);
        }
        catch (Exception)
        {
            return 0;
        }
    }

    private void RefreshGpuCounters()
    {
        _gpuRefresh = DateTime.UtcNow;
        foreach (PerformanceCounter counter in _gpu)
            counter.Dispose();
        _gpu = new List<PerformanceCounter>();

        if (!PerformanceCounterCategory.Exists("GPU Engine"))
            return;

        var category = new PerformanceCounterCategory("GPU Engine");
        foreach (string instance in category.GetInstanceNames().Where(n => n.EndsWith("engtype_3D", StringComparison.OrdinalIgnoreCase)))
        {
            var counter = new PerformanceCounter("GPU Engine", "Utilization Percentage", instance, true);
            counter.NextValue();
            _gpu.Add(counter);
        }
    }

    private static string AdapterOf(string instance)
    {
        int start = instance.IndexOf("luid_", StringComparison.OrdinalIgnoreCase);
        int end = start < 0 ? -1 : instance.IndexOf("_phys", start, StringComparison.OrdinalIgnoreCase);
        return start >= 0 && end > start ? instance[start..end] : "gpu";
    }

    public void Dispose()
    {
        _cpu?.Dispose();
        foreach (PerformanceCounter counter in _gpu)
            counter.Dispose();
    }

    [StructLayout(LayoutKind.Sequential)]
    private sealed class MemoryStatusEx
    {
        public uint Length = (uint)Marshal.SizeOf<MemoryStatusEx>();
        public uint MemoryLoad;
        public ulong TotalPhys;
        public ulong AvailPhys;
        public ulong TotalPageFile;
        public ulong AvailPageFile;
        public ulong TotalVirtual;
        public ulong AvailVirtual;
        public ulong AvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx([In, Out] MemoryStatusEx buffer);
}
