using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using AllInOne.Core;
using AllInOne.Core.Localization;
using AllInOne.Core.Shell;
using AllInOne.Core.Video;

namespace AllInOne.App;

/// <summary>
/// Petite fenêtre d'une conversion lancée depuis le clic droit de l'Explorateur : elle traite les fichiers reçus
/// (le sien et ceux des autres lancements, voir <see cref="FileQueue"/>), un par un, puis affiche le résultat.
/// </summary>
internal sealed class QuickActionWindow : Window
{
    /// <summary>Pour une action qui combine les fichiers, on attend ce délai sans nouveau fichier avant de commencer.</summary>
    private static readonly TimeSpan CollectDelay = TimeSpan.FromMilliseconds(1500);

    private readonly QuickAction _action;
    private readonly List<string> _pending = new();
    private readonly HashSet<string> _seen = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _outputs = new();
    private readonly CancellationTokenSource _cancel = new();
    private DateTime _lastArrival = DateTime.UtcNow;
    private int _total, _done, _failed;
    private bool _running;

    private readonly TextBlock _status = new() { TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 0, 8) };
    private readonly ProgressBar _progress = new() { Minimum = 0, Maximum = 1, Height = 6, Margin = new Thickness(0, 0, 0, 12) };
    private readonly StackPanel _results = new();
    private readonly Button _stop = new() { Content = L.T("Arrêter") };
    private readonly Button _open = new() { Content = L.T("📂  Ouvrir le dossier"), IsVisible = false };
    private readonly Button _close = new()
    {
        Content = L.T("Fermer"), IsVisible = false, IsDefault = true, IsCancel = true, MinWidth = 96,
        HorizontalContentAlignment = HorizontalAlignment.Center, Classes = { "primary" },
    };

    public QuickActionWindow(QuickAction action, IEnumerable<string> files)
    {
        _action = action;
        Title = $"LocalConvert : {action.Label}";
        Icon = ThemeBrush.Icon();
        Width = 540;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        this.Themed(BackgroundProperty, "Surface");

        var content = new StackPanel { Margin = new Thickness(24, 20, 24, 18) };
        content.Children.Add(new TextBlock { Text = action.Label, FontSize = 18, FontWeight = FontWeight.Bold, Margin = new Thickness(0, 0, 0, 10) });
        content.Children.Add(_status.Themed(TextBlock.ForegroundProperty, "TextDim"));
        content.Children.Add(_progress);
        content.Children.Add(new ScrollViewer { Content = _results, MaxHeight = 180 });

        var bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8, Margin = new Thickness(0, 14, 0, 0) };
        _stop.Click += (_, _) => { _cancel.Cancel(); _stop.IsEnabled = false; _status.Text = L.T("Arrêt en cours…"); };
        _open.Click += async (_, _) => await OpenFolderAsync();
        _close.Click += (_, _) => Close();
        bar.Children.Add(_stop);
        bar.Children.Add(_open);
        bar.Children.Add(_close);
        content.Children.Add(bar);

        var frame = new DockPanel();
        var stripe = new Border { Height = 4 }.Themed(Border.BackgroundProperty, "AccentGradient");
        DockPanel.SetDock(stripe, Dock.Top);
        frame.Children.Add(stripe);
        frame.Children.Add(content);
        Content = frame;

        AddNow(files);
        Opened += async (_, _) => await RunAsync();
        Closing += (_, _) => _cancel.Cancel();
    }

    /// <summary>Ajoute des fichiers à traiter (appelable depuis n'importe quel thread).</summary>
    public void Add(IEnumerable<string> files) => Dispatcher.UIThread.Post(() =>
    {
        if (AddNow(files) && !_running && IsVisible) _ = RunAsync(); // fichiers arrivés après la fin : on reprend
    });

    private bool AddNow(IEnumerable<string> files)
    {
        var added = false;
        foreach (var file in files)
        {
            if (!_seen.Add(Path.GetFullPath(file))) continue;
            _pending.Add(file);
            _total++;
            added = true;
        }
        if (!added) return false;
        _lastArrival = DateTime.UtcNow;
        UpdateStatus();
        return true;
    }

    private void UpdateStatus(string? current = null)
    {
        if (_action.CombinesFiles)
            _status.Text = current ?? L.T("{0} fichier(s) sélectionné(s)", _total);
        else
            _status.Text = current is null ? L.T("{0} sur {1}", _done, _total) : L.T("{0} sur {1} : {2}", _done + 1, _total, current);
    }

    private async Task RunAsync()
    {
        if (_running) return;
        _running = true;
        _stop.IsVisible = _stop.IsEnabled = true;
        _open.IsVisible = _close.IsVisible = false;
        try
        {
            if (_action.NeedsFfmpeg && !await EnsureFfmpegAsync())
            {
                _failed += _pending.Count;
                AddResult(false, L.T("Conversion annulée : FFmpeg n'est pas installé."));
                _pending.Clear();
                return;
            }

            if (_action.CombinesFiles)
            {
                // L'Explorateur lance un programme par fichier : on attend que tous soient arrivés.
                while (DateTime.UtcNow - _lastArrival < CollectDelay) await Task.Delay(150);
                if (_pending.Count == 0) return;
                var files = _pending.OrderBy(Path.GetFileName, NaturalComparer.Instance).ToList();
                _pending.Clear();
                UpdateStatus(L.T("{0} fichier(s) en cours…", files.Count));
                await RunOneAsync(files, Path.GetFileName(files[0]));
            }
            else
            {
                while (_pending.Count > 0 && !_cancel.IsCancellationRequested)
                {
                    var file = _pending[0];
                    _pending.RemoveAt(0);
                    UpdateStatus(Path.GetFileName(file));
                    await RunOneAsync([file], Path.GetFileName(file));
                    _done++;
                }
            }
        }
        finally
        {
            _running = false;
            Finish();
        }
    }

    private async Task RunOneAsync(IReadOnlyList<string> files, string name)
    {
        var progress = new Progress<double>(v => _progress.Value = (_action.CombinesFiles ? v : (_done + v) / Math.Max(1, _total)));
        try
        {
            _cancel.Token.ThrowIfCancellationRequested();
            var output = await QuickActions.RunAsync(_action, files, progress, _cancel.Token);
            _outputs.Add(output);
            AddResult(true, $"{name}  →  {Path.GetFileName(output)}");
        }
        catch (OperationCanceledException)
        {
            _failed++;
            AddResult(false, L.T("{0} : arrêté", name));
        }
        catch (Exception ex)
        {
            _failed++;
            CrashLog.Write(ex, $"{_action.Id} : {name}");
            AddResult(false, $"{name} : {ex.Message.Split('\n')[0]}");
        }
    }

    private void AddResult(bool ok, string text)
    {
        _results.Children.Add(new TextBlock
        {
            Text = (ok ? "✔  " : "✖  ") + text, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1),
        }.Themed(TextBlock.ForegroundProperty, ok ? "Success" : "Danger"));
    }

    private void Finish()
    {
        _progress.Value = 1;
        _stop.IsVisible = false;
        _close.IsVisible = true;
        _open.IsVisible = _outputs.Count > 0;
        _status.Text = _failed == 0
            ? L.T("C'est fait ! Le résultat est enregistré à côté du fichier d'origine.")
            : L.T("{0} réussi(s), {1} en échec.", _outputs.Count, _failed);
        _close.Focus();
        Activate();
    }

    /// <summary>Ouvre le dossier du dernier résultat (le dossier créé lui-même pour un découpage ou des images).</summary>
    private async Task OpenFolderAsync()
    {
        var last = _outputs[^1];
        var folder = Directory.Exists(last) ? last : Path.GetDirectoryName(last)!;
        try
        {
            if (!await Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(folder)))
                await Dialog.Show(this, L.T("Impossible de l'ouvrir automatiquement :\n{0}", folder), "LocalConvert");
        }
        catch (Exception ex)
        {
            await Dialog.Show(this, ex.Message, "LocalConvert", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    /// <summary>Vérifie que FFmpeg est là, en proposant de le télécharger sous Windows.</summary>
    private async Task<bool> EnsureFfmpegAsync()
    {
        if (FfmpegLocator.Find() is not null) return true;
        if (!FfmpegDownloader.IsSupportedPlatform)
        {
            await Dialog.Show(this, L.T("La conversion utilise FFmpeg, un logiciel libre séparé, qui n'est pas encore installé.\n\n") +
                                    FfmpegDownloader.InstallHint, L.T("Installer FFmpeg"), MessageBoxButton.OK, MessageBoxImage.Information);
            return false;
        }
        var answer = await Dialog.Show(this,
            L.T("La conversion utilise FFmpeg, un logiciel libre séparé.\n\nLe télécharger maintenant ? (environ 200 Mo, une seule fois)"),
            L.T("Installer FFmpeg"), MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes);
        if (answer != MessageBoxResult.Yes) return false;
        _status.Text = L.T("Téléchargement de FFmpeg (environ 200 Mo)…");
        try
        {
            await FfmpegDownloader.DownloadAsync(new Progress<double>(v => _progress.Value = v), _cancel.Token);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            CrashLog.Write(ex, "Téléchargement de FFmpeg");
            await Dialog.Show(this, ex.Message, "LocalConvert", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        catch (OperationCanceledException)
        {
        }
        _progress.Value = 0;
        return FfmpegLocator.Find() is not null;
    }

    /// <summary>Remplit la fenêtre d'exemples de résultats, pour le test de démarrage (capture d'écran).</summary>
    internal void ShowSmokeTestSample()
    {
        _pending.Clear();
        _total = 3;
        _done = 2;
        _progress.Value = 0.66;
        UpdateStatus("vacances-03.heic");
        AddResult(true, "vacances-01.heic  →  vacances-01.png");
        AddResult(true, "vacances-02.heic  →  vacances-02.png");
    }
}
