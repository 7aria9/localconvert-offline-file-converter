using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AllInOne.Core.Themes;

/// <summary>Sens d'un dégradé.</summary>
public enum GradientDirection { Horizontal, Vertical, Diagonal }

/// <summary>Un point d'un dégradé : couleur (#RRGGBB ou #AARRGGBB) et position de 0 à 1.</summary>
public sealed record GradientStop(string Color, double Offset);

public sealed record GradientDefinition(GradientDirection Direction, IReadOnlyList<GradientStop> Stops);

/// <summary>
/// Un thème de l'application, lu depuis un fichier JSON : son nom (dans chaque langue), sa base (claire ou sombre,
/// pour les contrôles standard), ses couleurs et ses dégradés.
/// </summary>
public sealed record ThemeDefinition(
    string Id,
    IReadOnlyDictionary<string, string> Names,
    bool IsLight,
    IReadOnlyDictionary<string, string> Colors,
    IReadOnlyDictionary<string, GradientDefinition> Gradients,
    string? File)
{
    /// <summary>Nom du thème dans la langue donnée (sinon en anglais, en français, ou son identifiant).</summary>
    public string Name(string language) =>
        Names.TryGetValue(language, out var n) ? n
        : Names.TryGetValue("en", out n) ? n
        : Names.TryGetValue("fr", out n) ? n
        : Names.Values.FirstOrDefault() ?? Id;
}

/// <summary>
/// Les thèmes disponibles. Les thèmes intégrés (sombre et clair) sont toujours là ; les fichiers <c>*.json</c> du dossier
/// <c>themes</c> à côté du programme puis ceux du dossier des thèmes de l'utilisateur s'y ajoutent, ou remplacent un
/// thème de même identifiant. Une couleur absente d'un fichier est reprise du thème intégré de même base.
/// </summary>
public static class ThemeCatalog
{
    public const string DefaultId = "dark";

    /// <summary>Couleurs que chaque thème définit (le thème intégré de même base complète celles qui manquent).</summary>
    public static IReadOnlyList<string> ColorKeys { get; } =
    [
        "Bg", "Surface", "Surface2", "SurfaceHover", "SurfacePressed", "Line",
        "Text", "TextDim", "TextDisabled", "TextOnAccent", "NavSelectedText",
        "Accent", "Accent2", "AccentDark", "AccentLight", "Success", "Danger", "Warning",
        "SelectedItem", "SelectedItemHover",
        "InputBackground", "InputBackgroundHover", "InputBackgroundFocused", "InputBorder", "DropDownBackground",
    ];

    public static IReadOnlyList<string> GradientKeys { get; } = ["AccentGradient", "HeaderGradient", "NavSelected", "CoverPlaceholder"];

    /// <summary>Dossier des thèmes personnels de l'utilisateur (à côté de settings.json).</summary>
    public static string UserFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LocalConvert", "themes");

    private static readonly Regex HexColor = new("^#([0-9A-Fa-f]{3}|[0-9A-Fa-f]{6}|[0-9A-Fa-f]{8})$");

    /// <summary>Thèmes intégrés à la bibliothèque, dans l'ordre : sombre puis clair.</summary>
    public static IReadOnlyList<ThemeDefinition> BuiltIn { get; } = new[] { "dark", "light" }.Select(LoadEmbedded).ToList();

    private static ThemeDefinition LoadEmbedded(string id)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream($"AllInOne.Core.Themes.{id}.json")
                           ?? throw new InvalidOperationException($"Thème intégré introuvable : {id}");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd(), id, file: null, complete: false);
    }

    /// <summary>
    /// Tous les thèmes : les intégrés, puis ceux des dossiers donnés (par défaut : <c>themes</c> à côté du programme,
    /// puis le dossier de l'utilisateur). Les fichiers illisibles ou invalides sont ignorés et décrits dans <paramref name="errors"/>.
    /// </summary>
    public static IReadOnlyList<ThemeDefinition> Load(out IReadOnlyList<string> errors, params string[] folders)
    {
        if (folders.Length == 0) folders = [Path.Combine(AppContext.BaseDirectory, "themes"), UserFolder];
        var themes = BuiltIn.ToList();
        var problems = new List<string>();
        foreach (var folder in folders.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            string[] files;
            try { files = Directory.Exists(folder) ? Directory.GetFiles(folder, "*.json") : []; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
            foreach (var file in files.Order(StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    var theme = Parse(System.IO.File.ReadAllText(file), Path.GetFileNameWithoutExtension(file), file);
                    var index = themes.FindIndex(t => t.Id.Equals(theme.Id, StringComparison.OrdinalIgnoreCase));
                    if (index >= 0) themes[index] = theme; else themes.Add(theme);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or FormatException)
                {
                    problems.Add($"{Path.GetFileName(file)} : {e.Message}");
                }
            }
        }
        errors = problems;
        return themes;
    }

    /// <summary>Lit un thème. <paramref name="complete"/> : complète les couleurs manquantes avec le thème intégré de même base.</summary>
    public static ThemeDefinition Parse(string json, string fallbackId, string? file = null, bool complete = true)
    {
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object) throw new FormatException("le fichier doit contenir un objet JSON { … }.");

        var id = root.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(idEl.GetString())
            ? idEl.GetString()!.Trim() : fallbackId;

        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (root.TryGetProperty("name", out var nameEl))
        {
            if (nameEl.ValueKind == JsonValueKind.String) names["en"] = nameEl.GetString()!;
            else if (nameEl.ValueKind == JsonValueKind.Object)
                foreach (var p in nameEl.EnumerateObject())
                    if (p.Value.ValueKind == JsonValueKind.String) names[p.Name] = p.Value.GetString()!;
        }

        var baseName = root.TryGetProperty("base", out var baseEl) && baseEl.ValueKind == JsonValueKind.String ? baseEl.GetString()! : "dark";
        var isLight = baseName.Trim().ToLowerInvariant() switch
        {
            "light" or "clair" => true,
            "dark" or "sombre" => false,
            _ => throw new FormatException($"« base » doit valoir \"dark\" ou \"light\" (et non \"{baseName}\")."),
        };

        var colors = new Dictionary<string, string>(StringComparer.Ordinal);
        if (root.TryGetProperty("colors", out var colorsEl) && colorsEl.ValueKind == JsonValueKind.Object)
            foreach (var p in colorsEl.EnumerateObject())
                colors[p.Name] = CheckColor(p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString() : null, p.Name);

        var gradients = new Dictionary<string, GradientDefinition>(StringComparer.Ordinal);
        if (root.TryGetProperty("gradients", out var gradEl) && gradEl.ValueKind == JsonValueKind.Object)
            foreach (var p in gradEl.EnumerateObject())
                gradients[p.Name] = ParseGradient(p.Value, p.Name);

        if (complete)
        {
            var model = BuiltIn.First(t => t.IsLight == isLight);
            foreach (var (k, v) in model.Colors) colors.TryAdd(k, v);
            foreach (var (k, v) in model.Gradients) gradients.TryAdd(k, v);
        }
        if (names.Count == 0) names["en"] = id;

        return new ThemeDefinition(id, names, isLight, colors, gradients, file);
    }

    private static GradientDefinition ParseGradient(JsonElement el, string key)
    {
        JsonElement stopsEl;
        var direction = GradientDirection.Diagonal;
        if (el.ValueKind == JsonValueKind.Array) stopsEl = el;
        else if (el.ValueKind == JsonValueKind.Object && el.TryGetProperty("stops", out stopsEl) && stopsEl.ValueKind == JsonValueKind.Array)
        {
            if (el.TryGetProperty("direction", out var dirEl) && dirEl.ValueKind == JsonValueKind.String)
            {
                direction = dirEl.GetString()!.Trim().ToLowerInvariant() switch
                {
                    "horizontal" => GradientDirection.Horizontal,
                    "vertical" => GradientDirection.Vertical,
                    "diagonal" => GradientDirection.Diagonal,
                    var d => throw new FormatException($"{key} : « direction » doit valoir horizontal, vertical ou diagonal (et non \"{d}\")."),
                };
            }
        }
        else throw new FormatException($"{key} : un dégradé s'écrit {{ \"direction\": \"horizontal\", \"stops\": [\"#FF3D7F\", \"#8B5CF6\"] }}.");

        var raw = stopsEl.EnumerateArray().Select(s => s.ValueKind == JsonValueKind.String ? s.GetString()! : "").ToList();
        if (raw.Count == 0) throw new FormatException($"{key} : le dégradé n'a aucune couleur.");
        var stops = new List<GradientStop>();
        for (var i = 0; i < raw.Count; i++)
        {
            // « #RRGGBB » (positions réparties régulièrement) ou « #RRGGBB 55% »
            var parts = raw[i].Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (parts.Length is 0 or > 2) throw new FormatException($"{key} : « {raw[i]} » n'est pas une couleur de dégradé valide.");
            var color = CheckColor(parts[0], key);
            double offset = raw.Count == 1 ? 0 : (double)i / (raw.Count - 1);
            if (parts.Length == 2)
            {
                var text = parts[1].TrimEnd('%');
                if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var pct) || pct is < 0 or > 100)
                    throw new FormatException($"{key} : position « {parts[1]} » invalide (attendu : de 0% à 100%).");
                offset = pct / 100;
            }
            stops.Add(new GradientStop(color, offset));
        }
        return new GradientDefinition(direction, stops);
    }

    private static string CheckColor(string? value, string key)
    {
        var v = value?.Trim();
        if (v is null || !HexColor.IsMatch(v))
            throw new FormatException($"{key} : « {value} » n'est pas une couleur valide (attendu : #RRGGBB ou #AARRGGBB).");
        return v;
    }

    /// <summary>
    /// Exemple de thème personnel, écrit dans le dossier de l'utilisateur quand il n'y a encore aucun thème :
    /// seules quelques couleurs sont changées, les autres viennent du thème clair.
    /// </summary>
    public const string ExampleTheme = """
        {
          // Exemple de thème personnel. Modifie-le, ou copie-le sous un autre nom pour créer d'autres thèmes.
          // Les couleurs absentes sont reprises du thème intégré de même base ("light" ou "dark").
          // Liste complète des couleurs : voir les fichiers dark.json et light.json du dossier « themes » de LocalConvert.
          // Après une modification, rouvre la liste des thèmes de l'application pour la voir.
          "id": "mon-theme",
          "name": { "fr": "Mon thème", "en": "My theme", "de": "Mein Thema", "es": "Mi tema" },
          "base": "light",
          "colors": {
            "Accent": "#0EA5E9",
            "Accent2": "#6366F1",
            "AccentDark": "#0284C7",
            "AccentLight": "#38BDF8",
            "SelectedItem": "#E0F2FE",
            "SelectedItemHover": "#D3ECFC"
          },
          "gradients": {
            "AccentGradient": { "direction": "diagonal", "stops": ["#0EA5E9", "#6366F1"] },
            "HeaderGradient": { "direction": "horizontal", "stops": ["#DDF2FD", "#E7E8FF 55%", "#F4F4F8"] },
            "NavSelected": { "direction": "horizontal", "stops": ["#DDF2FD", "#E7E8FF"] }
          }
        }
        """;

    /// <summary>Crée le dossier des thèmes de l'utilisateur, avec un exemple s'il ne contient encore aucun thème.</summary>
    public static string PrepareUserFolder()
    {
        Directory.CreateDirectory(UserFolder);
        if (!Directory.EnumerateFiles(UserFolder, "*.json").Any())
            System.IO.File.WriteAllText(Path.Combine(UserFolder, "mon-theme.json"), ExampleTheme);
        return UserFolder;
    }
}
