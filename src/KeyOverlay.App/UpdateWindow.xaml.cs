using System.Diagnostics;
using System.Windows;
using KeyOverlay.App.Localization;
using KeyOverlay.Core.Updates;

namespace KeyOverlay.App;

/// <summary>
/// Aviso de versión nueva. Se abre desde el menú contextual y, si el usuario no
/// lo ha descartado, al arrancar. Muestra el changelog de la release y dos
/// caminos: descargar el paquete o abrir la release en el navegador.
/// </summary>
public partial class UpdateWindow : Window
{
    private readonly ReleaseInfo _release;
    private readonly Version _current;
    private bool _accepted;

    /// <summary>True si el usuario pulsó «Actualizar». Lo consulta quien abre el diálogo.</summary>
    public bool Accepted => _accepted;

    public UpdateWindow(ReleaseInfo release, Version current)
    {
        _release = release;
        _current = current;

        InitializeComponent();

        Loc.Changed += OnLanguageChanged;
        Closed += (_, _) => Loc.Changed -= OnLanguageChanged;

        Fill(release, current);
    }

    private void Fill(ReleaseInfo release, Version current)
    {
        VersionText.Text = Loc.F(
            "Update_Version",
            UpdateChecker.Format(current),
            UpdateChecker.Format(release.Version));

        string body = UpdateChecker.ToPlainText(release.Body);
        ChangelogText.Text = body.Length > 0 ? body : Loc.T("Update_NoChangelog");

        // Sin paquete reconocible en la release solo queda el navegador.
        DownloadButton.IsEnabled = DownloadUrl is not null;

        HintText.Text = Loc.T(
            DownloadUrl is not null && DownloadUrl == release.SmallDownloadUrl
                ? "Update_HintSmall"
                : "Update_HintFull");
    }

    /// <summary>Se prefiere el paquete autocontenido: no exige instalar el runtime.</summary>
    private string? DownloadUrl => _release.FullDownloadUrl ?? _release.SmallDownloadUrl;

    private void OnLanguageChanged()
    {
        // Los textos fijos del XAML se refrescan solos (DynamicResource); los que
        // se calculan por código hay que reescribirlos.
        VersionText.Text = Loc.F(
            "Update_Version",
            UpdateChecker.Format(_current),
            UpdateChecker.Format(_release.Version));

        HintText.Text = Loc.T(
            DownloadUrl is not null && DownloadUrl == _release.SmallDownloadUrl
                ? "Update_HintSmall"
                : "Update_HintFull");
    }

    private void Download_Click(object sender, RoutedEventArgs e)
    {
        string? url = DownloadUrl;
        if (url is null) return;

        OpenExternal(url);
        _accepted = true;
        Close();
    }

    private void GitHub_Click(object sender, RoutedEventArgs e) => OpenExternal(_release.HtmlUrl);

    /// <summary>
    /// Abre una URL con el navegador por defecto. El proceso no se espera y va
    /// con UseShellExecute para que respete la asociación del sistema.
    /// </summary>
    internal static void OpenExternal(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            // Sin navegador o con la asociación rota: se copia al portapapeles para
            // que el usuario pueda pegarla.
            Clipboard.SetText(url);
            MessageBox.Show(
                Loc.F("Msg_OpenLinkFailed", url),
                Loc.T("Product_Name"),
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
    }
}
