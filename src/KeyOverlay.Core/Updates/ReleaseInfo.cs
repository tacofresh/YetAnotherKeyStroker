using System.Text.Json;

namespace KeyOverlay.Core.Updates;

/// <summary>Versión publicada en GitHub, con su changelog y sus paquetes.</summary>
public sealed record ReleaseInfo
{
    public required string Tag { get; init; }
    public required Version Version { get; init; }
    public string Name { get; init; } = "";
    public string Body { get; init; } = "";
    public string HtmlUrl { get; init; } = "";

    /// <summary>Paquete ligero (requiere .NET 8 Desktop Runtime).</summary>
    public string? SmallDownloadUrl { get; init; }

    /// <summary>Paquete autocontenido (~57 MB, sin instalación).</summary>
    public string? FullDownloadUrl { get; init; }
}

/// <summary>
/// Compara la versión instalada con la última release de GitHub. Sin dependencias:
/// la API pública de GitHub devuelve JSON y aquí solo se leen cinco campos.
/// </summary>
public static class UpdateChecker
{
    public const string Owner = "tacofresh";
    public const string Repository = "YetAnotherKeyStroker";

    public const string LatestReleaseApiUrl =
        "https://api.github.com/repos/" + Owner + "/" + Repository + "/releases/latest";

    public const string ReleasesPageUrl =
        "https://github.com/" + Owner + "/" + Repository + "/releases";

    /// <summary>Convierte <c>v1.2.3</c> o <c>1.2.3</c> en <see cref="Version"/>.</summary>
    public static bool TryParseTag(string? tag, out Version version)
    {
        version = new Version(0, 0, 0);
        if (string.IsNullOrWhiteSpace(tag)) return false;

        string text = tag.Trim();
        if (text.StartsWith('v') || text.StartsWith('V')) text = text[1..];

        // La parte de metadatos (+build) y de pre-release (-beta.1) no interviene
        // en la comparación: se descarta antes de parsear.
        int cut = text.IndexOfAny(['-', '+']);
        if (cut >= 0) text = text[..cut];

        if (!Version.TryParse(text, out var parsed)) return false;

        // Version 1.0 se interpreta como 1.0.0 para que "v1.1" y "v1.1.0" empaten.
        version = new Version(
            parsed.Major,
            Math.Max(parsed.Minor, 0),
            parsed.Build < 0 ? 0 : parsed.Build);
        return true;
    }

    /// <summary>
    /// Lee la respuesta de la API. Devuelve null si el JSON no tiene la forma
    /// esperada: un cambio de formato no debe romper la comprobación.
    /// </summary>
    public static ReleaseInfo? ParseRelease(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;

        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;

            string tag = GetString(root, "tag_name");
            if (!TryParseTag(tag, out var version)) return null;

            string? small = null;
            string? full = null;

            if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
            {
                foreach (var asset in assets.EnumerateArray())
                {
                    string name = GetString(asset, "name");
                    string url = GetString(asset, "browser_download_url");
                    if (url.Length == 0) continue;

                    bool selfContained = name.Contains("selfcontained", StringComparison.OrdinalIgnoreCase);
                    if (!name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) continue;

                    if (selfContained) full ??= url;
                    else small ??= url;
                }
            }

            return new ReleaseInfo
            {
                Tag = tag,
                Version = version,
                Name = GetString(root, "name"),
                Body = GetString(root, "body"),
                HtmlUrl = GetString(root, "html_url") is { Length: > 0 } html ? html : ReleasesPageUrl,
                SmallDownloadUrl = small,
                FullDownloadUrl = full
            };
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>True si <paramref name="latest"/> es más nueva que <paramref name="current"/>.</summary>
    public static bool IsNewer(Version latest, Version current) => latest > current;

    /// <summary>
    /// Deja el cuerpo de la release en texto plano legible: quita los encabezados
    /// Markdown, los separadores y los enlaces, y recorta las líneas vacías de más.
    /// </summary>
    public static string ToPlainText(string? markdown, int maxLines = 14)
    {
        if (string.IsNullOrWhiteSpace(markdown)) return string.Empty;

        var lines = new List<string>();

        foreach (var raw in markdown.Replace("\r\n", "\n").Split('\n'))
        {
            string line = raw.Trim();

            if (line.Length == 0)
            {
                // Una sola línea en blanco entre bloques; nunca dos seguidas.
                if (lines.Count > 0 && lines[^1].Length != 0) lines.Add(string.Empty);
                continue;
            }

            if (line is "---" or "***" or "___") continue;

            // Tablas: fuera (no aportan nada en un MessageBox).
            if (line.StartsWith('|')) continue;

            if (line.StartsWith('#'))
            {
                line = line.TrimStart('#').Trim();
            }
            else if (line.StartsWith("- ") || line.StartsWith("* ") || line.StartsWith("+ "))
            {
                line = "• " + line[2..];
            }

            line = StripInlineMarkdown(line);
            if (line.Length == 0) continue;

            lines.Add(line);
            if (lines.Count >= maxLines) { lines.Add("…"); break; }
        }

        while (lines.Count > 0 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);

        return string.Join(Environment.NewLine, lines);
    }

    private static string StripInlineMarkdown(string line)
    {
        var builder = new System.Text.StringBuilder(line.Length);
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];

            // ![alt](url) y [texto](url) → el texto visible.
            if (c == '[')
            {
                int close = line.IndexOf(']', i + 1);
                if (close > i && close + 1 < line.Length && line[close + 1] == '(')
                {
                    int end = line.IndexOf(')', close + 2);
                    if (end > 0)
                    {
                        builder.Append(line, i + 1, close - i - 1);
                        i = end;
                        continue;
                    }
                }
            }

            if (c is '`' or '*' or '_') continue;

            builder.Append(c);
        }

        return builder.ToString().Trim();
    }

    private static string GetString(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : string.Empty;

    /// <summary>Formato corto para mostrar: 1.0.2</summary>
    public static string Format(Version version) => version.ToString(3);
}
