using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using AllInOne.Core.Localization;
using AllInOne.Core.Themes;

namespace AllInOne.App;

/// <summary>
/// Applique un thème (fichier JSON, voir <see cref="ThemeCatalog"/>) : ses couleurs et ses dégradés deviennent les ressources
/// de l'application (Bg, Surface, Accent…), utilisées partout avec {DynamicResource …} ; le changement est donc immédiat,
/// sans rouvrir les fenêtres. Les contrôles standard (barres de défilement, cases à cocher…) suivent la base claire ou sombre.
/// </summary>
internal static class ThemeManager
{
    private static ResourceDictionary? _applied;
    private static Dictionary<string, DateTime> _stamps = new();

    /// <summary>Thèmes disponibles (intégrés, puis ceux des dossiers « themes »).</summary>
    public static IReadOnlyList<ThemeDefinition> Themes { get; private set; } = ThemeCatalog.BuiltIn;

    /// <summary>Fichiers de thème ignorés au dernier chargement, avec la raison.</summary>
    public static IReadOnlyList<string> Errors { get; private set; } = [];

    public static ThemeDefinition Current { get; private set; } = ThemeCatalog.BuiltIn[0];

    /// <summary>Charge les thèmes et applique celui demandé (« --theme light »), sinon celui enregistré, sinon le thème sombre.</summary>
    public static void Initialize(string? requested)
    {
        Reload();
        Apply(Find(requested) ?? Find(Settings.Theme) ?? Find(ThemeCatalog.DefaultId)!);
    }

    public static ThemeDefinition? Find(string? id) =>
        id is null ? null : Themes.FirstOrDefault(t => t.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Relit les fichiers de thème. Renvoie true si quelque chose a changé ; le thème affiché est alors réappliqué
    /// (pour voir aussitôt une modification de son fichier).
    /// </summary>
    public static bool Reload()
    {
        var stamps = ThemeFiles().ToDictionary(f => f, f => { try { return File.GetLastWriteTimeUtc(f); } catch (IOException) { return default; } });
        if (_stamps.Count == stamps.Count && stamps.All(s => _stamps.TryGetValue(s.Key, out var t) && t == s.Value) && _applied is not null)
            return false;
        _stamps = stamps;
        Themes = ThemeCatalog.Load(out var errors);
        Errors = errors;
        if (_applied is not null) Apply(Find(Current.Id) ?? Find(ThemeCatalog.DefaultId)!);
        return true;
    }

    private static IEnumerable<string> ThemeFiles()
    {
        foreach (var folder in new[] { Path.Combine(AppContext.BaseDirectory, "themes"), ThemeCatalog.UserFolder })
        {
            string[] files;
            try { files = Directory.Exists(folder) ? Directory.GetFiles(folder, "*.json") : []; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
            foreach (var f in files) yield return f;
        }
    }

    /// <summary>Remplace les ressources du thème affiché par celles de <paramref name="theme"/>.</summary>
    public static void Apply(ThemeDefinition theme)
    {
        var app = Application.Current!;
        var dict = Build(theme);
        if (_applied is not null) app.Resources.MergedDictionaries.Remove(_applied);
        app.Resources.MergedDictionaries.Add(dict);
        _applied = dict;
        app.RequestedThemeVariant = theme.IsLight ? ThemeVariant.Light : ThemeVariant.Dark;
        Current = theme;
    }

    private static ResourceDictionary Build(ThemeDefinition theme)
    {
        var d = new ResourceDictionary();
        foreach (var (key, value) in theme.Colors) d[key] = new SolidColorBrush(Color.Parse(value));
        foreach (var (key, g) in theme.Gradients) d[key] = Gradient(g);

        Color C(string key) => Color.Parse(theme.Colors[key]);
        // Couleurs utilisées par les contrôles standard de Fluent (focus, sélection, cases cochées, champs de saisie).
        d["AccentColor"] = C("Accent");
        d["Accent2Color"] = C("Accent2");
        d["SystemAccentColor"] = C("Accent");
        d["SystemAccentColorDark1"] = C("AccentDark");
        d["SystemAccentColorDark2"] = C("AccentDark");
        d["SystemAccentColorLight1"] = C("AccentLight");
        d["SystemAccentColorLight2"] = C("AccentLight");
        d["TextControlBackground"] = Brush("InputBackground");
        d["TextControlBackgroundPointerOver"] = Brush("InputBackgroundHover");
        d["TextControlBackgroundFocused"] = Brush("InputBackgroundFocused");
        d["TextControlBorderBrush"] = Brush("InputBorder");
        d["TextControlBorderBrushPointerOver"] = Brush("Accent");
        d["TextControlForeground"] = Brush("Text");
        d["TextControlForegroundPointerOver"] = Brush("Text");
        d["TextControlForegroundFocused"] = Brush("Text");
        d["ComboBoxBackground"] = Brush("InputBackground");
        d["ComboBoxBackgroundPointerOver"] = Brush("InputBackgroundHover");
        d["ComboBoxBorderBrush"] = Brush("InputBorder");
        d["ComboBoxBorderBrushPointerOver"] = Brush("Accent");
        d["ComboBoxForeground"] = Brush("Text");
        d["ComboBoxDropDownBackground"] = Brush("DropDownBackground");
        d["ComboBoxDropDownBorderBrush"] = Brush("Line");
        d["MenuFlyoutPresenterBackground"] = Brush("DropDownBackground");
        d["MenuFlyoutPresenterBorderBrush"] = Brush("Line");
        return d;

        IBrush Brush(string key) => new SolidColorBrush(C(key));
    }

    private static LinearGradientBrush Gradient(GradientDefinition g)
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = g.Direction switch
            {
                GradientDirection.Horizontal => new RelativePoint(1, 0, RelativeUnit.Relative),
                GradientDirection.Vertical => new RelativePoint(0, 1, RelativeUnit.Relative),
                _ => new RelativePoint(1, 1, RelativeUnit.Relative),
            },
        };
        foreach (var s in g.Stops) brush.GradientStops.Add(new Avalonia.Media.GradientStop(Color.Parse(s.Color), s.Offset));
        return brush;
    }
}
