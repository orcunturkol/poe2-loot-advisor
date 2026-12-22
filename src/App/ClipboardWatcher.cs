using System.ComponentModel;
using System.Windows.Interop;

namespace LootAdvisor.App;

/// <summary>Raises Changed when the clipboard content changes. It uses AddClipboardFormatListener.</summary>
internal sealed class ClipboardWatcher : IDisposable
{
    private const int HWND_MESSAGE = -3;
    private readonly HwndSource _source;

    public event Action? Changed;

    public ClipboardWatcher()
    {
        // A message-only window: it is never visible and never gets focus.
        _source = new HwndSource(new HwndSourceParameters("LootAdvisorClipboard")
        {
            ParentWindow = HWND_MESSAGE,
            Width = 0,
            Height = 0,
            WindowStyle = 0,
        });
        _source.AddHook(WndProc);

        if (!Native.AddClipboardFormatListener(_source.Handle))
            throw new Win32Exception();
    }

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == Native.WM_CLIPBOARDUPDATE)
        {
            Changed?.Invoke();
            handled = true;
        }
        return 0;
    }

    public void Dispose()
    {
        Native.RemoveClipboardFormatListener(_source.Handle);
        _source.Dispose();
    }
}
