using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace KeyOverlay.App.Interop;

/// <summary>
/// Estilos de ventana para el overlay: transparencia por capa, click-through,
/// sin activación (no roba el foco al juego) y sin entrada en Alt-Tab.
/// </summary>
internal static class NativeMethods
{
    internal const int GWL_EXSTYLE = -20;

    internal const int WS_EX_TRANSPARENT = 0x00000020;
    internal const int WS_EX_TOOLWINDOW = 0x00000080;
    internal const int WS_EX_LAYERED = 0x00080000;
    internal const int WS_EX_NOACTIVATE = 0x08000000;

    internal const uint SWP_NOSIZE = 0x0001;
    internal const uint SWP_NOMOVE = 0x0002;
    internal const uint SWP_NOZORDER = 0x0004;
    internal const uint SWP_NOACTIVATE = 0x0010;
    internal const uint SWP_FRAMECHANGED = 0x0020;

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    internal struct POINT
    {
        public int X;
        public int Y;
    }

    /// <summary>
    /// Posición del cursor en píxeles de pantalla. Se usa para arrastrar la
    /// ventana sin realimentación: <c>PointToScreen</c> depende de la posición de
    /// la propia ventana, que es justo lo que estamos cambiando.
    /// </summary>
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool GetCursorPos(out POINT point);

    /// <summary>
    /// Aplica click-through (o lo retira) preservando el resto de estilos.
    /// WS_EX_TRANSPARENT hace que los hit-tests atraviesen la ventana; con
    /// WS_EX_LAYERED ya presente por AllowsTransparency=True el compositor
    /// respeta la alfa por píxel.
    /// </summary>
    internal static void SetClickThrough(Window window, bool enabled)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return;

        int exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
        int updated = enabled
            ? exStyle | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW
            : exStyle & ~(WS_EX_TRANSPARENT | WS_EX_NOACTIVATE);

        if (updated == exStyle) return;

        SetWindowLong(hwnd, GWL_EXSTYLE, updated);
        SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0,
            SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED);
    }

    /// <summary>Mantiene la ventana por encima de juegos en ventana sin borde.</summary>
    internal static void SetTopmost(Window window, bool topmost)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return;

        var insertAfter = topmost ? new IntPtr(-1) : new IntPtr(-2); // HWND_TOPMOST / HWND_NOTOPMOST
        SetWindowPos(hwnd, insertAfter, 0, 0, 0, 0,
            SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
    }
}
