using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using System.Net;
using System.Net.Http;
using LootAdvisor.Core;
using LootAdvisor.Core.Pricing;
using Forms = System.Windows.Forms;

namespace LootAdvisor.App;

public partial class App : Application
{
    private const string AppName = "PoE2 Loot Advisor";

    private RulesStore? _rules;
    private ClipboardWatcher? _clipboard;
    private ScreenReader? _screen;
    private OverlayWindow? _overlay;
    private Forms.NotifyIcon? _tray;
    private bool _paused;
    private bool _upgradeMode;
    private int _characterLevel;
    private string _statePath = "";
    private TradeClient? _trade;
    private NinjaClient? _ninja;
    private CancellationTokenSource? _priceCts;
    private readonly Updater _updater = new();

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // The user's rules live outside the app folder, because an update replaces the app folder.
        // The first start copies the shipped rules.json there.
        var rulesPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PoE2LootAdvisor", "rules.json");
        try
        {
            if (!File.Exists(rulesPath))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(rulesPath)!);
                File.Copy(Path.Combine(AppContext.BaseDirectory, "rules.json"), rulesPath);
            }
            _rules = new RulesStore(rulesPath);
            _statePath = Path.Combine(Path.GetDirectoryName(rulesPath)!, "state.json");
            _characterLevel = LoadCharacterLevel() ?? _rules.Current.Upgrade.CharacterLevel;
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Cannot read rules.json:\n{ex.Message}", AppName, MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }

        _overlay = new OverlayWindow();
        _tray = CreateTray(rulesPath);
        _rules.ReloadFailed += ex => Dispatcher.BeginInvoke(() =>
            _tray.ShowBalloonTip(5000, "rules.json has an error", $"{ex.Message}\nThe previous rules stay in use.", Forms.ToolTipIcon.Warning));

        // Price check: only the MARKET card asks the trade site. The stat list loads in the background now.
        var http = new HttpClient(new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.All })
        {
            Timeout = TimeSpan.FromSeconds(8),
        };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("PoE2LootAdvisor/0.1");
        var cacheDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PoE2LootAdvisor");
        _trade = new TradeClient(http, TimeProvider.System,
            Path.Combine(cacheDir, "trade-stats.json"), Path.Combine(cacheDir, "trade-static.json"));
        _ninja = new NinjaClient(http, TimeProvider.System);
        var startRules = _rules.Current;
        if (startRules.Price.Enabled) _ = _trade.LoadStatsAsync();
        _ = _trade.LoadStaticAsync(); // exchange ids: needed to find uncut gems, waystones and fragments
        if (startRules.Currency.ExchangePrices) _ = _ninja.GetAsync(startRules.Price.League, startRules.Currency.NinjaTypes);

        try
        {
            _screen = new ScreenReader();
            _screen.Pressed += OnReadScreen;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            _tray.ShowBalloonTip(5000, $"{ScreenReader.KeyName} is in use",
                "Another app uses this key. The recipe reader is off.", Forms.ToolTipIcon.Warning);
        }

        _clipboard = new ClipboardWatcher();
        _clipboard.Changed += OnClipboardChanged;

        if (e.Args.Contains("--measure"))
            _measureLog = Path.Combine(Path.GetTempPath(), "PoE2LootAdvisor-timing.log");
        if (e.Args.Contains("--demo")) RunDemo();
        StartUpdateChecks();
    }

    private void OnClipboardChanged()
    {
        if (_paused || _rules is null || _overlay is null) return;

        // Only text copied while the game is in front. Other text is not read.
        if (!GameWindow.IsForeground()) return;

        var started = Stopwatch.GetTimestamp();
        MeasureLog($"clipboard update, {MsSince(_lastUpdate):F0} ms after the previous one");
        _lastUpdate = started;

        var text = ReadClipboardText();
        if (text is null) return;

        var item = ItemParser.Parse(text);
        if (item is null) return; // not a PoE2 item: ignore, do not log

        var rules = _rules.Current;
        var decision = RuleEngine.Decide(item, rules);
        if (_upgradeMode && decision.Verdict != Verdict.Currency && !item.ParseFailed
            && UpgradeSearch.Build(item, _characterLevel, rules.Upgrade, rules.Price.Status) is { } upgrade)
        {
            _overlay.ShowDecision(new Decision(Verdict.Upgrade, UpgradeSearch.Reasons(item, upgrade, _characterLevel),
                $"{rules.Upgrade.Ascendancy} · level {_characterLevel}", Dps: decision.Dps), rules.OverlaySeconds);
            StartUpgradeCheck(upgrade, rules);
            return;
        }
        if (decision.Verdict is not (Verdict.Market or Verdict.Currency) && IsExchangeItem(item))
            decision = new Decision(Verdict.Currency, []); // uncut gem, waystone, fragment, ...
        if (decision.Verdict == Verdict.Currency)
            decision = decision with { Reasons = rules.Currency.ExchangePrices ? CurrencyText.Exchange(item, _ninja?.Current) : [] };
        _overlay.ShowDecision(decision, rules.OverlaySeconds);
        if (decision.Verdict == Verdict.Currency) StartCurrencyCheck(item, rules);
        else if (item.Rarity == Rarity.Unique) StartUniqueCheck(item, rules);
        else StartPriceCheck(item, decision, rules);

        // Loaded priority runs after the render pass, so this is the time until the card is drawn.
        if (_measureLog is not null)
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => MeasureLog($"card drawn {MsSince(started):F0} ms after the update"));
    }

    /// <summary>Asks for a price after the card is drawn. A new card cancels the old request.</summary>
    private async void StartPriceCheck(Item item, Decision decision, Rules rules)
    {
        _priceCts?.Cancel();
        _priceCts = null;
        if (decision.Verdict != Verdict.Market || !rules.Price.Enabled || _trade is null || _overlay is null) return;

        var cts = _priceCts = new CancellationTokenSource();
        _overlay.SetPrice("Searching price…");
        try
        {
            var result = await _trade.GetPriceAsync(item, rules, cts.Token);
            if (!cts.IsCancellationRequested) _overlay.SetPrice(PriceText.Format(result));
        }
        catch (OperationCanceledException)
        {
            // A newer card replaced this one.
        }
    }

    /// <summary>
    /// Ctrl+Alt+R in the game: reads the screen once and prices the "Nx Item" reward lines,
    /// for example the Runeshape Combinations list.
    /// </summary>
    private async void OnReadScreen()
    {
        if (_paused || _rules is null || _overlay is null || _ninja is null || !GameWindow.IsForeground()) return;
        _priceCts?.Cancel();
        var cts = _priceCts = new CancellationTokenSource();
        var rules = _rules.Current;
        var started = Stopwatch.GetTimestamp();
        try
        {
            var lines = await ScreenReader.ReadForegroundAsync();
            var rows = Core.Pricing.RecipeValues.Parse(lines);
            var snapshot = await _ninja.GetAsync(rules.Price.League, rules.Currency.NinjaTypes, cts.Token);
            if (cts.IsCancellationRequested) return;

            List<string> reasons = rows.Count == 0 ? ["No \"6x Item\" reward lines found on the screen"]
                : snapshot is null ? ["Loading exchange prices…"]
                : Core.Pricing.RecipeValues.Lines(rows, snapshot);
            _overlay.ShowDecision(new Decision(Verdict.Recipes, reasons, "Prices from poe.ninja · runeshape cost not counted"),
                rules.OverlaySeconds);
            MeasureLog($"screen read {MsSince(started):F0} ms, {rows.Count} reward lines");
        }
        catch (OperationCanceledException)
        {
            // A newer card replaced this one.
        }
    }

    /// <summary>Searches the trade site for the cheapest upgrades. A new card cancels the old request.</summary>
    private async void StartUpgradeCheck(UpgradeQuery upgrade, Rules rules)
    {
        _priceCts?.Cancel();
        _priceCts = null;
        if (_trade is null || _overlay is null) return;

        var cts = _priceCts = new CancellationTokenSource();
        _overlay.SetPrice("Searching upgrades…");
        try
        {
            var result = await _trade.GetUpgradeAsync(upgrade, rules, cts.Token);
            if (!cts.IsCancellationRequested) _overlay.SetPrice(UpgradeSearch.ResultText(result));
        }
        catch (OperationCanceledException)
        {
            // A newer card replaced this one.
        }
    }

    // state.json keeps the character level from the tray menu. rules.json gives the start value.
    private int? LoadCharacterLevel()
    {
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(_statePath));
            return doc.RootElement.GetProperty("characterLevel").GetInt32() is var l and >= 1 and <= 100 ? l : null;
        }
        catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or KeyNotFoundException
                                   or InvalidOperationException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private void SetCharacterLevel(int level, Forms.ToolStripMenuItem menu)
    {
        _characterLevel = Math.Clamp(level, 1, 100);
        menu.Text = $"Character level: {_characterLevel}";
        try
        {
            File.WriteAllText(_statePath, $"{{ \"characterLevel\": {_characterLevel} }}");
        }
        catch (IOException)
        {
            // The level stays for this session.
        }
    }

    /// <summary>An item that poe.ninja or the trade bulk exchange lists by name. Not for uniques.</summary>
    private bool IsExchangeItem(Item item) =>
        !item.ParseFailed && item.Rarity != Rarity.Unique
        && (_ninja?.Current?.FindFor(item) is not null || _trade?.ExchangeId(item) is not null);

    /// <summary>The cheapest listings of an identified unique with the same name.</summary>
    private async void StartUniqueCheck(Item item, Rules rules)
    {
        _priceCts?.Cancel();
        _priceCts = null;
        if (item.Unidentified || item.Name is null || !rules.Price.Enabled || _trade is null || _overlay is null) return;

        var cts = _priceCts = new CancellationTokenSource();
        _overlay.SetPrice("Searching price…");
        try
        {
            var result = await _trade.GetUniquePriceAsync(item, rules, cts.Token);
            if (!cts.IsCancellationRequested) _overlay.SetPrice(PriceText.Format(result));
        }
        catch (OperationCanceledException)
        {
            // A newer card replaced this one.
        }
    }

    /// <summary>Refreshes old exchange prices, then asks the trade site for bulk offers.</summary>
    private async void StartCurrencyCheck(Item item, Rules rules)
    {
        _priceCts?.Cancel();
        var cts = _priceCts = new CancellationTokenSource();
        if (_overlay is null || _ninja is null || _trade is null) return;
        try
        {
            if (rules.Currency.ExchangePrices && !_ninja.IsFresh)
            {
                var snapshot = await _ninja.GetAsync(rules.Price.League, rules.Currency.NinjaTypes, cts.Token);
                if (cts.IsCancellationRequested) return;
                _overlay.SetReasons(CurrencyText.Exchange(item, snapshot));
            }
            if (!rules.Currency.TradePrices) return;

            _overlay.SetPrice("Searching trade…");
            var bulk = await _trade.GetBulkAsync(item, rules, cts.Token);
            if (!cts.IsCancellationRequested) _overlay.SetPrice(CurrencyText.Trade(item, bulk, _ninja.Current));
        }
        catch (OperationCanceledException)
        {
            // A newer card replaced this one.
        }
    }

    // --measure: timing only. The log never contains clipboard text.
    private string? _measureLog;
    private long _lastUpdate;

    private static double MsSince(long timestamp) => Stopwatch.GetElapsedTime(timestamp).TotalMilliseconds;

    private void MeasureLog(string line)
    {
        if (_measureLog is not null)
            File.AppendAllText(_measureLog, $"{DateTime.Now:HH:mm:ss.fff} {line}{Environment.NewLine}");
    }

    // One read for each clipboard change. Retry only if another app holds the clipboard open.
    private static string? ReadClipboardText()
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                return Clipboard.ContainsText() ? Clipboard.GetText() : null;
            }
            catch (ExternalException)
            {
                Thread.Sleep(10);
            }
        }
        return null;
    }

    /// <summary>Like Clawdeck: the first check 10 seconds after start, then every 6 hours.</summary>
    private void StartUpdateChecks()
    {
        if (!_updater.IsInstalled) return; // a dev build does not update
        _updater.Downloaded += version => Dispatcher.BeginInvoke(() =>
        {
            if (_tray is null) return;
            _tray.ContextMenuStrip!.Items[0].Text = $"Restart to update to {version}";
            _tray.ContextMenuStrip.Items[0].Visible = true;
            _tray.ShowBalloonTip(5000, $"{AppName} {version} is ready",
                "Right-click the tray icon and select \"Restart to update\". Or it updates at the next start.", Forms.ToolTipIcon.Info);
        });
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        timer.Tick += async (_, _) =>
        {
            timer.Interval = TimeSpan.FromHours(6);
            await _updater.CheckAsync();
        };
        timer.Start();
    }

    private Forms.NotifyIcon CreateTray(string rulesPath)
    {
        var tray = new Forms.NotifyIcon
        {
            Icon = new System.Drawing.Icon(Path.Combine(AppContext.BaseDirectory, "app.ico"), Forms.SystemInformation.SmallIconSize),
            Text = AppName,
            Visible = true,
            ContextMenuStrip = new Forms.ContextMenuStrip(),
        };

        var update = new Forms.ToolStripMenuItem("Restart to update") { Visible = false };
        update.Click += (_, _) => _updater.RestartAndApply();

        var pause = new Forms.ToolStripMenuItem("Pause");
        pause.Click += (_, _) =>
        {
            _paused = !_paused;
            pause.Text = _paused ? "Resume" : "Pause";
            tray.Text = _paused ? $"{AppName} (paused)" : AppName;
            if (_paused) _overlay?.Hide();
        };

        var upgradeMode = new Forms.ToolStripMenuItem("Upgrade mode") { CheckOnClick = true };
        upgradeMode.CheckedChanged += (_, _) =>
        {
            _upgradeMode = upgradeMode.Checked;
            tray.ShowBalloonTip(3000, _upgradeMode ? "Upgrade mode on" : "Upgrade mode off",
                _upgradeMode ? $"Ctrl+C on equipment searches for better items up to level {_characterLevel}."
                             : "Ctrl+C shows the normal loot card again.", Forms.ToolTipIcon.Info);
        };

        // Level up is one click: the first item in the submenu.
        var level = new Forms.ToolStripMenuItem($"Character level: {_characterLevel}");
        var up = new Forms.ToolStripMenuItem("Level up (+1)");
        up.Click += (_, _) => SetCharacterLevel(_characterLevel + 1, level);
        var down = new Forms.ToolStripMenuItem("Level down (−1)");
        down.Click += (_, _) => SetCharacterLevel(_characterLevel - 1, level);
        level.DropDownItems.AddRange([up, down, new Forms.ToolStripSeparator()]);
        foreach (var preset in new[] { 65, 70, 75, 80, 85, 90, 95, 100 })
        {
            var item = new Forms.ToolStripMenuItem($"Level {preset}");
            item.Click += (_, _) => SetCharacterLevel(preset, level);
            level.DropDownItems.Add(item);
        }

        var open = new Forms.ToolStripMenuItem("Open rules.json");
        open.Click += (_, _) => Process.Start(new ProcessStartInfo(rulesPath) { UseShellExecute = true });

        var exit = new Forms.ToolStripMenuItem("Exit");
        exit.Click += (_, _) => Shutdown();

        // The update item must stay first: StartUpdateChecks finds it at index 0.
        var version = new Forms.ToolStripMenuItem($"Version {_updater.CurrentVersion ?? "dev"}") { Enabled = false };
        tray.ContextMenuStrip.Items.AddRange([update, pause, upgradeMode, level, open, new Forms.ToolStripSeparator(), version, exit]);
        return tray;
    }

    /// <summary>Shows one card for each decision. For testing the overlay without the game.</summary>
    private void RunDemo()
    {
        Decision[] cards =
        [
            new(Verdict.Market, ["+94 life", "38% lightning res", "33% cold res"], RuleEngine.MarketNote),
            new(Verdict.Salvage, ["2 sockets → Artificer's Shard", "20% quality → Armourer's Scrap"]),
            new(Verdict.Disenchant, ["Regal Shard"]),
            new(Verdict.SellToVendor, ["gold"], CraftHint: "Try crafting: 30% fire res"),
            new(Verdict.Currency, ["Exchange: 0.14 ex each (7.1 per ex)", "Your stack of 5: 0.71 ex"]),
            new(Verdict.CheckYourself, ["unique"]),
        ];

        var index = 0;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        timer.Tick += (_, _) =>
        {
            if (index == cards.Length) { timer.Stop(); return; }
            _overlay!.ShowDecision(cards[index++], _rules!.Current.OverlaySeconds);
        };
        timer.Start();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _priceCts?.Cancel();
        _clipboard?.Dispose();
        _screen?.Dispose();
        _rules?.Dispose();
        if (_tray is not null) _tray.Visible = false;
        _tray?.Dispose();
        base.OnExit(e);
    }
}
