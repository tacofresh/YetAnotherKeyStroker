using System.Windows;

namespace KeyOverlay.App.Localization;

/// <summary>Idiomas soportados por la interfaz.</summary>
public enum AppLanguage
{
    Spanish = 0,
    English = 1
}

/// <summary>
/// Cambio de idioma en caliente sin dependencias externas. Los textos viven en
/// dos <see cref="ResourceDictionary"/> hermanos (Strings.es.xaml / Strings.en.xaml)
/// que se intercambian en <c>Application.Resources.MergedDictionaries</c>. Todo lo
/// que en XAML usa <c>{DynamicResource ...}</c> se redibuja solo al cambiar el
/// diccionario; lo que se escribe por código se refresca con el evento
/// <see cref="Changed"/>.
/// </summary>
public static class Loc
{
    private const string SpanishFile = "Localization/Strings.es.xaml";
    private const string EnglishFile = "Localization/Strings.en.xaml";

    public static AppLanguage Current { get; private set; } = AppLanguage.Spanish;

    /// <summary>Se dispara después de intercambiar el diccionario.</summary>
    public static event Action? Changed;

    /// <summary>Carga el idioma guardado sin notificar (arranque).</summary>
    public static void Initialize(AppLanguage language) => Apply(language, notify: false);

    /// <summary>Cambia el idioma y avisa a la interfaz.</summary>
    public static void SetLanguage(AppLanguage language)
    {
        if (language == Current) return;
        Apply(language, notify: true);
    }

    /// <summary>Convierte el valor persistido en <c>settings.json</c>.</summary>
    public static AppLanguage Parse(string? value) =>
        string.Equals(value, nameof(AppLanguage.English), StringComparison.OrdinalIgnoreCase)
            ? AppLanguage.English
            : AppLanguage.Spanish;

    private static void Apply(AppLanguage language, bool notify)
    {
        Current = language;

        var app = Application.Current;
        if (app is null) return;

        string file = language == AppLanguage.English ? EnglishFile : SpanishFile;
        var dictionary = new ResourceDictionary
        {
            Source = new Uri(file, UriKind.Relative)
        };

        var merged = app.Resources.MergedDictionaries;

        // Se retiran primero los diccionarios de idioma previos: si se añadiera el
        // nuevo antes de quitar el viejo, ambos definirían las mismas claves.
        for (int i = merged.Count - 1; i >= 0; i--)
        {
            if (merged[i].Source?.OriginalString.Contains("Strings.", StringComparison.OrdinalIgnoreCase) == true)
                merged.RemoveAt(i);
        }

        merged.Add(dictionary);

        if (notify) Changed?.Invoke();
    }

    /// <summary>Texto traducido; si falta la clave devuelve la propia clave.</summary>
    public static string T(string key) =>
        Application.Current?.TryFindResource(key) as string ?? key;

    /// <summary>Texto traducido con formato (<c>{0}</c>, <c>{1}</c>…).</summary>
    public static string F(string key, params object?[] args) =>
        string.Format(T(key), args);
}
