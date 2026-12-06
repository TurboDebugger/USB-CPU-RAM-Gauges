using System;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using CpuRam.App.Services;
using CpuRam.Core.Settings;

namespace CpuRam.App;

public partial class MainWindow : Window
{
    private readonly AppSettings _settings;
    private readonly DispatcherTimer _saveTimer;

    public MainWindow(AppSettings settings)
    {
        _settings = settings;
        InitializeComponent();
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);

        ApplySavedBounds();

        // Размер и положение сохраняются через секунду после того, как окно перестали двигать.
        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _saveTimer.Tick += (_, _) =>
        {
            _saveTimer.Stop();
            SaveBounds();
        };

        SizeChanged += (_, _) => ScheduleSave();
        LocationChanged += (_, _) => ScheduleSave();
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible)
                SaveBounds();
        };
    }

    private void ApplySavedBounds()
    {
        Rect work = SystemParameters.WorkArea;

        double height = _settings.WindowHeight ?? Height;
        Height = Math.Clamp(height, MinHeight, Math.Max(MinHeight, work.Height - 16));

        if (_settings.WindowLeft is double left && _settings.WindowTop is double top)
        {
            // Окно должно оказаться на видимом экране (монитор могли отключить).
            double screenLeft = SystemParameters.VirtualScreenLeft;
            double screenTop = SystemParameters.VirtualScreenTop;
            double screenRight = screenLeft + SystemParameters.VirtualScreenWidth;
            double screenBottom = screenTop + SystemParameters.VirtualScreenHeight;

            if (left >= screenLeft && left + 100 <= screenRight && top >= screenTop && top + 50 <= screenBottom)
            {
                WindowStartupLocation = WindowStartupLocation.Manual;
                Left = left;
                Top = top;
            }
        }
    }

    private void ScheduleSave()
    {
        if (!IsLoaded || WindowState != WindowState.Normal)
            return;

        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void SaveBounds()
    {
        if (WindowState != WindowState.Normal || !IsLoaded)
            return;

        _settings.WindowHeight = Math.Round(ActualHeight);
        _settings.WindowLeft = Math.Round(Left);
        _settings.WindowTop = Math.Round(Top);

        try
        {
            _settings.Save();
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
