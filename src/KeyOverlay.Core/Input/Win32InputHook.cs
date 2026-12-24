using System.Runtime.InteropServices;

namespace KeyOverlay.Core.Input;

/// <summary>
/// Hook global de teclado y mouse de bajo nivel (WH_KEYBOARD_LL / WH_MOUSE_LL).
/// </summary>
/// <remarks>
/// <para>
/// El hook vive en un hilo dedicado con su propio message loop, porque User32
/// exige que el hilo dueño del hook esté bombeando mensajes. Aislarlo del hilo
/// de UI evita que un pico de layout/GC de WPF retrase la entrega: el sistema
/// desinstala el hook si el callback se pasa de ~1 s.
/// </para>
/// <para>
/// El callback corre en el contexto del hilo que despacha la entrada. Hace lo
/// mínimo: leer el struct, filtrar autorepeat e input inyectado, y empujar a una
/// cola SPSC sin locks. Nunca toca UI ni asigna memoria.
/// </para>
/// <para>
/// El hook es un observador pasivo: devuelve <c>CallNextHookEx</c> siempre, así
/// que no añade latencia al juego ni puede "tragarse" teclas.
/// </para>
/// <para>
/// El conjunto de teclas mantenidas (<c>_held</c>) lo escribe y lo lee solo el
/// hilo del hook. Las peticiones externas (soltar todo, parar) llegan como
/// mensajes al message loop, no como accesos concurrentes.
/// </para>
/// </remarks>
public sealed class Win32InputHook : IDisposable
{
    private const int WH_KEYBOARD_LL = 13;
    private const int WH_MOUSE_LL = 14;

    private const int WM_KEYDOWN = 0x0100;
    private const int WM_KEYUP = 0x0101;
    private const int WM_SYSKEYDOWN = 0x0104;
    private const int WM_SYSKEYUP = 0x0105;

    private const int WM_LBUTTONDOWN = 0x0201;
    private const int WM_LBUTTONUP = 0x0202;
    private const int WM_RBUTTONDOWN = 0x0204;
    private const int WM_RBUTTONUP = 0x0205;
    private const int WM_MBUTTONDOWN = 0x0207;
    private const int WM_MBUTTONUP = 0x0208;
    private const int WM_XBUTTONDOWN = 0x020B;
    private const int WM_XBUTTONUP = 0x020C;

    private const int LLKHF_INJECTED = 0x10;
    private const int LLMHF_INJECTED = 0x01;

    /// <summary>Mensaje propio (WM_APP + 1) para soltar todas las teclas.</summary>
    private const int WM_APP_RELEASE_ALL = 0x8001;

    /// <summary>Mensaje propio (WM_APP + 2) para terminar el message loop.</summary>
    private const int WM_APP_STOP = 0x8002;

    private delegate IntPtr LowLevelProc(int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct KbdLlHookStruct
    {
        public uint VkCode;
        public uint ScanCode;
        public uint Flags;
        public uint Time;
        public IntPtr DwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MsLlHookStruct
    {
        public int PointX;
        public int PointY;
        public uint MouseData;
        public uint Flags;
        public uint Time;
        public IntPtr DwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Msg
    {
        public IntPtr Hwnd;
        public uint Message;
        public IntPtr WParam;
        public IntPtr LParam;
        public uint Time;
        public int PointX;
        public int PointY;
        public uint Private;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr GetModuleHandleW(string? lpModuleName);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int GetMessage(out Msg lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool TranslateMessage(ref Msg lpMsg);

    [DllImport("user32.dll")]
    private static extern IntPtr DispatchMessage(ref Msg lpMsg);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostThreadMessage(uint idThread, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    private readonly InputEventQueue _queue;
    private readonly bool _captureMouse;
    private readonly HashSet<int> _held = new(64);

    // Referencias vivas a los delegados: si el GC los recolecta, el sistema
    // invoca punteros muertos y la app se cae.
    private readonly LowLevelProc _keyboardProc;
    private readonly LowLevelProc _mouseProc;

    private Thread? _thread;
    private IntPtr _keyboardHook = IntPtr.Zero;
    private IntPtr _mouseHook = IntPtr.Zero;
    private uint _hookThreadId;
    private volatile bool _running;
    private readonly ManualResetEventSlim _installed = new(false);
    private Exception? _installError;
    private volatile bool _mouseHookFailed;

    public Win32InputHook(InputEventQueue queue, bool captureMouse = true)
    {
        _queue = queue ?? throw new ArgumentNullException(nameof(queue));
        _captureMouse = captureMouse;

        _keyboardProc = KeyboardCallback;
        _mouseProc = MouseCallback;
    }

    public bool IsRunning => _running;

    /// <summary>True si el hook de mouse no se pudo instalar (se sigue con teclado).</summary>
    public bool MouseHookUnavailable => _mouseHookFailed;

    public Exception? InstallError => _installError;

    /// <summary>Arranca el hilo del hook y espera la confirmación de instalación.</summary>
    public bool Start(TimeSpan? installTimeout = null)
    {
        if (_running) return true;

        _installed.Reset();
        _installError = null;
        _mouseHookFailed = false;

        _thread = new Thread(HookThreadMain)
        {
            IsBackground = true,
            Name = "KeyOverlay.InputHook",
            // Debe responder en <1 s o Windows desinstala el hook.
            Priority = ThreadPriority.Highest
        };

        _running = true;
        _thread.Start();

        if (!_installed.Wait(installTimeout ?? TimeSpan.FromSeconds(5)))
        {
            _running = false;
            throw new TimeoutException("El hilo del hook no confirmó la instalación.");
        }

        if (_installError is not null)
        {
            _running = false;
            throw new InvalidOperationException("No se pudo instalar el hook global de entrada.", _installError);
        }

        return _running;
    }

    private void HookThreadMain()
    {
        _hookThreadId = GetCurrentThreadId();

        try
        {
            IntPtr module = GetModuleHandleW(null);

            _keyboardHook = SetWindowsHookEx(WH_KEYBOARD_LL, _keyboardProc, module, 0);
            if (_keyboardHook == IntPtr.Zero)
                throw new HookInstallException("SetWindowsHookEx(WH_KEYBOARD_LL)", Marshal.GetLastWin32Error());

            if (_captureMouse)
            {
                _mouseHook = SetWindowsHookEx(WH_MOUSE_LL, _mouseProc, module, 0);
                _mouseHookFailed = _mouseHook == IntPtr.Zero;
            }
        }
        catch (Exception ex)
        {
            _installError = ex;
            _running = false;
            _installed.Set();
            return;
        }

        _installed.Set();

        try
        {
            while (_running)
            {
                int result = GetMessage(out var msg, IntPtr.Zero, 0, 0);
                if (result == 0 || result == -1) break; // WM_QUIT o error

                switch (msg.Message)
                {
                    case WM_APP_STOP:
                        return;
                    case WM_APP_RELEASE_ALL:
                        ReleaseAllHeldOnHookThread();
                        continue;
                    default:
                        TranslateMessage(ref msg);
                        DispatchMessage(ref msg);
                        break;
                }
            }
        }
        finally
        {
            if (_mouseHook != IntPtr.Zero)
            {
                UnhookWindowsHookEx(_mouseHook);
                _mouseHook = IntPtr.Zero;
            }

            if (_keyboardHook != IntPtr.Zero)
            {
                UnhookWindowsHookEx(_keyboardHook);
                _keyboardHook = IntPtr.Zero;
            }

            _held.Clear();
            _running = false;
        }
    }

    private IntPtr KeyboardCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode < 0) return CallNextHookEx(_keyboardHook, nCode, wParam, lParam);

        try
        {
            ref readonly var data = ref Hooks.ReadKbd(lParam);
            int message = unchecked((int)wParam.ToInt64());

            bool isDown = message is WM_KEYDOWN or WM_SYSKEYDOWN;
            bool isUp = message is WM_KEYUP or WM_SYSKEYUP;

            if (isDown || isUp)
            {
                int vk = (int)data.VkCode;
                bool injected = (data.Flags & LLKHF_INJECTED) != 0;

                // El autorepeat del SO llega como KEYDOWN repetido. El bit de estado
                // previo no es fiable con todos los drivers, así que la verdad es
                // nuestro set: si ya estaba pulsada, es repetición y no cuenta.
                // La entrada inyectada (SendInput, macros, teclados virtuales) se
                // ignora: no es una pulsación física del jugador.
                if (!injected)
                {
                    if (isDown)
                    {
                        if (_held.Add(vk)) Emit(vk, InputEventKind.Down);
                    }
                    else if (_held.Remove(vk))
                    {
                        Emit(vk, InputEventKind.Up);
                    }
                }
            }
        }
        catch
        {
            // Un fallo aquí nunca debe tumbar el hook del sistema.
        }

        return CallNextHookEx(_keyboardHook, nCode, wParam, lParam);
    }

    private IntPtr MouseCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode < 0) return CallNextHookEx(_mouseHook, nCode, wParam, lParam);

        try
        {
            ref readonly var data = ref Hooks.ReadMouse(lParam);
            int message = unchecked((int)wParam.ToInt64());

            if ((data.Flags & LLMHF_INJECTED) != 0)
                return CallNextHookEx(_mouseHook, nCode, wParam, lParam);

            int vk;
            bool down;

            switch (message)
            {
                case WM_LBUTTONDOWN: vk = VirtualKeys.MouseLeft; down = true; break;
                case WM_LBUTTONUP: vk = VirtualKeys.MouseLeft; down = false; break;
                case WM_RBUTTONDOWN: vk = VirtualKeys.MouseRight; down = true; break;
                case WM_RBUTTONUP: vk = VirtualKeys.MouseRight; down = false; break;
                case WM_MBUTTONDOWN: vk = VirtualKeys.MouseMiddle; down = true; break;
                case WM_MBUTTONUP: vk = VirtualKeys.MouseMiddle; down = false; break;
                case WM_XBUTTONDOWN:
                case WM_XBUTTONUP:
                    vk = ((data.MouseData >> 16) & 0xFFFF) == 1 ? VirtualKeys.MouseX1 : VirtualKeys.MouseX2;
                    down = message == WM_XBUTTONDOWN;
                    break;
                default:
                    return CallNextHookEx(_mouseHook, nCode, wParam, lParam);
            }

            if (down)
            {
                if (_held.Add(vk)) Emit(vk, InputEventKind.Down);
            }
            else if (_held.Remove(vk))
            {
                Emit(vk, InputEventKind.Up);
            }
        }
        catch
        {
        }

        return CallNextHookEx(_mouseHook, nCode, wParam, lParam);
    }

    private void Emit(int virtualKey, InputEventKind kind) =>
        _queue.Enqueue(new InputEvent(virtualKey, kind, System.Diagnostics.Stopwatch.GetTimestamp()));

    /// <summary>Emite Up para todas las teclas mantenidas. Llamado en el hilo del hook.</summary>
    private void ReleaseAllHeldOnHookThread()
    {
        if (_held.Count == 0) return;

        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        foreach (int vk in _held)
            _queue.Enqueue(new InputEvent(vk, InputEventKind.Up, now));

        _held.Clear();
    }

    /// <summary>
    /// Pide soltar todas las teclas mantenidas (al perder foco o cambiar de
    /// perfil). Sin locks: la petición viaja como mensaje al hilo del hook.
    /// Devuelve false si el hilo no está activo.
    /// </summary>
    public bool ReleaseAllHeld()
    {
        uint threadId = _hookThreadId;
        if (threadId == 0) return false;

        return PostThreadMessage(threadId, WM_APP_RELEASE_ALL, IntPtr.Zero, IntPtr.Zero);
    }

    public void Stop()
    {
        uint threadId = _hookThreadId;
        if (threadId != 0)
            PostThreadMessage(threadId, WM_APP_STOP, IntPtr.Zero, IntPtr.Zero);

        _running = false;
        _thread?.Join(TimeSpan.FromSeconds(2));
        _thread = null;
        _hookThreadId = 0;
    }

    public void Dispose()
    {
        Stop();
        _installed.Dispose();
    }

    public sealed class HookInstallException : Exception
    {
        public int Win32Error { get; }

        public HookInstallException(string call, int error)
            : base($"{call} falló (Win32 error {error}).")
        {
            Win32Error = error;
        }
    }

    /// <summary>Lectura del struct nativo sin copia (layouts blittable).</summary>
    private static class Hooks
    {
        public static unsafe ref readonly KbdLlHookStruct ReadKbd(IntPtr ptr) =>
            ref *(KbdLlHookStruct*)ptr;

        public static unsafe ref readonly MsLlHookStruct ReadMouse(IntPtr ptr) =>
            ref *(MsLlHookStruct*)ptr;
    }
}
