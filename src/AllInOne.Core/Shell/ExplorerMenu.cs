using AllInOne.Core.Localization;

namespace AllInOne.Core.Shell;

/// <summary>Une clé de registre à créer, relative à HKEY_CURRENT_USER, avec ses valeurs texte ("" = valeur par défaut).</summary>
public sealed record RegistryEntry(string Key, IReadOnlyDictionary<string, string> Values);

/// <summary>
/// Sous-menu « LocalConvert » du clic droit de l'Explorateur Windows. Il est inscrit pour l'utilisateur seulement
/// (HKCU, sans droits administrateur), sous SystemFileAssociations : il apparaît donc quel que soit le programme
/// qui ouvre ces fichiers, sans modifier les associations existantes.
/// Sous Windows 11, il se trouve dans « Afficher plus d'options » (le menu court est réservé aux applications empaquetées).
/// </summary>
public static class ExplorerMenu
{
    /// <summary>Nom de la commande sous « shell » de chaque extension.</summary>
    public const string VerbName = "LocalConvert";

    /// <summary>Clé où l'on retient le chemin et la langue de l'inscription, pour la mettre à jour quand ils changent.</summary>
    public const string StateKey = @"Software\LocalConvert\ExplorerMenu";

    public static string ExtensionKey(string extension) =>
        $@"Software\Classes\SystemFileAssociations\{extension}\shell\{VerbName}";

    /// <summary>Clés à créer pour <paramref name="exePath"/> (LocalConvert.exe), dans la langue en cours.</summary>
    public static IReadOnlyList<RegistryEntry> Build(string exePath)
    {
        var entries = new List<RegistryEntry>();
        foreach (var extension in QuickActions.AllExtensions)
        {
            var actions = QuickActions.For(extension);
            if (actions.Count == 0) continue;
            var root = ExtensionKey(extension);
            entries.Add(new RegistryEntry(root, new Dictionary<string, string>
            {
                ["MUIVerb"] = "LocalConvert",
                ["Icon"] = $"\"{exePath}\",0",
                // SubCommands vide : les commandes du sous-menu sont dans la sous-clé « shell ».
                ["SubCommands"] = "",
            }));
            for (var i = 0; i < actions.Count; i++)
            {
                var action = actions[i];
                // Le préfixe numérique fixe l'ordre : Windows trie les sous-clés par nom.
                var verb = $@"{root}\shell\{i + 1:00}-{action.Id}";
                entries.Add(new RegistryEntry(verb, new Dictionary<string, string>
                {
                    ["MUIVerb"] = action.Label,
                    // « Player » : le menu reste proposé même quand plus de 15 fichiers sont sélectionnés.
                    ["MultiSelectModel"] = "Player",
                }));
                entries.Add(new RegistryEntry(verb + @"\command", new Dictionary<string, string>
                {
                    [""] = Command(exePath, action),
                }));
            }
        }
        return entries;
    }

    /// <summary>Ligne de commande d'une action. L'Explorateur lance une fois le programme par fichier sélectionné.</summary>
    public static string Command(string exePath, QuickAction action) => $"\"{exePath}\" --action {action.Id} \"%1\"";

    /// <summary>Clés à supprimer (avec leurs sous-clés) pour retirer le menu.</summary>
    public static IEnumerable<string> KeysToDelete() =>
        QuickActions.AllExtensions.Select(ExtensionKey).Append(StateKey);

    /// <summary>Valeurs retenues dans <see cref="StateKey"/> : une inscription faite avec d'autres valeurs est à refaire.</summary>
    public static IReadOnlyDictionary<string, string> State(string exePath) => new Dictionary<string, string>
    {
        ["Path"] = exePath,
        ["Language"] = L.Language,
        ["Version"] = MenuVersion,
    };

    /// <summary>À augmenter quand la liste des actions change, pour que les menus déjà inscrits soient refaits.</summary>
    private const string MenuVersion = "1";
}
