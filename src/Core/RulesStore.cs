namespace LootAdvisor.Core;

/// <summary>
/// Holds the current rules and loads rules.json again when the file changes.
/// A bad file does not replace the last good rules.
/// </summary>
public sealed class RulesStore : IDisposable
{
    private readonly string _path;
    private readonly FileSystemWatcher _watcher;
    private readonly Timer _debounce;
    private volatile Rules _current;

    public event Action<Rules>? Reloaded;
    public event Action<Exception>? ReloadFailed;

    public RulesStore(string path)
    {
        _path = Path.GetFullPath(path);
        _current = Rules.Load(_path);

        _debounce = new Timer(_ => Reload(), null, Timeout.Infinite, Timeout.Infinite);
        _watcher = new FileSystemWatcher(Path.GetDirectoryName(_path)!, Path.GetFileName(_path))
        {
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName,
        };
        _watcher.Changed += (_, _) => Schedule();
        _watcher.Created += (_, _) => Schedule();
        _watcher.Renamed += (_, _) => Schedule();
        _watcher.EnableRaisingEvents = true;
    }

    public Rules Current => _current;

    public string FilePath => _path;

    // Editors write a file in several steps. Wait for the last event.
    private void Schedule() => _debounce.Change(200, Timeout.Infinite);

    private void Reload()
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                _current = Rules.Load(_path);
                Reloaded?.Invoke(_current);
                return;
            }
            catch (IOException) when (attempt < 5)
            {
                Thread.Sleep(100); // The editor still has the file open.
            }
            catch (Exception ex)
            {
                ReloadFailed?.Invoke(ex);
                return;
            }
        }
    }

    public void Dispose()
    {
        _watcher.Dispose();
        _debounce.Dispose();
    }
}
