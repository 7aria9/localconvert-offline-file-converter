using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using AllInOne.Core.Images;
using AllInOne.Core.Localization;

namespace AllInOne.App;

/// <summary>Cadrage choisi pour une icône : une zone carrée, ou toute l'image sur fond transparent.</summary>
public sealed record IconFraming(IconCrop? Crop, bool WholeImage);

/// <summary>
/// Fenêtre de cadrage d'une icône : l'image avec une zone carrée que l'on déplace à la souris, que l'on agrandit
/// par la poignée, la molette ou le curseur, et un aperçu du résultat en grand et en petit.
/// </summary>
internal sealed class IconCropWindow : Window
{
    private const int PreviewSide = 520;
    private const double HandleSize = 16;

    private readonly int _width, _height;      // image d'origine
    private readonly double _scale;            // pixels affichés par pixel d'origine
    private readonly Bitmap _bitmap;
    private readonly Canvas _canvas = new();
    private readonly Rectangle[] _mask = Enumerable.Range(0, 4).Select(_ => new Rectangle { Fill = new SolidColorBrush(Color.FromArgb(150, 0, 0, 0)), IsHitTestVisible = false }).ToArray();
    private readonly Border _zone = new() { BorderThickness = new Thickness(2), Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.SizeAll) };
    private readonly Border _handle = new() { Width = HandleSize, Height = HandleSize, CornerRadius = new CornerRadius(3), Cursor = new Cursor(StandardCursorType.BottomRightCorner) };
    private readonly Slider _size = new() { Minimum = 5, Maximum = 100, Width = 220, VerticalAlignment = VerticalAlignment.Center };
    private readonly CheckBox _whole = new() { Content = L.T("Image entière sur fond transparent (sans recadrer)") };
    private readonly Image _bigPreview = new() { Stretch = Stretch.Fill };
    private readonly Image _smallPreview = new() { Stretch = Stretch.Fill };

    private double _x, _y, _side;              // zone, en pixels d'origine
    private Point? _dragStart;
    private (double X, double Y, double Side) _dragFrom;
    private bool _resizing, _updatingSlider;
    private IconFraming? _result;

    private IconCropWindow(byte[] png, int width, int height, IconFraming current, string fileName)
    {
        _width = width;
        _height = height;
        using (var ms = new MemoryStream(png)) _bitmap = new Bitmap(ms);
        _scale = _bitmap.PixelSize.Width / (double)width;

        Title = L.T("Cadrer l'icône : {0}", fileName);
        Icon = ThemeBrush.Icon();
        SizeToContent = SizeToContent.WidthAndHeight;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        this.Themed(BackgroundProperty, "Surface");

        var crop = (current.Crop ?? IconCrop.Centered(width, height)).ClampTo(width, height);
        (_x, _y, _side) = (crop.X, crop.Y, crop.Side);
        _whole.IsChecked = current.WholeImage;

        // Image et zone carrée
        var displayW = _bitmap.PixelSize.Width;
        var displayH = _bitmap.PixelSize.Height;
        _canvas.Width = displayW;
        _canvas.Height = displayH;
        _canvas.Children.Add(new Image { Source = _bitmap, Width = displayW, Height = displayH });
        _bigPreview.Source = _smallPreview.Source = _bitmap;
        foreach (var m in _mask) _canvas.Children.Add(m);
        _zone.Themed(Border.BorderBrushProperty, "Accent");
        _handle.Themed(Border.BackgroundProperty, "Accent");
        _canvas.Children.Add(_zone);
        _canvas.Children.Add(_handle);

        _zone.PointerPressed += (_, e) => BeginDrag(e, resizing: false);
        _handle.PointerPressed += (_, e) => BeginDrag(e, resizing: true);
        _canvas.PointerMoved += Canvas_PointerMoved;
        _canvas.PointerReleased += (_, e) => { _dragStart = null; e.Pointer.Capture(null); };
        _canvas.PointerWheelChanged += (_, e) =>
        {
            if (_whole.IsChecked == true) return;
            var factor = e.Delta.Y > 0 ? 1.1 : 1 / 1.1;
            var center = (X: _x + _side / 2, Y: _y + _side / 2);
            SetZone(center.X - _side * factor / 2, center.Y - _side * factor / 2, _side * factor);
            e.Handled = true;
        };

        var imageFrame = new Border
        {
            Child = _canvas, CornerRadius = new CornerRadius(6), ClipToBounds = true,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };
        imageFrame.Themed(Border.BackgroundProperty, "CoverPlaceholder");
        var imageHost = new Border { Width = PreviewSide, Height = PreviewSide, Child = imageFrame };

        // Panneau de droite : taille, aperçu, options
        _size.ValueChanged += (_, _) =>
        {
            if (_updatingSlider) return;
            var max = Math.Min(_width, _height);
            var side = max * _size.Value / 100;
            SetZone(_x + _side / 2 - side / 2, _y + _side / 2 - side / 2, side);
        };
        _whole.IsCheckedChanged += (_, _) => Refresh();

        var center = new Button { Content = L.T("Centrer") };
        center.Click += (_, _) => { var c = IconCrop.Centered(_width, _height); _whole.IsChecked = false; SetZone(c.X, c.Y, c.Side); };

        var previews = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16, Margin = new Thickness(0, 6, 0, 0) };
        previews.Children.Add(Checkered(_bigPreview, 128));
        previews.Children.Add(Checkered(_smallPreview, 32));

        var side = new StackPanel { Width = 300, Margin = new Thickness(20, 0, 0, 0), Spacing = 8 };
        side.Children.Add(new TextBlock { Text = L.T("CADRAGE"), Classes = { "section" } });
        side.Children.Add(new TextBlock
        {
            Text = L.T("Déplace le carré à la souris. Agrandis-le ou réduis-le avec la poignée, la molette ou le curseur."),
            TextWrapping = TextWrapping.Wrap, Classes = { "hint" },
        });
        var sizeRow = new DockPanel();
        var sizeLabel = new TextBlock { Text = L.T("Taille"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        DockPanel.SetDock(sizeLabel, Dock.Left);
        sizeRow.Children.Add(sizeLabel);
        sizeRow.Children.Add(_size);
        side.Children.Add(sizeRow);
        side.Children.Add(center);
        side.Children.Add(_whole);
        side.Children.Add(new TextBlock { Text = L.T("APERÇU"), Classes = { "section" }, Margin = new Thickness(0, 10, 0, 0) });
        side.Children.Add(previews);

        var ok = new Button { Content = L.T("Valider"), Classes = { "primary" }, IsDefault = true, MinWidth = 96, HorizontalContentAlignment = HorizontalAlignment.Center };
        ok.Click += (_, _) =>
        {
            _result = new IconFraming(new IconCrop((int)Math.Round(_x), (int)Math.Round(_y), (int)Math.Round(_side)).ClampTo(_width, _height), _whole.IsChecked == true);
            Close();
        };
        var cancel = new Button { Content = L.T("Annuler"), IsCancel = true, MinWidth = 96, HorizontalContentAlignment = HorizontalAlignment.Center };
        cancel.Click += (_, _) => Close();
        var bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        bar.Children.Add(ok);
        bar.Children.Add(cancel);

        var body = new DockPanel();
        DockPanel.SetDock(side, Dock.Right);
        body.Children.Add(side);
        body.Children.Add(imageHost);

        var root = new StackPanel { Margin = new Thickness(22) };
        root.Children.Add(body);
        root.Children.Add(bar);
        Content = root;

        Refresh();
    }

    /// <summary>Ouvre la fenêtre de cadrage pour une image ; renvoie null si l'utilisateur annule.</summary>
    public static async Task<IconFraming?> ShowAsync(Window owner, string path, IconFraming current)
    {
        var (png, width, height) = await Task.Run(() => ImageConverter.Preview(path, PreviewSide));
        var window = new IconCropWindow(png, width, height, current, System.IO.Path.GetFileName(path));
        await window.ShowDialog(owner);
        return window._result;
    }

    /// <summary>Test de démarrage : construit la fenêtre sur une image et l'affiche sans attendre.</summary>
    internal static IconCropWindow ForSmokeTest(string path)
    {
        var (png, width, height) = ImageConverter.Preview(path, PreviewSide);
        return new IconCropWindow(png, width, height, new IconFraming(null, false), System.IO.Path.GetFileName(path));
    }

    /// <summary>Cadre d'aperçu : l'image entière y est placée et agrandie pour que seule la zone choisie soit visible.</summary>
    private static Border Checkered(Image image, int side)
    {
        var canvas = new Canvas { Width = side, Height = side, ClipToBounds = true };
        canvas.Children.Add(image);
        var border = new Border { Width = side + 2, Height = side + 2, BorderThickness = new Thickness(1), Child = canvas, VerticalAlignment = VerticalAlignment.Bottom };
        border.Themed(Border.BorderBrushProperty, "Line");
        border.Themed(Border.BackgroundProperty, "CoverPlaceholder");
        return border;
    }

    private void BeginDrag(PointerPressedEventArgs e, bool resizing)
    {
        if (_whole.IsChecked == true || !e.GetCurrentPoint(_canvas).Properties.IsLeftButtonPressed) return;
        _dragStart = e.GetPosition(_canvas);
        _dragFrom = (_x, _y, _side);
        _resizing = resizing;
        e.Pointer.Capture(_canvas); // la zone suit la souris même si elle sort de l'image
        e.Handled = true;
    }

    private void Canvas_PointerMoved(object? sender, PointerEventArgs e)
    {
        if (_dragStart is not { } start) return;
        var p = e.GetPosition(_canvas);
        var dx = (p.X - start.X) / _scale;
        var dy = (p.Y - start.Y) / _scale;
        if (_resizing)
        {
            // Le coin haut-gauche reste en place : le carré suit le plus grand des deux déplacements.
            var side = _dragFrom.Side + Math.Max(dx, dy);
            side = Math.Min(side, Math.Min(_width - _dragFrom.X, _height - _dragFrom.Y));
            SetZone(_dragFrom.X, _dragFrom.Y, side);
        }
        else
        {
            SetZone(_dragFrom.X + dx, _dragFrom.Y + dy, _dragFrom.Side);
        }
    }

    private void SetZone(double x, double y, double side)
    {
        var minSide = Math.Max(1, Math.Min(_width, _height) * 0.05);
        side = Math.Clamp(side, minSide, Math.Min(_width, _height));
        _side = side;
        _x = Math.Clamp(x, 0, _width - side);
        _y = Math.Clamp(y, 0, _height - side);
        Refresh();
    }

    private void Refresh()
    {
        var whole = _whole.IsChecked == true;
        var (cw, ch) = (_canvas.Width, _canvas.Height);
        var (x, y, s) = (_x * _scale, _y * _scale, _side * _scale);

        _zone.IsVisible = _handle.IsVisible = !whole;
        foreach (var m in _mask) m.IsVisible = !whole;
        Place(_mask[0], 0, 0, cw, y);                     // haut
        Place(_mask[1], 0, y + s, cw, ch - y - s);        // bas
        Place(_mask[2], 0, y, x, s);                      // gauche
        Place(_mask[3], x + s, y, cw - x - s, s);         // droite
        Place(_zone, x, y, s, s);
        Canvas.SetLeft(_handle, x + s - HandleSize / 2 - 2);
        Canvas.SetTop(_handle, y + s - HandleSize / 2 - 2);

        _updatingSlider = true;
        _size.Value = Math.Round(100 * _side / Math.Min(_width, _height));
        _size.IsEnabled = !whole;
        _updatingSlider = false;

        PlacePreview(_bigPreview, 128, whole, x, y, s);
        PlacePreview(_smallPreview, 32, whole, x, y, s);
    }

    /// <summary>Place l'image dans un aperçu de <paramref name="box"/> px : la zone (x, y, s) le remplit, ou l'image entière y tient.</summary>
    private void PlacePreview(Image image, double box, bool whole, double x, double y, double s)
    {
        var (bw, bh) = (_canvas.Width, _canvas.Height);
        if (whole)
        {
            var k = box / Math.Max(bw, bh);
            Place(image, (box - bw * k) / 2, (box - bh * k) / 2, bw * k, bh * k);
        }
        else
        {
            var k = box / Math.Max(1, s);
            Place(image, -x * k, -y * k, bw * k, bh * k);
        }
    }

    private static void Place(Control c, double x, double y, double w, double h)
    {
        Canvas.SetLeft(c, x);
        Canvas.SetTop(c, y);
        c.Width = Math.Max(0, w);
        c.Height = Math.Max(0, h);
    }
}
