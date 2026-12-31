using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using AudioDevSwitcher.Core.Models;
using AudioDevSwitcher.Core.Services;
using AudioDevSwitcher.Helpers;
using AudioDevSwitcher.ViewModels;

namespace AudioDevSwitcher;

public partial class App : Application
{
    private SingleInstanceGuard? _instanceGuard;
    private TrayIconHelper? _trayIcon;
    private MainWindow? _mainWindow;
    private IAudioDeviceService? _audioService;
    private ISettingsService? _settingsService;
    private GlobalHotkeyHelper? _hotkeys;
    private HwndSource? _hwndSource;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        bool minimizedArg = e.Args.Any(a => string.Equals(a, "--minimized", StringComparison.OrdinalIgnoreCase));

        _instanceGuard = new SingleInstanceGuard();
        if (!_instanceGuard.IsFirstInstance)
        {
            // --minimized means Windows launched this copy at login, not the user.
            if (!minimizedArg && !_instanceGuard.RequestShow())
                MessageBox.Show("The app is already running. Look for its icon in the system tray.", AudioDevSwitcher.MainWindow.AppName);

            Shutdown();
            return;
        }

        _settingsService = new SettingsService();
        _audioService = new AudioDeviceService();
        var viewModel = new MainViewModel(_audioService, _settingsService);

        _mainWindow = new MainWindow(viewModel);

        // Force HWND creation so global hotkeys can be registered even when
        // the window is launched hidden (--minimized / StartMinimized).
        var interop = new WindowInteropHelper(_mainWindow);
        interop.EnsureHandle();
        _hwndSource = HwndSource.FromHwnd(interop.Handle);

        _hotkeys = new GlobalHotkeyHelper();
        _hotkeys.CycleOutputRequested += () => CycleDevice(AudioDeviceType.Output);
        _hotkeys.CycleInputRequested += () => CycleDevice(AudioDeviceType.Input);
        _hotkeys.Register(interop.Handle);
        _hwndSource?.AddHook(_hotkeys.HookHandler);
        _mainWindow.ShowHotkeyHints(_hotkeys);

        _trayIcon = new TrayIconHelper(_audioService, _mainWindow, _hotkeys);
        _trayIcon.CycleOutputRequested += () => CycleDevice(AudioDeviceType.Output);
        _trayIcon.Initialize();

        _instanceGuard.OnShowRequested(() => Dispatcher.BeginInvoke(_trayIcon.ShowWindow));

        if (!_settingsService.Settings.StartMinimized && !minimizedArg)
            _mainWindow.Show();
    }

    /// <summary>
    /// Switches to the next device. Every way of cycling (hotkeys, tray click)
    /// comes through here; the window and tray tooltip then update themselves
    /// from the audio service's DefaultDeviceChanged event.
    /// </summary>
    private void CycleDevice(AudioDeviceType type)
    {
        AudioDevice? next;
        try
        {
            next = _audioService?.CycleDevice(type);
        }
        catch (COMException)
        {
            // A device vanished mid-cycle; the next press or click retries.
            return;
        }

        // The tone plays through the output device, so it only confirms output switches.
        if (next is not null && type == AudioDeviceType.Output && _settingsService?.Settings.PlayConfirmationTone == true)
            ConfirmationTonePlayer.PlayAsync();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_hwndSource is not null && _hotkeys is not null)
            _hwndSource.RemoveHook(_hotkeys.HookHandler);

        // Release the hotkeys before the instance guard: a copy launched while
        // this one is exiting must find them free.
        _hotkeys?.Dispose();
        _instanceGuard?.Dispose();
        _trayIcon?.Dispose();
        _audioService?.Dispose();
        base.OnExit(e);
    }
}
