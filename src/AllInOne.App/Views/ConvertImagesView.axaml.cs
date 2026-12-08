using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using System.Collections.ObjectModel;
using AllInOne.Core;
using AllInOne.Core.Images;
using AllInOne.Core.Localization;

namespace AllInOne.App.Views;

public partial class ConvertImagesView : UserControl
{
    private readonly ObservableCollection<FileItem> _items = new();

    public ConvertImagesView()
    {
        InitializeComponent();
        Files.ItemsSource = _items;
        _items.CollectionChanged += (_, _) => EmptyHint.IsVisible = _items.Count == 0;
        foreach (var size in IconSizes.Standard)
            IconSizesPanel.Children.Add(new CheckBox { Content = size.ToString(), Tag = size, IsChecked = true, MinWidth = 64, Margin = new Avalonia.Thickness(0, 0, 4, 4) });
        FormatChoices.Fill(Format, ImageFormatKind.Jpeg, includeIcon: true);
        ListTools.EnableDragDrop(Files, _items, AddFiles);
        Files.DoubleTapped += (_, _) => { if (CropButton.IsVisible) Crop_Click(null, new RoutedEventArgs()); };
    }

    private async void Crop_Click(object? sender, RoutedEventArgs e)
    {
        var owner = MainWindow.Of(this);
        var item = Files.SelectedItem as FileItem ?? _items.FirstOrDefault();
        if (item is null) { await Dialog.Show(owner, L.T("Ajoutez au moins une image."), "LocalConvert"); return; }
        try
        {
            var framing = await IconCropWindow.ShowAsync(owner, item.Path, item.IconFraming ?? new IconFraming(null, false));
            if (framing is not null) item.IconFraming = framing;
        }
        catch (Exception ex)
        {
            await Dialog.Show(owner, L.T("Impossible d'ouvrir cette image : {0}", ex.Message), "LocalConvert", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void AddFiles(string[] paths, int index)
    {
        var added = paths.Where(ImageFormats.IsSupportedImage).Select(p => new FileItem(p)).ToList();
        index = Math.Clamp(index, 0, _items.Count);
        for (var i = 0; i < added.Count; i++) _items.Insert(index + i, added[i]);
        if (string.IsNullOrWhiteSpace(OutputDir.Text) && added.Count > 0)
            OutputDir.Text = Path.Combine(added[0].Folder, "converties");
        _ = Thumbnails.LoadImageThumbnailsAsync(added);
    }

    private void Format_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (Quality is null || IconPanel is null || CropButton is null) return; // appelé pendant InitializeComponent
        var format = FormatChoices.Selected(Format);
        Quality.IsEnabled = QualityLabel.IsEnabled = format.SupportsQuality();
        var icon = format == ImageFormatKind.Ico;
        IconPanel.IsVisible = CropButton.IsVisible = icon;
        // Une icône a ses propres tailles : la qualité et les dimensions maximales ne s'appliquent pas.
        foreach (var control in new Control?[] { QualityLabel, Quality.Parent as Control, MaxWidthLabel, MaxWidthBox, MaxHeightLabel, MaxHeightBox })
            if (control is not null) control.IsVisible = !icon;
    }

    /// <summary>Test de démarrage : choisit le format ICO (ou revient au JPEG) pour afficher le choix des tailles.</summary>
    internal void SelectIconFormatForSmokeTest(bool icon = true) =>
        FormatChoices.Fill(Format, icon ? ImageFormatKind.Ico : ImageFormatKind.Jpeg, includeIcon: true);

    private async void Add_Click(object? sender, RoutedEventArgs e) =>
        AddFiles((await Dialogs.OpenFiles(this, L.T("Choisir des images"), true, Dialogs.Images)), _items.Count);

    private void Remove_Click(object? sender, RoutedEventArgs e) => ListTools.RemoveSelected(Files, _items);
    private void Clear_Click(object? sender, RoutedEventArgs e) => _items.Clear();

    private async void BrowseOutput_Click(object? sender, RoutedEventArgs e)
    {
        var folder = await Dialogs.PickFolder(this, L.T("Dossier où enregistrer les images converties"), OutputDir.Text);
        if (folder is not null) OutputDir.Text = folder;
    }

    private static bool TryParseSize(string text, out int? value)
    {
        value = null;
        if (string.IsNullOrWhiteSpace(text)) return true;
        if (int.TryParse(text.Trim(), out var v) && v > 0) { value = v; return true; }
        return false;
    }

    private async void Convert_Click(object? sender, RoutedEventArgs e)
    {
        var owner = MainWindow.Of(this);
        if (_items.Count == 0) { await Dialog.Show(owner, L.T("Ajoutez au moins une image."), "LocalConvert"); return; }
        var outputDir = OutputDir.Text.Trim();
        if (outputDir.Length == 0) { await Dialog.Show(owner, L.T("Choisissez un dossier de sortie."), "LocalConvert"); return; }
        if (!TryParseSize(MaxWidthBox.Text, out var maxW) || !TryParseSize(MaxHeightBox.Text, out var maxH))
        {
            await Dialog.Show(owner, L.T("Les dimensions maximales doivent être des nombres entiers positifs."), "LocalConvert");
            return;
        }

        var format = FormatChoices.Selected(Format);
        var iconSizes = IconSizesPanel.Children.OfType<CheckBox>().Where(c => c.IsChecked == true).Select(c => (int)c.Tag!).ToList();
        if (format == ImageFormatKind.Ico && iconSizes.Count == 0)
        {
            await Dialog.Show(owner, L.T("Choisis au moins une taille d'icône."), "LocalConvert");
            return;
        }
        var options = new ImageConversionOptions
        {
            Quality = (int)Quality.Value,
            MaxWidth = format == ImageFormatKind.Ico ? null : maxW,
            MaxHeight = format == ImageFormatKind.Ico ? null : maxH,
            IcoSizes = iconSizes,
        };
        var paths = _items.Select(i => i.Path).ToList();
        var framings = _items.GroupBy(i => i.Path).ToDictionary(g => g.Key, g => g.First().IconFraming);
        ImageConversionOptions OptionsFor(string path) => framings.GetValueOrDefault(path) is { } f
            ? options with { IconCrop = f.Crop, IconWholeImage = f.WholeImage }
            : options;
        var window = MainWindow.Of(this);
        var ok = await window.RunBusyAsync(L.T("Conversion de {0} image(s)…", paths.Count),
            p => Task.Run(() => ImageConverter.ConvertMany(paths, outputDir, format, OptionsFor, p)),
            L.T("Images converties dans {0}", outputDir));
        if (ok) await window.OfferToOpen(outputDir, L.T("{0} image(s) convertie(s) dans {1}.", paths.Count, outputDir));
    }
}
