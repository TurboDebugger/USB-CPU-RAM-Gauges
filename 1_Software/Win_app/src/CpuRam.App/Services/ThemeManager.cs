using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using CpuRam.Core.Settings;
using Microsoft.Win32;

namespace CpuRam.App.Services;

/// <summary>Светлая/тёмная тема: словари ресурсов и цвет заголовка окна.</summary>
public static class ThemeManager
{
    private static ThemeMode _mode = ThemeMode.System;

    public static bool IsDark { get; private set; } = true;

    public static void Initialize()
    {
        SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            if (e.Category == UserPreferenceCategory.General && _mode == ThemeMode.System)
                Application.Current.Dispatcher.BeginInvoke(() => Apply(ThemeMode.System));
        };
    }

    public static void Apply(ThemeMode mode)
    {
        _mode = mode;
        IsDark = mode switch
        {
            ThemeMode.Dark => true,
            ThemeMode.Light => false,
            _ => !SystemUsesLightTheme(),
        };

        var dictionaries = Application.Current.Resources.MergedDictionaries;
        var theme = new ResourceDictionary
        {
            Source = new Uri($"pack://application:,,,/Themes/{(IsDark ? "Dark" : "Light")}.xaml"),
        };

        // Словарь темы всегда первый, стили (Styles.xaml) идут после него.
        if (dictionaries.Count > 0)
            dictionaries[0] = theme;
        else
            dictionaries.Add(theme);

        foreach (Window window in Application.Current.Windows)
            ApplyTitleBar(window);
    }

    public static void ApplyTitleBar(Window window)
    {
        IntPtr handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero)
            return;

        int dark = IsDark ? 1 : 0;
        // DWMWA_USE_IMMERSIVE_DARK_MODE: 20 в Windows 10 20H1+ и Windows 11, 19 в ранних сборках.
        if (DwmSetWindowAttribute(handle, 20, ref dark, sizeof(int)) != 0)
            DwmSetWindowAttribute(handle, 19, ref dark, sizeof(int));
    }

    private static bool SystemUsesLightTheme()
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue("AppsUseLightTheme") is int value && value == 1;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}
