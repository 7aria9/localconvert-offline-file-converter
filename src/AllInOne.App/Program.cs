using Avalonia;
using AllInOne.Core.Shell;

namespace AllInOne.App;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        App.InstallGlobalHandlers(args);
        FileQueue? queue = null;
        try
        {
            // Clic droit de l'Explorateur : « LocalConvert.exe --action <id> <fichier> ». Les lancements suivants de la même
            // action confient leur fichier au premier et se ferment aussitôt, sans ouvrir de fenêtre.
            if (QuickLaunch(args) is { } quick)
            {
                queue = FileQueue.Join(quick.Action.Id, quick.Files);
                if (queue is null) return 0;
                App.Quick = (quick.Action, quick.Files, queue);
            }
            return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        catch (Exception ex)
        {
            App.ReportFatal(ex, "Démarrage de l'application");
            return 1;
        }
        finally
        {
            queue?.Dispose();
        }
    }

    /// <summary>Action et fichiers de « --action &lt;id&gt; &lt;fichier...&gt; », ou null pour un lancement normal.</summary>
    private static (QuickAction Action, string[] Files)? QuickLaunch(string[] args)
    {
        var i = Array.FindIndex(args, a => a.Equals("--action", StringComparison.OrdinalIgnoreCase));
        if (i < 0 || i + 1 >= args.Length) return null;
        var action = QuickActions.Find(args[i + 1])
                     ?? throw new ArgumentException($"LocalConvert : action inconnue « {args[i + 1]} ».");
        var files = args.Skip(i + 2).Where(a => !a.StartsWith("--", StringComparison.Ordinal)).ToArray();
        return files.Length == 0 ? null : (action, files);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .With(new MacOSPlatformOptions { ShowInDock = true })
            .LogToTrace();
}
