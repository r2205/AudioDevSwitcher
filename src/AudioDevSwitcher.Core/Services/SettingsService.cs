using System.Text.Json;
using AudioDevSwitcher.Core.Models;

namespace AudioDevSwitcher.Core.Services;

public sealed class SettingsService : ISettingsService
{
    private const int ReadAttempts = 4;
    private const int RetryDelayMs = 100;

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly string _path;
    private readonly Func<string, string> _readAllText;

    // False while Settings holds stand-in defaults because the file exists but
    // could not be read. Nothing may be written to the file in that state.
    private bool _loaded;

    public AppSettings Settings { get; private set; }

    public SettingsService()
        : this(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "AudioDevSwitcher",
            "settings.json"))
    {
    }

    internal SettingsService(string path, Func<string, string>? readAllText = null)
    {
        _path = path;
        _readAllText = readAllText ?? File.ReadAllText;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        var settings = TryLoad();
        _loaded = settings is not null;
        Settings = settings ?? new AppSettings();
    }

    public void Update(Action<AppSettings> change)
    {
        // Whatever blocked the read at startup has usually gone by now. Pick up
        // the user's real settings before changing one of them.
        if (!_loaded && TryLoad() is { } settings)
        {
            Settings = settings;
            _loaded = true;
        }

        change(Settings);

        if (_loaded)
            Save();
    }

    /// <summary>
    /// Reads the settings file. Returns defaults when there is nothing worth
    /// keeping (no file, or corrupt content), and null when the file is there
    /// but could not be read.
    /// </summary>
    private AppSettings? TryLoad()
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                return JsonSerializer.Deserialize<AppSettings>(_readAllText(_path)) ?? new AppSettings();
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                // First run. Caught here rather than tested with File.Exists,
                // which also returns false for a file we may not access.
                return new AppSettings();
            }
            catch (JsonException)
            {
                // Genuinely corrupt content — defaults are the right answer.
                return new AppSettings();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Antivirus, backup or sync tools briefly locking the file show
                // up as either a sharing violation or access denied.
                if (attempt == ReadAttempts)
                    return null;
                Thread.Sleep(RetryDelayMs);
            }
        }
    }

    private void Save()
    {
        var json = JsonSerializer.Serialize(Settings, JsonOptions);

        // Write-then-move so an interruption (process kill, session-end
        // termination, power loss) can never leave a truncated settings.json.
        var tmp = _path + ".tmp";
        File.WriteAllText(tmp, json);
        File.Move(tmp, _path, overwrite: true);
    }
}
