using System.Text;

namespace LootAdvisor.App;

/// <summary>
/// Tells if the game window is in front. It reads only the title and class of the front window.
/// It does not open a handle to the game process.
/// </summary>
internal static class GameWindow
{
    // Exact title, seen on the Steam client on 2026-12-22. A browser tab such as
    // "Path of Exile 2 Wiki" does not match.
    private const string Title = "Path of Exile 2";
    private const string ClassName = "POEWindowClass";

    public static bool IsForeground()
    {
        var hwnd = Native.GetForegroundWindow();
        if (hwnd == 0) return false;

        var title = new StringBuilder(64);
        Native.GetWindowText(hwnd, title, title.Capacity);
        if (!string.Equals(title.ToString(), Title, StringComparison.Ordinal)) return false;

        var className = new StringBuilder(64);
        Native.GetClassName(hwnd, className, className.Capacity);
        return string.Equals(className.ToString(), ClassName, StringComparison.Ordinal);
    }
}
