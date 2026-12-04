using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace AppAvvio;

/// <summary>Asks Windows 10 20H1+ / 11 for a dark title bar so it matches the window. Older systems ignore it.</summary>
public static class WindowTheme
{
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    public static void UseDarkTitleBar(Window window)
    {
        try
        {
            var handle = new WindowInteropHelper(window).Handle;
            if (handle == IntPtr.Zero) return;
            var on = 1;
            if (DwmSetWindowAttribute(handle, 20, ref on, sizeof(int)) != 0) DwmSetWindowAttribute(handle, 19, ref on, sizeof(int));
        }
        catch { }
    }
}
