using System.Net.Http;
using System.Reflection;
using KeyOverlay.Core.Updates;

namespace KeyOverlay.App;

/// <summary>
/// Comprobación de actualizaciones contra la API pública de GitHub.
/// </summary>
/// <remarks>
/// Se consulta una sola vez por sesión, al arrancar (o cuando el usuario lo pide
/// desde el menú). La petición es <c>GET /releases/latest</c>: son unos pocos
/// KiB de JSON, sin token y sin tocar el disco. Cualquier fallo (sin red, DNS,
/// límite de la API) se traduce en "no hay nada que anunciar": una comprobación
/// de cortesía no debe molestar ni retrasar el arranque.
/// </remarks>
internal static class UpdateService
{
    private static readonly HttpClient Client = CreateClient();

    /// <summary>Versión de este ejecutable, tomada del ensamblado.</summary>
    public static Version CurrentVersion
    {
        get
        {
            var version = Assembly.GetExecutingAssembly().GetName().Version ?? new Version(1, 0, 0);
            return new Version(
                version.Major,
                Math.Max(version.Minor, 0),
                version.Build < 0 ? 0 : version.Build);
        }
    }

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };

        // GitHub exige User-Agent; sin él responde 403.
        client.DefaultRequestHeaders.UserAgent.ParseAdd("KeyOverlay-UpdateCheck");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    /// <summary>
    /// Devuelve la release más nueva que la instalada, o null si ya está al día,
    /// si no hay red o si la respuesta no se entiende. Nunca lanza.
    /// </summary>
    public static async Task<ReleaseInfo?> FindNewerReleaseAsync()
    {
        try
        {
            string json = await Client.GetStringAsync(UpdateChecker.LatestReleaseApiUrl)
                .ConfigureAwait(false);

            var release = UpdateChecker.ParseRelease(json);
            if (release is null) return null;

            return UpdateChecker.IsNewer(release.Version, CurrentVersion) ? release : null;
        }
        catch (HttpRequestException)
        {
            return null;
        }
        catch (TaskCanceledException)
        {
            return null;
        }
        catch (Exception ex) when (ex is InvalidOperationException or UriFormatException)
        {
            return null;
        }
    }
}
