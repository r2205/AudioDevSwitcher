using AudioDevSwitcher.Core.Models;

namespace AudioDevSwitcher.Core.Services;

public interface ISettingsService
{
    /// <summary>The current settings. Read-only by convention; change them through <see cref="Update"/>.</summary>
    AppSettings Settings { get; }

    /// <summary>
    /// Applies <paramref name="change"/> to the settings and persists them.
    /// If the settings file could not be read earlier, it is read again first, so
    /// <see cref="Settings"/> may come back with other values changed too. If it still
    /// cannot be read, the change lasts for this session only and the file is left alone.
    /// </summary>
    void Update(Action<AppSettings> change);
}
