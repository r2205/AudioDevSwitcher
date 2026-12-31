using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using AudioDevSwitcher.Core.Models;
using AudioDevSwitcher.Core.Services;
using CommunityToolkit.Mvvm.Input;
using H.NotifyIcon;
using H.NotifyIcon.Core;

namespace AudioDevSwitcher.Helpers;

/// <summary>
/// Manages the system tray icon and its context menu for quick device switching.
/// Left-click cycles the output device. Right-click shows a menu with "Open" and "Exit".
/// </summary>
public sealed class TrayIconHelper : IDisposable
{
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr handle);

    private readonly IAudioDeviceService _audioService;
    private readonly Window _mainWindow;
    private readonly GlobalHotkeyHelper _hotkeys;
    private TaskbarIcon? _trayIcon;
    private Icon? _icon;
    private IntPtr _iconHandle;

    /// <summary>Raised when the user left-clicks the tray icon.</summary>
    public event Action? CycleOutputRequested;

    /// <param name="hotkeys">Must already have had <see cref="GlobalHotkeyHelper.Register"/> called.</param>
    public TrayIconHelper(IAudioDeviceService audioService, Window mainWindow, GlobalHotkeyHelper hotkeys)
    {
        _audioService = audioService;
        _mainWindow = mainWindow;
        _hotkeys = hotkeys;
    }

    public void Initialize()
    {
        var showItem = new MenuItem { Header = "Open" };
        showItem.Click += (_, _) => ShowWindow();

        var exitItem = new MenuItem { Header = "Exit" };
        exitItem.Click += (_, _) => Application.Current.Shutdown();

        var contextMenu = new ContextMenu();
        contextMenu.Items.Add(showItem);
        contextMenu.Items.Add(new Separator());
        contextMenu.Items.Add(exitItem);

        _icon = CreateSpeakerIcon();

        _trayIcon = new TaskbarIcon
        {
            ToolTipText = MainWindow.AppName,
            Icon = _icon,
            ContextMenu = contextMenu,
            LeftClickCommand = new RelayCommand(() => CycleOutputRequested?.Invoke()),
            DoubleClickCommand = new RelayCommand(ShowWindow),
        };

        _trayIcon.ForceCreate();

        // COM notifications arrive on background threads — marshal to UI thread
        // before touching the TaskbarIcon's DependencyProperty.
        _audioService.DefaultDeviceChanged += (_, _) =>
            Application.Current?.Dispatcher.BeginInvoke(() => UpdateTooltip());
        UpdateTooltip();

        WarnAboutFailedHotkeys();
    }

    /// <summary>
    /// Pops up a notification naming any hotkey that could not be registered.
    /// Not a message box: the app often starts hidden at login.
    /// </summary>
    private void WarnAboutFailedHotkeys()
    {
        var failed = new List<string>();
        if (!_hotkeys.OutputRegistered) failed.Add(GlobalHotkeyHelper.CycleOutputGesture);
        if (!_hotkeys.InputRegistered) failed.Add(GlobalHotkeyHelper.CycleInputGesture);
        if (failed.Count == 0) return;

        try
        {
            _trayIcon?.ShowNotification(
                "Hotkey not available",
                $"Could not set up {string.Join(" or ", failed)}. Another app is probably using it. " +
                "You can still switch devices from the tray icon or the window.",
                NotificationIcon.Warning);
        }
        catch (InvalidOperationException)
        {
            // Windows refused the notification (e.g. the shell is busy at login).
            // The window still shows which hotkey is unavailable.
        }
    }

    public void ShowWindow()
    {
        _mainWindow.Show();

        // Undo minimize-to-tray, but leave a maximized window maximized —
        // hiding to tray on close does not change WindowState.
        if (_mainWindow.WindowState == WindowState.Minimized)
            _mainWindow.WindowState = WindowState.Normal;

        _mainWindow.Activate();
    }

    private void UpdateTooltip()
    {
        if (_trayIcon is null) return;

        var defaultDevice = _audioService.GetDefaultDevice(AudioDeviceType.Output);
        var text = $"{MainWindow.AppName}\nOutput: {defaultDevice?.Name ?? "No device"}";

        // Only advertise hotkeys that work.
        if (_hotkeys.OutputRegistered)
            text += $"\n{GlobalHotkeyHelper.CycleOutputGesture}: next output";
        if (_hotkeys.InputRegistered)
            text += $"\n{GlobalHotkeyHelper.CycleInputGesture}: next input";

        _trayIcon.ToolTipText = text;
    }

    /// <summary>
    /// Builds a 32x32 tray icon showing a speaker glyph on a blue circle.
    /// Uses Segoe MDL2 Assets (always present on Windows 10/11).
    /// </summary>
    private Icon CreateSpeakerIcon()
    {
        const int size = 32;
        using var bitmap = new Bitmap(size, size);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAlias;
            g.Clear(Color.Transparent);

            using var bgBrush = new SolidBrush(Color.FromArgb(0, 120, 212));
            g.FillEllipse(bgBrush, 0, 0, size - 1, size - 1);

            using var font = new System.Drawing.Font("Segoe MDL2 Assets", 16f, System.Drawing.FontStyle.Regular, GraphicsUnit.Pixel);
            using var textBrush = new SolidBrush(Color.White);
            var sf = new StringFormat
            {
                Alignment = StringAlignment.Center,
                LineAlignment = StringAlignment.Center,
            };
            // U+E767 = Volume (speaker) glyph in Segoe MDL2 Assets
            g.DrawString("\uE767", font, textBrush, new RectangleF(0, 0, size, size), sf);
        }

        _iconHandle = bitmap.GetHicon();
        return Icon.FromHandle(_iconHandle);
    }

    public void Dispose()
    {
        _trayIcon?.Dispose();
        _icon?.Dispose();
        if (_iconHandle != IntPtr.Zero)
        {
            DestroyIcon(_iconHandle);
            _iconHandle = IntPtr.Zero;
        }
    }
}
