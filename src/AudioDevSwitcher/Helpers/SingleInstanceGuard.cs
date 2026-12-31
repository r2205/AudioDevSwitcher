using System.Runtime.InteropServices;

namespace AudioDevSwitcher.Helpers;

/// <summary>
/// Ensures only one copy of the app runs per login session. A later copy asks
/// the first one to show its window, then exits.
/// </summary>
public sealed class SingleInstanceGuard : IDisposable
{
    // Doubles as the lock (whoever creates it is first) and as the signal to
    // show the window. Windows removes it when its owner exits, even by crashing.
    // Local\ is per login session, so each signed-in user gets their own copy.
    private const string EventName = @"Local\AudioDevSwitcher.ShowWindow";

    private const int ASFW_ANY = -1;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool AllowSetForegroundWindow(int processId);

    private readonly EventWaitHandle? _showRequested;
    private RegisteredWaitHandle? _wait;

    public bool IsFirstInstance { get; }

    public SingleInstanceGuard()
    {
        try
        {
            _showRequested = new EventWaitHandle(false, EventResetMode.AutoReset, EventName, out bool createdNew);
            IsFirstInstance = createdNew;
        }
        catch (UnauthorizedAccessException)
        {
            // The first copy runs as administrator and this one does not, so
            // its event exists but cannot be opened from here.
        }
    }

    /// <summary>
    /// Asks the first copy to show its window. Returns false if it cannot be reached.
    /// </summary>
    public bool RequestShow()
    {
        if (_showRequested is null) return false;

        // The user just launched this process, so it may take the foreground.
        // Pass that on, or the first copy's window would open behind others.
        AllowSetForegroundWindow(ASFW_ANY);
        return _showRequested.Set();
    }

    /// <summary>
    /// Calls <paramref name="handler"/> on a thread-pool thread whenever another
    /// copy is launched, including one launched before this call.
    /// </summary>
    public void OnShowRequested(Action handler)
    {
        if (_showRequested is null) return;

        _wait = ThreadPool.RegisterWaitForSingleObject(
            _showRequested, (_, _) => handler(), null, Timeout.Infinite, executeOnlyOnce: false);
    }

    public void Dispose()
    {
        _wait?.Unregister(null);
        _showRequested?.Dispose();
    }
}
