using System;
using Microsoft.Win32;

namespace CpuRam.App.Services;

/// <summary>Автозапуск через HKCU\...\Run: без прав администратора и без планировщика.</summary>
public static class Autostart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "USB CPU-RAM";

    public static bool IsEnabled
    {
        get
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(ValueName) is string;
        }
    }

    public static void Set(bool enabled)
    {
        using RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled)
            key.SetValue(ValueName, $"\"{Environment.ProcessPath}\" --minimized");
        else
            key.DeleteValue(ValueName, throwOnMissingValue: false);
    }

    /// <summary>Если программу перенесли в другую папку, обновить путь в автозапуске.</summary>
    public static void Refresh()
    {
        if (IsEnabled)
            Set(true);
    }
}
