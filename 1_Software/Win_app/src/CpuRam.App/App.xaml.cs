using System;
using System.Linq;
using System.Threading;
using System.Windows;
using CpuRam.App.Services;
using CpuRam.App.ViewModels;
using CpuRam.Core.Settings;
using Forms = System.Windows.Forms;

namespace CpuRam.App;

public partial class App : Application
{
    private const string MutexName = @"Local\USB-CPU-RAM";
    private const string ShowEventName = @"Local\USB-CPU-RAM-Show";

    private Mutex? _mutex;
    private EventWaitHandle? _showEvent;
    private Forms.NotifyIcon? _tray;
    private MainViewModel? _viewModel;
    private MainWindow? _window;
    private bool _trayHintShown;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Второй запуск просто показывает уже открытую программу.
        _mutex = new Mutex(true, MutexName, out bool first);
        if (!first)
        {
            try
            {
                EventWaitHandle.OpenExisting(ShowEventName).Set();
            }
            catch (WaitHandleCannotBeOpenedException)
            {
            }

            Shutdown();
            return;
        }

        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        var listener = new Thread(() =>
        {
            while (_showEvent.WaitOne())
                Dispatcher.BeginInvoke(ShowWindow);
        })
        { IsBackground = true };
        listener.Start();

        AppSettings settings = AppSettings.Load();
        ThemeManager.Initialize();
        ThemeManager.Apply(settings.Theme);
        Autostart.Refresh();

        _viewModel = new MainViewModel(settings);
        _window = new MainWindow(settings) { DataContext = _viewModel };
        _window.Closing += (_, args) =>
        {
            if (_exiting)
                return;

            // Крестик сворачивает в трей, программа продолжает работать.
            args.Cancel = true;
            _window.Hide();
            ShowTrayHintOnce();
        };

        CreateTray();
        _viewModel.Start();

        // --minimized передаёт только автозапуск; ручной запуск всегда показывает окно.
        bool minimized = e.Args.Contains("--minimized") && settings.StartMinimized;
        if (!minimized)
            ShowWindow();
    }

    private bool _exiting;

    private void CreateTray()
    {
        var iconStream = GetResourceStream(new Uri("pack://application:,,,/Assets/app.ico"))!.Stream;

        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Открыть", null, (_, _) => ShowWindow());
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Выход", null, (_, _) => ExitApplication());

        _tray = new Forms.NotifyIcon
        {
            Icon = new System.Drawing.Icon(iconStream),
            Text = "USB CPU-RAM",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _tray.MouseClick += (_, args) =>
        {
            if (args.Button == Forms.MouseButtons.Left)
                ShowWindow();
        };
    }

    private void ShowTrayHintOnce()
    {
        if (_trayHintShown || _tray == null)
            return;

        _trayHintShown = true;
        _tray.ShowBalloonTip(3000, "USB CPU-RAM работает в фоне",
            "Стрелки продолжают показывать загрузку. Открыть программу можно значком в трее.", Forms.ToolTipIcon.None);
    }

    private void ShowWindow()
    {
        if (_window == null)
            return;

        _window.Show();
        if (_window.WindowState == WindowState.Minimized)
            _window.WindowState = WindowState.Normal;
        _window.Activate();
    }

    private void ExitApplication()
    {
        _exiting = true;
        _window?.Close();
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _viewModel?.Dispose();

        if (_tray != null)
        {
            _tray.Visible = false;
            _tray.Dispose();
        }

        _showEvent?.Dispose();
        _mutex?.Dispose();
        base.OnExit(e);
    }
}
