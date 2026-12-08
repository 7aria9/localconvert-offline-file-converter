using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Platform.Storage;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using AllInOne.Core.Localization;
using AllInOne.Core.Themes;

namespace AllInOne.App;

public partial class MainWindow : Window
{
    private CancellationTokenSource? _cancel;

    public MainWindow()
    {
        InitializeComponent();
        foreach (var (code, name) in L.Languages)
            LanguageBox.Items.Add(new ComboBoxItem { Content = name, Tag = code });
        LanguageBox.SelectedIndex = L.Languages.ToList().FindIndex(l => l.Code == L.Language);
        LanguageBox.SelectionChanged += Language_Changed;
        FillThemeBox();
        ThemeBox.SelectionChanged += Theme_Changed;
        // Les fichiers de thème sont relus à chaque ouverture de la liste : une modification se voit tout de suite.
        ThemeBox.DropDownOpened += (_, _) => { if (ThemeManager.Reload()) FillThemeBox(); };
        Translator.Apply(this);
        BuildHelpMenu();
        VersionText.Text = "v" + AppVersion;
        // « LocalConvert v1.0.N : PDF, images… » (la version juste après le nom, dans toutes les langues)
        Title = Title is { } t && t.StartsWith("LocalConvert", StringComparison.Ordinal)
            ? t.Insert("LocalConvert".Length, " v" + AppVersion)
            : $"LocalConvert v{AppVersion}";
    }

    /// <summary>Version de l'application (1.0.N), fixée par la publication (-p:Version=...).</summary>
    internal static string AppVersion { get; } =
        typeof(MainWindow).Assembly.GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "?";

    /// <summary>Change de langue : la fenêtre est reconstruite dans la nouvelle langue, au même endroit.</summary>
    private void Language_Changed(object? sender, SelectionChangedEventArgs e)
    {
        if (LanguageBox.SelectedItem is not ComboBoxItem { Tag: string code } || code == L.Language) return;
        Settings.Language = code;
        L.SetLanguage(code);
        ExplorerIntegration.RefreshIfNeeded(); // textes du menu du clic droit dans la nouvelle langue
        var page = Pages.Children.ToList().FindIndex(c => c.IsVisible);
        var replacement = new MainWindow
        {
            WindowStartupLocation = WindowStartupLocation.Manual,
            Position = Position,
            Width = Width,
            Height = Height,
            WindowState = WindowState,
        };
        replacement.SelectPage(page);
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop) desktop.MainWindow = replacement;
        replacement.Show();
        _help?.Close();
        Close();
    }

    private bool _fillingThemes;

    /// <summary>Remplit la liste des thèmes (nom dans la langue de l'application) et signale les fichiers ignorés.</summary>
    private void FillThemeBox()
    {
        _fillingThemes = true;
        ThemeBox.Items.Clear();
        foreach (var theme in ThemeManager.Themes)
            ThemeBox.Items.Add(new ComboBoxItem { Content = theme.Name(L.Language), Tag = theme.Id });
        ThemeBox.SelectedIndex = ThemeManager.Themes.ToList().FindIndex(t => t.Id == ThemeManager.Current.Id);
        _fillingThemes = false;
        if (ThemeManager.Errors.Count > 0)
            StatusText.Text = L.T("Thème ignoré, fichier invalide : {0}", ThemeManager.Errors[0]);
    }

    /// <summary>Change de thème : immédiat, sans reconstruire la fenêtre (les couleurs sont des DynamicResource).</summary>
    private void Theme_Changed(object? sender, SelectionChangedEventArgs e)
    {
        if (_fillingThemes || ThemeBox.SelectedItem is not ComboBoxItem { Tag: string id }) return;
        if (ThemeManager.Find(id) is not { } theme || theme.Id == ThemeManager.Current.Id) return;
        ThemeManager.Apply(theme);
        Settings.Theme = theme.Id;
    }

    /// <summary>Ouvre le dossier des thèmes personnels (créé avec un exemple la première fois).</summary>
    private async Task OpenThemeFolderAsync()
    {
        try
        {
            var folder = ThemeCatalog.PrepareUserFolder();
            if (ThemeManager.Reload()) FillThemeBox();
            await Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(folder));
            await Dialog.Show(this, L.T("Chaque fichier .json de ce dossier est un thème :\n{0}\n\nModifie l'exemple « mon-theme.json » ou copie-le sous un autre nom. Les couleurs que tu ne précises pas sont reprises du thème clair ou sombre (selon « base »). Rouvre la liste des thèmes pour voir tes changements.", folder),
                L.T("Créer ton propre thème"), MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            await Dialog.Show(this, ex.Message, "LocalConvert", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private HelpWindow? _help;

    /// <summary>Menu « Aide » de l'en-tête : aide de l'écran affiché (F1), guide complet et « À propos ».</summary>
    private void BuildHelpMenu()
    {
        var screenHelp = new MenuItem { Header = L.T("Aide sur cet écran"), InputGesture = new KeyGesture(Key.F1) };
        screenHelp.Click += (_, _) => ShowHelp(HelpContent.TopicForPage(CurrentPage));
        var guide = new MenuItem { Header = L.T("Guide d'utilisation") };
        guide.Click += (_, _) => ShowHelp(0);
        var faq = new MenuItem { Header = L.T("Questions fréquentes") };
        faq.Click += (_, _) => ShowHelp(int.MaxValue);
        var themes = new MenuItem { Header = L.T("Créer ton propre thème…") };
        themes.Click += async (_, _) => await OpenThemeFolderAsync();
        var about = new MenuItem { Header = L.T("À propos de LocalConvert") };
        about.Click += async (_, _) => await new AboutWindow().ShowDialog(this);
        var menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedRight };
        menu.Items.Add(screenHelp);
        menu.Items.Add(guide);
        menu.Items.Add(faq);
        menu.Items.Add(new Separator());
        menu.Items.Add(themes);
        if (ExplorerIntegration.IsSupported) menu.Items.Add(BuildExplorerMenuItem());
        menu.Items.Add(about);
        HelpButton.Flyout = menu;
        KeyBindings.Add(new KeyBinding
        {
            Gesture = new KeyGesture(Key.F1),
            Command = new RelayCommand(() => ShowHelp(HelpContent.TopicForPage(CurrentPage))),
        });
    }

    /// <summary>Case « Conversions dans le clic droit de Windows » : ajoute ou retire le sous-menu de l'Explorateur.</summary>
    private MenuItem BuildExplorerMenuItem()
    {
        var item = new MenuItem
        {
            Header = L.T("Conversions dans le clic droit de Windows"),
            ToggleType = MenuItemToggleType.CheckBox,
            IsChecked = ExplorerIntegration.IsInstalled,
        };
        item.Click += async (_, _) =>
        {
            var install = !ExplorerIntegration.IsInstalled;
            try
            {
                if (install) ExplorerIntegration.Install(); else ExplorerIntegration.Remove();
                item.IsChecked = ExplorerIntegration.IsInstalled;
                await Dialog.Show(this, install
                        ? L.T("C'est fait : fais un clic droit sur une image, un PDF, une vidéo ou un son dans l'Explorateur, puis choisis « LocalConvert ».\n\nSous Windows 11, le menu se trouve dans « Afficher plus d'options » (ou Maj + clic droit).\n\nLe résultat est enregistré à côté du fichier d'origine. Si tu déplaces le dossier de LocalConvert, ouvre l'application une fois pour mettre le menu à jour.")
                        : L.T("Le menu LocalConvert a été retiré du clic droit."),
                    L.T("Clic droit de Windows"), MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                item.IsChecked = ExplorerIntegration.IsInstalled;
                CrashLog.Write(ex, "Menu du clic droit");
                await Dialog.Show(this, ex.Message, "LocalConvert", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        };
        return item;
    }

    private int CurrentPage => Pages.Children.ToList().FindIndex(c => c.IsVisible);

    /// <summary>Ouvre l'aide sur la rubrique demandée (une seule fenêtre d'aide, ramenée au premier plan si déjà ouverte).</summary>
    internal HelpWindow ShowHelp(int topic)
    {
        if (_help is null)
        {
            _help = new HelpWindow();
            _help.Closed += (_, _) => _help = null;
            _help.Show(this);
        }
        _help.SelectTopic(topic);
        _help.Activate();
        return _help;
    }

    /// <summary>Commande minimale pour les raccourcis clavier.</summary>
    private sealed class RelayCommand(Action action) : System.Windows.Input.ICommand
    {
        public event EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? parameter) => true;
        public void Execute(object? parameter) => action();
    }

    private void SelectPage(int index)
    {
        if (index < 0) return;
        var buttons = Nav.GetLogicalDescendants().OfType<RadioButton>().ToList();
        if (index < buttons.Count) buttons[index].IsChecked = true;
    }

    private void Nav_Checked(object? sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { IsChecked: true, Tag: string tag }) ShowPage(int.Parse(tag));
    }

    private void ShowPage(int index)
    {
        if (Pages is null) return; // pendant InitializeComponent
        for (var i = 0; i < Pages.Children.Count; i++) Pages.Children[i].IsVisible = i == index;
    }

    /// <summary>
    /// Test de démarrage : affiche chaque écran (avec des lignes d'exemple dans chaque état pour les listes)
    /// pour que leurs modèles XAML soient réellement construits, et en enregistre éventuellement une capture.
    /// </summary>
    internal async Task RenderEveryPageForSmokeTestAsync(string? screenshotDirectory)
    {
        if (screenshotDirectory is not null) Directory.CreateDirectory(screenshotDirectory);
        var names = new[] { "1-images-pdf", "2-modifier", "3-compresser", "4-decouper", "5-pdf-images", "6-pdf-documents", "7-images", "8-videos", "9-sons" };
        for (var i = 0; i < Pages.Children.Count; i++)
        {
            if (Pages.Children[i] is Views.IMediaListView media) media.AddSmokeTestSamples();
            SelectPage(i); // coche aussi le bouton de navigation, pour des captures fidèles
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
            UpdateLayout();
            await Task.Delay(150);
            if (screenshotDirectory is not null)
            {
                var size = new PixelSize((int)Bounds.Width, (int)Bounds.Height);
                using var bitmap = new RenderTargetBitmap(size);
                bitmap.Render(this);
                bitmap.Save(Path.Combine(screenshotDirectory, (i < names.Length ? names[i] : $"page{i + 1}") + ".png"));
            }
        }

        // Conversion d'images en ICO : le choix des tailles doit s'afficher.
        var images = Pages.Children.OfType<Views.ConvertImagesView>().First();
        SelectPage(Pages.Children.IndexOf(images));
        images.SelectIconFormatForSmokeTest();
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
        UpdateLayout();
        if (screenshotDirectory is not null) Capture(this, Path.Combine(screenshotDirectory, "7-images-ico.png"));
        // Fenêtre de cadrage, sur une image non carrée (une capture de la fenêtre principale).
        var sample = Path.Combine(Path.GetTempPath(), $"localconvert-smoke-{Environment.ProcessId}.png");
        Capture(this, sample);
        try
        {
            var crop = IconCropWindow.ForSmokeTest(sample);
            crop.Show(this);
            await Task.Delay(150);
            crop.UpdateLayout();
            if (screenshotDirectory is not null) Capture(crop, Path.Combine(screenshotDirectory, "7-images-cadrage.png"));
            crop.Close();
        }
        finally
        {
            File.Delete(sample);
        }
        images.SelectIconFormatForSmokeTest(false);
        SelectPage(0);

        // Réordonner une longue liste (Monter, Descendre, Au début, À la fin) ne doit pas planter.
        await Pages.Children.OfType<Views.ImagesToPdfView>().First().ExerciseReorderForSmokeTestAsync();

        // Aide (chaque rubrique) et « À propos »
        var help = ShowHelp(0);
        for (var t = 0; t < help.TopicCount; t++)
        {
            help.SelectTopic(t);
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
            help.UpdateLayout();
            if (screenshotDirectory is not null && t is 0 or 7) Capture(help, Path.Combine(screenshotDirectory, $"aide-{t}.png"));
        }
        help.Close();
        var about = new AboutWindow();
        about.Show(this);
        await Task.Delay(150);
        about.UpdateLayout();
        if (screenshotDirectory is not null) Capture(about, Path.Combine(screenshotDirectory, "a-propos.png"));
        about.Close();

        // Petite fenêtre des conversions lancées depuis le clic droit de l'Explorateur (sans fichier : rien n'est converti).
        var quick = new QuickActionWindow(Core.Shell.QuickActions.Find("image-png")!, []);
        quick.Show(this);
        await Task.Delay(150);
        quick.ShowSmokeTestSample();
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
        quick.UpdateLayout();
        if (screenshotDirectory is not null) Capture(quick, Path.Combine(screenshotDirectory, "clic-droit.png"));
        quick.Close();

        // Chaque thème : appliqué à la fenêtre principale (et capturé), puis retour au thème de départ.
        var initial = ThemeManager.Current;
        foreach (var theme in ThemeManager.Themes)
        {
            ThemeManager.Apply(theme);
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
            UpdateLayout();
            if (screenshotDirectory is not null) Capture(this, Path.Combine(screenshotDirectory, $"theme-{theme.Id}.png"));
        }
        ThemeManager.Apply(initial);
    }

    private static void Capture(Window window, string file)
    {
        using var bitmap = new RenderTargetBitmap(new PixelSize((int)window.Bounds.Width, (int)window.Bounds.Height));
        bitmap.Render(window);
        bitmap.Save(file);
    }

    /// <summary>
    /// Exécute une tâche longue en arrière-plan : désactive l'interface, affiche la progression
    /// et présente les erreurs à l'utilisateur. Renvoie true si la tâche s'est terminée sans erreur.
    /// Avec <paramref name="cancellable"/>, un bouton « Arrêter » permet d'interrompre la tâche
    /// (le jeton est passé en second paramètre de <paramref name="work"/>).
    /// </summary>
    public Task<bool> RunBusyAsync(string message, Func<IProgress<double>, Task> work, string? successMessage = null) =>
        RunBusyAsync(message, (p, _) => work(p), successMessage, cancellable: false);

    public async Task<bool> RunBusyAsync(string message, Func<IProgress<double>, CancellationToken, Task> work,
        string? successMessage, bool cancellable)
    {
        Pages.IsEnabled = Nav.IsEnabled = LanguageBox.IsEnabled = ThemeBox.IsEnabled = false;
        StatusText.Text = message;
        Progress.Value = 0;
        Progress.IsVisible = true;
        _cancel = new CancellationTokenSource();
        CancelButton.IsVisible = cancellable;
        CancelButton.IsEnabled = true;
        var progress = new Progress<double>(v => Progress.Value = v);
        try
        {
            await work(progress, _cancel.Token);
            StatusText.Text = successMessage ?? L.T("Terminé.");
            return true;
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = L.T("Arrêté.");
            return false;
        }
        catch (Exception ex)
        {
            StatusText.Text = L.T("Échec : ") + ex.Message.Split('\n')[0];
            CrashLog.Write(ex, message);
            await Dialog.Show(this, ex.Message, "LocalConvert", MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
        finally
        {
            _cancel.Dispose();
            _cancel = null;
            CancelButton.IsVisible = false;
            Progress.IsVisible = false;
            Pages.IsEnabled = Nav.IsEnabled = LanguageBox.IsEnabled = ThemeBox.IsEnabled = true;
        }
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e)
    {
        _cancel?.Cancel();
        CancelButton.IsEnabled = false;
        StatusText.Text = L.T("Arrêt en cours…");
    }

    public void SetStatus(string text) => StatusText.Text = text;

    /// <summary>Propose d'ouvrir le fichier ou le dossier produit (Explorateur, Finder ou gestionnaire de fichiers).</summary>
    public async Task OfferToOpen(string path, string what)
    {
        var answer = await Dialog.Show(this, L.T("{0}\n\nVoulez-vous l'ouvrir ?", what), L.T("C'est fait !"),
            MessageBoxButton.YesNo, MessageBoxImage.Information, MessageBoxResult.Yes);
        if (answer != MessageBoxResult.Yes) return;
        try
        {
            var opened = Directory.Exists(path) ? await Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(path))
                : File.Exists(path) && await Launcher.LaunchFileInfoAsync(new FileInfo(path));
            if (!opened) await Dialog.Show(this, L.T("Impossible de l'ouvrir automatiquement :\n{0}", path), "LocalConvert");
        }
        catch (Exception ex)
        {
            await Dialog.Show(this, ex.Message, "LocalConvert", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    public static MainWindow Of(Visual child) =>
        TopLevel.GetTopLevel(child) as MainWindow
        ?? (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow as MainWindow
        ?? throw new InvalidOperationException("Fenêtre principale introuvable.");
}
