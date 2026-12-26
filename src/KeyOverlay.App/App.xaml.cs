using System.Windows;
using System.Windows.Threading;
using KeyOverlay.App.Diagnostics;

namespace KeyOverlay.App;

/// <summary>
/// Punto de entrada. No usa StartupUri: la ventana del overlay y el panel de
/// configuración se crean a mano para controlar el orden de arranque (hook antes
/// que el primer frame) y el cierre explícito.
/// </summary>
public partial class App : Application
{
    private OverlayWindow? _overlay;
    private SettingsWindow? _settingsWindow;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        DispatcherUnhandledException += (_, args) =>
        {
            ReportError("UI", args.Exception);
            args.Handled = true;
        };

        // Los otros dos caminos por los que puede morir la app sin pasar por el
        // hilo de UI. Sin esto, un fallo en el hook o en un hilo del pool cierra
        // el proceso sin dejar rastro.
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            ErrorLog.Write("AppDomain", args.ExceptionObject as Exception);

        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            ErrorLog.Write("Task", args.Exception);
            args.SetObserved();
        };

        _overlay = new OverlayWindow();
        _overlay.OpenSettingsRequested += ShowSettings;
        _overlay.ExitRequested += Shutdown;
        // El overlay se crea antes (instala el hook), pero se muestra cuando el
        // barrido del splash termine, para que el primer frame visible sea el
        // overlay ya listo y no se vea ningún parpadeo detrás del splash.
        var splash = new SplashWindow();
        splash.Finished += (_, _) =>
        {
            _overlay.Show();
        };
        splash.Show();
    }

    /// <summary>
    /// Muestra un diálogo escueto y guarda la traza completa en error.log: la
    /// pila no cabe (ni ayuda) en un MessageBox, pero sí en el archivo.
    /// </summary>
    private static void ReportError(string source, Exception exception)
    {
        string log = ErrorLog.Write(source, exception);
        MessageBox.Show(
            "Error inesperado:\n" + exception.Message +
            "\n\nDetalles técnicos en:\n" + log,
            "YetAnotherKeyStroker",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
    }

    private void ShowSettings(SettingsTab tab)
    {
        if (_overlay is null) return;

        if (_settingsWindow is null)
        {
            _settingsWindow = new SettingsWindow(_overlay, tab);
            _settingsWindow.Closed += (_, _) => _settingsWindow = null;
            _settingsWindow.Show();
        }
        else
        {
            _settingsWindow.SelectTab(tab);
        }

        BringToFront(_settingsWindow);
    }

    /// <summary>
    /// Sube el panel por delante del overlay. El overlay es <c>Topmost</c>, así que
    /// <see cref="Window.Activate"/> por sí solo no lo adelanta: hay que alternar
    /// <c>Topmost</c> para forzar el orden Z, y restaurar la ventana si está minimizada.
    /// </summary>
    private static void BringToFront(Window window)
    {
        if (window.WindowState == WindowState.Minimized)
            window.WindowState = WindowState.Normal;

        bool wasTopmost = window.Topmost;
        window.Topmost = true;
        window.Topmost = wasTopmost;

        window.Activate();
        window.Focus();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _overlay?.Close();
        base.OnExit(e);
    }
}
