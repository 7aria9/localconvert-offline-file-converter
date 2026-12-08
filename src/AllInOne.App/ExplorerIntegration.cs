using System.Runtime.InteropServices;
using Microsoft.Win32;
using AllInOne.Core.Shell;

namespace AllInOne.App;

/// <summary>
/// Ajoute ou retire le sous-menu « LocalConvert » du clic droit de l'Explorateur Windows (registre de l'utilisateur,
/// sans droits administrateur). Le contenu du menu est décrit par <see cref="ExplorerMenu"/>.
/// </summary>
internal static class ExplorerIntegration
{
    public static bool IsSupported => OperatingSystem.IsWindows();

    /// <summary>Chemin de LocalConvert.exe (celui qui tourne).</summary>
    private static string ExePath => Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "LocalConvert.exe");

    public static bool IsInstalled
    {
        get
        {
            if (!IsSupported) return false;
            using var key = Registry.CurrentUser.OpenSubKey(ExplorerMenu.StateKey);
            return key is not null;
        }
    }

    public static void Install()
    {
        Remove();
        var exe = ExePath;
        foreach (var entry in ExplorerMenu.Build(exe)) Write(entry.Key, entry.Values);
        Write(ExplorerMenu.StateKey, ExplorerMenu.State(exe));
        NotifyShell();
    }

    public static void Remove()
    {
        if (!IsSupported) return;
        foreach (var key in ExplorerMenu.KeysToDelete()) Registry.CurrentUser.DeleteSubKeyTree(key, throwOnMissingSubKey: false);
        NotifyShell();
    }

    /// <summary>
    /// Refait le menu s'il est inscrit pour un autre emplacement de LocalConvert (dossier déplacé, nouvelle version
    /// décompressée ailleurs), une autre langue ou une ancienne liste d'actions. Sans effet s'il n'est pas inscrit.
    /// </summary>
    public static void RefreshIfNeeded()
    {
        if (!IsSupported) return;
        try
        {
            using (var key = Registry.CurrentUser.OpenSubKey(ExplorerMenu.StateKey))
            {
                if (key is null) return;
                var expected = ExplorerMenu.State(ExePath);
                if (expected.All(kv => string.Equals(key.GetValue(kv.Key) as string, kv.Value, StringComparison.OrdinalIgnoreCase))) return;
            }
            Install();
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            CrashLog.Write(ex, "Mise à jour du menu du clic droit");
        }
    }

    private static void Write(string path, IReadOnlyDictionary<string, string> values)
    {
        using var key = Registry.CurrentUser.CreateSubKey(path, writable: true);
        foreach (var (name, value) in values) key.SetValue(name, value, RegistryValueKind.String);
    }

    /// <summary>Prévient l'Explorateur que les associations ont changé.</summary>
    private static void NotifyShell()
    {
        try { SHChangeNotify(0x08000000 /* SHCNE_ASSOCCHANGED */, 0, IntPtr.Zero, IntPtr.Zero); }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { /* pas sous Windows */ }
    }

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(int eventId, uint flags, IntPtr item1, IntPtr item2);
}
