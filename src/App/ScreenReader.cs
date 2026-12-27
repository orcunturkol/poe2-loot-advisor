using System.ComponentModel;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Windows.Interop;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace LootAdvisor.App;

/// <summary>
/// Ctrl+Alt+R: copies the screen pixels of the game window and reads the text with the built-in Windows OCR.
/// It reads only after the key press, keeps the image in memory only, and never saves or sends it.
/// It does not open the game process and sends nothing to the game.
/// </summary>
internal sealed class ScreenReader : IDisposable
{
    public const string KeyName = "Ctrl+Alt+R";
    private const int HotkeyId = 0x4C41; // "LA"
    private const int HWND_MESSAGE = -3;
    private readonly HwndSource _source;

    /// <summary>Raised on the UI thread when you push the key.</summary>
    public event Action? Pressed;

    public ScreenReader()
    {
        _source = new HwndSource(new HwndSourceParameters("LootAdvisorHotkey")
        {
            ParentWindow = HWND_MESSAGE, Width = 0, Height = 0, WindowStyle = 0,
        });
        _source.AddHook(WndProc);
        if (!Native.RegisterHotKey(_source.Handle, HotkeyId, Native.MOD_CONTROL | Native.MOD_ALT | Native.MOD_NOREPEAT, 0x52 /* R */))
            throw new Win32Exception();
    }

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == Native.WM_HOTKEY && wParam == HotkeyId)
        {
            Pressed?.Invoke();
            handled = true;
        }
        return 0;
    }

    /// <summary>The text lines in the front window. Empty when OCR for English is not installed.</summary>
    public static async Task<List<string>> ReadForegroundAsync()
    {
        var engine = OcrEngine.TryCreateFromLanguage(new Windows.Globalization.Language("en-US"));
        if (engine is null || !Native.GetWindowRect(Native.GetForegroundWindow(), out var r)) return [];

        int w = r.Right - r.Left, h = r.Bottom - r.Top;
        if (w <= 0 || h <= 0) return [];
        using var screen = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(screen)) g.CopyFromScreen(r.Left, r.Top, 0, 0, new Size(w, h));

        // The game font is small for OCR: 2x larger text finds every line and reads "1x" better.
        // The size stays under the OCR limit.
        var scale = Math.Min(2.0, OcrEngine.MaxImageDimension / (double)Math.Max(w, h));
        int sw = (int)(w * scale), sh = (int)(h * scale);
        using var image = new Bitmap(sw, sh, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(image))
        {
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            g.DrawImage(screen, 0, 0, sw, sh);
        }
        (w, h) = (sw, sh);

        var data = image.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        var bytes = new byte[data.Stride * h];
        System.Runtime.InteropServices.Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
        image.UnlockBits(data);

        using var bitmap = SoftwareBitmap.CreateCopyFromBuffer(bytes.AsBuffer(), BitmapPixelFormat.Bgra8, w, h);
        var result = await engine.RecognizeAsync(bitmap);
        return result.Lines.Select(l => l.Text).ToList();
    }

    public void Dispose()
    {
        Native.UnregisterHotKey(_source.Handle, HotkeyId);
        _source.Dispose();
    }
}
