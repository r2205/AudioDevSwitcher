using System.Text.Json;
using AudioDevSwitcher.Core.Models;
using AudioDevSwitcher.Core.Services;
using Xunit;

namespace AudioDevSwitcher.Core.Tests.Services;

public sealed class SettingsServiceTests : IDisposable
{
    // Every value differs from its default, so a fallback to defaults is visible.
    private const string UserJson =
        """{"StartWithWindows":true,"StartMinimized":true,"PlayConfirmationTone":false}""";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "AudioDevSwitcherTests-" + Guid.NewGuid());
    private readonly string _path;

    public SettingsServiceTests()
    {
        Directory.CreateDirectory(_dir);
        _path = Path.Combine(_dir, "settings.json");
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    public static TheoryData<Exception> ReadFailures => new()
    {
        new IOException("sharing violation"),
        new UnauthorizedAccessException("access denied"),
    };

    [Fact]
    public void Load_MissingFile_UsesDefaultsAndUpdateCreatesFile()
    {
        var service = new SettingsService(_path);
        AssertSettings(service.Settings, startWithWindows: false, startMinimized: false, tone: true);

        service.Update(s => s.StartMinimized = true);

        AssertSettings(ReadFile(), startWithWindows: false, startMinimized: true, tone: true);
    }

    [Fact]
    public void Load_ExistingFile_ReadsItAndUpdateKeepsOtherValues()
    {
        File.WriteAllText(_path, UserJson);

        var service = new SettingsService(_path);
        AssertSettings(service.Settings, startWithWindows: true, startMinimized: true, tone: false);

        service.Update(s => s.StartMinimized = false);

        AssertSettings(ReadFile(), startWithWindows: true, startMinimized: false, tone: false);
    }

    [Fact]
    public void Load_CorruptFile_UsesDefaultsAndUpdateReplacesFile()
    {
        File.WriteAllText(_path, "{ not json");

        var service = new SettingsService(_path);
        AssertSettings(service.Settings, startWithWindows: false, startMinimized: false, tone: true);

        service.Update(s => s.StartMinimized = true);

        AssertSettings(ReadFile(), startWithWindows: false, startMinimized: true, tone: true);
    }

    [Theory]
    [MemberData(nameof(ReadFailures))]
    public void Load_BriefReadFailure_IsRetried(Exception failure)
    {
        int reads = 0;

        var service = new SettingsService(_path, _ => ++reads <= 3 ? throw failure : UserJson);

        Assert.Equal(4, reads);
        AssertSettings(service.Settings, startWithWindows: true, startMinimized: true, tone: false);
    }

    [Theory]
    [MemberData(nameof(ReadFailures))]
    public void Update_FileStillUnreadable_LeavesFileAlone(Exception failure)
    {
        File.WriteAllText(_path, UserJson);
        var service = new SettingsService(_path, _ => throw failure);

        service.Update(s => s.StartMinimized = true);

        Assert.True(service.Settings.StartMinimized);
        Assert.Equal(UserJson, File.ReadAllText(_path));
    }

    [Theory]
    [MemberData(nameof(ReadFailures))]
    public void Update_FileReadableAgain_ChangesOnlyTheRequestedValue(Exception failure)
    {
        File.WriteAllText(_path, UserJson);
        bool blocked = true;
        var service = new SettingsService(_path, p => blocked ? throw failure : File.ReadAllText(p));
        AssertSettings(service.Settings, startWithWindows: false, startMinimized: false, tone: true);

        blocked = false;
        service.Update(s => s.StartMinimized = false);

        AssertSettings(service.Settings, startWithWindows: true, startMinimized: false, tone: false);
        AssertSettings(ReadFile(), startWithWindows: true, startMinimized: false, tone: false);
    }

    [Fact]
    public void Update_WithRealFileLock_DoesNotReplaceSettingsWithDefaults()
    {
        File.WriteAllText(_path, UserJson);

        SettingsService service;
        using (new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            service = new SettingsService(_path);
        }

        service.Update(s => s.StartWithWindows = false);

        AssertSettings(ReadFile(), startWithWindows: false, startMinimized: true, tone: false);
    }

    private AppSettings ReadFile() => JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(_path))!;

    private static void AssertSettings(AppSettings actual, bool startWithWindows, bool startMinimized, bool tone)
    {
        Assert.Equal(startWithWindows, actual.StartWithWindows);
        Assert.Equal(startMinimized, actual.StartMinimized);
        Assert.Equal(tone, actual.PlayConfirmationTone);
    }
}
