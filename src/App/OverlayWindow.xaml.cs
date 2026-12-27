using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using LootAdvisor.Core;

namespace LootAdvisor.App;

/// <summary>
/// The decision card. It is always on top and it never takes focus.
/// A click on the card closes it. The click goes to the card only, never to the game.
/// </summary>
public partial class OverlayWindow : Window
{
    private const int CursorOffset = 20; // physical pixels
    private readonly DispatcherTimer _hideTimer = new();
    private readonly nint _hwnd;

    public OverlayWindow()
    {
        InitializeComponent();
        _hideTimer.Tick += (_, _) => { _hideTimer.Stop(); Hide(); };

        SourceInitialized += (_, _) => MakeNoActivate();
        _hwnd = new WindowInteropHelper(this).EnsureHandle(); // create the window now, so the first card is fast
    }

    private void MakeNoActivate()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        var style = (long)Native.GetWindowLongPtr(hwnd, Native.GWL_EXSTYLE);
        style |= Native.WS_EX_LAYERED | Native.WS_EX_NOACTIVATE | Native.WS_EX_TOOLWINDOW;
        Native.SetWindowLongPtr(hwnd, Native.GWL_EXSTYLE, (nint)style);
        HwndSource.FromHwnd(hwnd).AddHook(KeepGameFocus);
    }

    // A click on the card must not take focus from the game.
    private static nint KeepGameFocus(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg != Native.WM_MOUSEACTIVATE) return 0;
        handled = true;
        return Native.MA_NOACTIVATE;
    }

    private void Card_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        _hideTimer.Stop();
        Hide();
    }

    /// <summary>Shows the card next to the cursor. A new card replaces the old one.</summary>
    public void ShowDecision(Decision decision, double seconds)
    {
        var (label, color) = Look(decision.Verdict);
        var brush = new SolidColorBrush(color);
        VerdictText.Text = label;
        VerdictText.Foreground = brush;
        Dot.Fill = brush;
        Card.BorderBrush = brush;
        ReasonList.ItemsSource = decision.Reasons;
        SetLine(NoteText, decision.Note);
        SetLine(DpsText, decision.Dps);
        SetLine(CraftText, decision.CraftHint is null ? null : "🔨 " + decision.CraftHint);
        SetLine(PriceText, null);

        PlaceNearCursor();
        Show();

        _hideTimer.Stop();
        if (seconds <= 0) return; // 0: the card stays until you click it
        _hideTimer.Interval = TimeSpan.FromSeconds(seconds);
        _hideTimer.Start();
    }

    /// <summary>Replaces the reason lines of the visible card.</summary>
    public void SetReasons(IReadOnlyList<string> reasons) => ReasonList.ItemsSource = reasons;

    /// <summary>Sets the price line of the visible card. The card stays open for a full period again.</summary>
    public void SetPrice(string? text)
    {
        SetLine(PriceText, text);
        if (!IsVisible) return; // the card stays where it is, so it does not jump to the cursor
        if (!_hideTimer.IsEnabled) return; // the card stays until you click it
        _hideTimer.Stop();
        _hideTimer.Start();
    }

    private static void SetLine(System.Windows.Controls.TextBlock line, string? text)
    {
        line.Text = text ?? "";
        line.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void PlaceNearCursor()
    {
        Native.GetCursorPos(out var cursor);
        var monitor = Native.MonitorFromPoint(cursor, Native.MONITOR_DEFAULTTONEAREST);
        var info = new Native.MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<Native.MONITORINFO>() };
        Native.GetMonitorInfo(monitor, ref info);
        Native.GetDpiForMonitor(monitor, 0, out var dpi, out _);
        var scale = dpi / 96.0;

        // Card size in physical pixels on the cursor's monitor.
        Card.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var w = (int)Math.Ceiling(Card.DesiredSize.Width * scale);
        var h = (int)Math.Ceiling(Card.DesiredSize.Height * scale);

        // Right and below the cursor. Flip to the other side at the screen edge.
        var work = info.rcWork;
        var x = cursor.X + CursorOffset;
        var y = cursor.Y + CursorOffset;
        if (x + w > work.Right) x = cursor.X - CursorOffset - w;
        if (y + h > work.Bottom) y = cursor.Y - CursorOffset - h;
        x = Math.Max(work.Left, x);
        y = Math.Max(work.Top, y);

        Native.SetWindowPos(_hwnd, Native.HWND_TOPMOST, x, y, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
    }

    private static (string Label, Color Color) Look(Verdict verdict) => verdict switch
    {
        Verdict.Market => ("MARKET", Color.FromRgb(0x4C, 0xC2, 0x5A)),
        Verdict.Salvage => ("SALVAGE", Color.FromRgb(0x4A, 0x9B, 0xF0)),
        Verdict.Disenchant => ("DISENCHANT", Color.FromRgb(0xF2, 0xC3, 0x3A)),
        Verdict.SellToVendor => ("VENDOR", Color.FromRgb(0xE0, 0xE0, 0xE0)),
        Verdict.Currency => ("CURRENCY", Color.FromRgb(0xD9, 0xA4, 0x41)),
        Verdict.Upgrade => ("UPGRADE CHECK", Color.FromRgb(0x5F, 0xD3, 0xD3)),
        Verdict.Recipes => ("RECIPE VALUES", Color.FromRgb(0xD9, 0xA4, 0x41)),
        _ => ("CHECK MANUALLY", Color.FromRgb(0xC0, 0x8C, 0xF0)),
    };
}
