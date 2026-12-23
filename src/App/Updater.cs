using Velopack;
using Velopack.Sources;

namespace LootAdvisor.App;

/// <summary>
/// Updates from the GitHub releases, like Clawdeck: check 10 seconds after start and every 6 hours,
/// download in the background, then the user restarts from the tray. An update that is not applied
/// is applied at the next start. A copy that Velopack did not install (a dev build) never updates.
/// </summary>
public sealed class Updater
{
    public const string RepoUrl = "https://github.com/orcunturkol/poe2-loot-advisor";

    private readonly UpdateManager _manager = new(new GithubSource(RepoUrl, null, false));
    private bool _busy;

    /// <summary>The downloaded version, ready to apply. Null when there is none.</summary>
    public VelopackAsset? Ready { get; private set; }

    /// <summary>Raised on the calling thread when a new version is downloaded.</summary>
    public event Action<string>? Downloaded;

    public bool IsInstalled => _manager.IsInstalled;

    public string? CurrentVersion => _manager.CurrentVersion?.ToString();

    public async Task CheckAsync()
    {
        if (!_manager.IsInstalled || _busy || Ready is not null) return;
        _busy = true;
        try
        {
            var update = await _manager.CheckForUpdatesAsync();
            if (update is null) return;
            await _manager.DownloadUpdatesAsync(update);
            Ready = update.TargetFullRelease;
            Downloaded?.Invoke(Ready.Version.ToString());
        }
        catch (Exception)
        {
            // Offline, no release yet or a failed download: try again at the next check.
        }
        finally
        {
            _busy = false;
        }
    }

    /// <summary>Closes the app, applies the update and starts the new version.</summary>
    public void RestartAndApply()
    {
        if (Ready is not null) _manager.ApplyUpdatesAndRestart(Ready);
    }
}
