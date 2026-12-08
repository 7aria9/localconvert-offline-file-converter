using ImageMagick;
using AllInOne.Core.Localization;

namespace AllInOne.Core.Images;

/// <summary>Options de conversion d'image.</summary>
public sealed record ImageConversionOptions
{
    /// <summary>Qualité 1-100 pour JPEG et WebP.</summary>
    public int Quality { get; init; } = 90;

    /// <summary>Largeur maximale en pixels (null = taille d'origine). Les proportions sont conservées.</summary>
    public int? MaxWidth { get; init; }

    /// <summary>Hauteur maximale en pixels (null = taille d'origine). Les proportions sont conservées.</summary>
    public int? MaxHeight { get; init; }

    /// <summary>Couleur de fond appliquée quand le format cible ne gère pas la transparence (JPEG, BMP).</summary>
    public string BackgroundColor { get; init; } = "#FFFFFF";

    /// <summary>Tailles (en pixels, côté du carré) enregistrées dans un fichier ICO.</summary>
    public IReadOnlyList<int> IcoSizes { get; init; } = IconSizes.Standard;

    /// <summary>Zone carrée gardée pour l'icône (null = le plus grand carré centré).</summary>
    public IconCrop? IconCrop { get; init; }

    /// <summary>Garde toute l'image pour l'icône, centrée sur un fond transparent, au lieu de la recadrer en carré.</summary>
    public bool IconWholeImage { get; init; }
}

/// <summary>Zone carrée d'une image, en pixels de l'image d'origine (une fois redressée selon son orientation EXIF).</summary>
public sealed record IconCrop(int X, int Y, int Side)
{
    /// <summary>Le plus grand carré possible, centré.</summary>
    public static IconCrop Centered(int width, int height)
    {
        var side = Math.Min(width, height);
        return new IconCrop((width - side) / 2, (height - side) / 2, side);
    }

    /// <summary>Ramène la zone dans l'image (taille réduite si besoin, puis position corrigée).</summary>
    public IconCrop ClampTo(int width, int height)
    {
        var side = Math.Clamp(Side, 1, Math.Max(1, Math.Min(width, height)));
        return new IconCrop(Math.Clamp(X, 0, width - side), Math.Clamp(Y, 0, height - side), side);
    }

    /// <summary>Lit « x,y,côté » (en pixels).</summary>
    public static IconCrop Parse(string text)
    {
        var parts = text.Split(',', StringSplitOptions.TrimEntries);
        if (parts.Length == 3 && int.TryParse(parts[0], out var x) && int.TryParse(parts[1], out var y)
            && int.TryParse(parts[2], out var side) && x >= 0 && y >= 0 && side > 0)
            return new IconCrop(x, y, side);
        throw new ArgumentException(L.T("Cadrage invalide : {0} (attendu : x,y,côté en pixels).", text));
    }
}

/// <summary>Tailles d'icône proposées pour le format ICO.</summary>
public static class IconSizes
{
    /// <summary>Tailles classiques d'une icône Windows.</summary>
    public static readonly IReadOnlyList<int> Standard = [16, 24, 32, 48, 64, 128, 256];

    /// <summary>Taille maximale qu'un fichier ICO peut contenir.</summary>
    public const int Max = 256;

    /// <summary>Lit une liste comme « 16,32,48 » (tailles de 1 à 256 px), triée et sans doublon.</summary>
    public static IReadOnlyList<int> Parse(string text)
    {
        var sizes = new SortedSet<int>();
        foreach (var part in text.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries))
        {
            if (!int.TryParse(part, out var size) || size < 1 || size > Max)
                throw new ArgumentException(L.T("Taille d'icône invalide : {0} (de 1 à 256 px).", part));
            sizes.Add(size);
        }
        if (sizes.Count == 0) throw new ArgumentException(L.T("Choisis au moins une taille d'icône."));
        return sizes.ToList();
    }
}

/// <summary>Conversion d'images d'un format à un autre (Magick.NET, licence Apache 2.0).</summary>
public static class ImageConverter
{
    /// <summary>Convertit une image et renvoie le chemin du fichier écrit.</summary>
    public static string Convert(string inputPath, string outputPath, ImageFormatKind format, ImageConversionOptions? options = null)
    {
        options ??= new ImageConversionOptions();
        using var image = new MagickImage(inputPath);
        Save(image, outputPath, format, options);
        return outputPath;
    }

    /// <summary>
    /// Convertit plusieurs images dans un dossier de sortie. Le nom d'origine est conservé avec la nouvelle extension ;
    /// un suffixe est ajouté si un fichier du même nom existe déjà.
    /// </summary>
    public static IReadOnlyList<string> ConvertMany(
        IEnumerable<string> inputPaths,
        string outputDirectory,
        ImageFormatKind format,
        ImageConversionOptions? options = null,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default) =>
        ConvertMany(inputPaths, outputDirectory, format, _ => options, progress, cancellationToken);

    /// <summary>Comme l'autre ConvertMany, avec des options propres à chaque image (par exemple le cadrage d'une icône).</summary>
    public static IReadOnlyList<string> ConvertMany(
        IEnumerable<string> inputPaths,
        string outputDirectory,
        ImageFormatKind format,
        Func<string, ImageConversionOptions?> optionsFor,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var inputs = inputPaths.ToList();
        Directory.CreateDirectory(outputDirectory);
        var written = new List<string>();
        for (var i = 0; i < inputs.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var name = Path.GetFileNameWithoutExtension(inputs[i]);
            var target = FileNames.Unique(Path.Combine(outputDirectory, name + format.Extension()));
            written.Add(Convert(inputs[i], target, format, optionsFor(inputs[i])));
            progress?.Report((i + 1) / (double)inputs.Count);
        }
        return written;
    }

    /// <summary>
    /// Aperçu d'une image redressée (orientation EXIF), réduit pour tenir dans <paramref name="maxSide"/> px,
    /// avec la taille de l'image d'origine : sert à choisir le cadrage d'une icône.
    /// </summary>
    public static (byte[] Png, int Width, int Height) Preview(string path, int maxSide)
    {
        using var image = new MagickImage(path);
        image.AutoOrient();
        var (width, height) = ((int)image.Width, (int)image.Height);
        if (image.Width > maxSide || image.Height > maxSide)
            image.Resize(new MagickGeometry((uint)maxSide, (uint)maxSide) { IgnoreAspectRatio = false });
        image.Format = MagickFormat.Png32;
        return (image.ToByteArray(), width, height);
    }

    internal static void Save(MagickImage image, string outputPath, ImageFormatKind format, ImageConversionOptions options)
    {
        image.AutoOrient();

        if (format == ImageFormatKind.Ico)
        {
            if (!options.IconWholeImage)
            {
                var crop = (options.IconCrop ?? IconCrop.Centered((int)image.Width, (int)image.Height))
                    .ClampTo((int)image.Width, (int)image.Height);
                image.Crop(new MagickGeometry(crop.X, crop.Y, (uint)crop.Side, (uint)crop.Side));
                image.ResetPage();
            }
            SaveIcon(image, outputPath, options.IcoSizes);
            return;
        }

        if (options.MaxWidth is not null || options.MaxHeight is not null)
        {
            var w = (uint)(options.MaxWidth ?? int.MaxValue);
            var h = (uint)(options.MaxHeight ?? int.MaxValue);
            if (image.Width > w || image.Height > h)
            {
                image.Resize(new MagickGeometry(Math.Min(w, image.Width), Math.Min(h, image.Height)) { IgnoreAspectRatio = false });
            }
        }

        if (format is ImageFormatKind.Jpeg or ImageFormatKind.Bmp && image.HasAlpha)
        {
            image.BackgroundColor = new MagickColor(options.BackgroundColor);
            image.Alpha(AlphaAction.Remove);
            image.Alpha(AlphaAction.Off);
        }

        if (format.SupportsQuality())
            image.Quality = (uint)Math.Clamp(options.Quality, 1, 100);

        image.Format = ToMagick(format);
        var dir = Path.GetDirectoryName(Path.GetFullPath(outputPath));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        image.Write(outputPath);
    }

    /// <summary>
    /// Écrit une icône contenant une image par taille demandée. Une image qui n'est pas carrée (option « image
    /// entière ») est réduite sans déformation puis centrée sur un fond transparent. Comme dans les icônes de Windows, la taille 256
    /// est rangée en PNG (compressé) et les petites tailles en BMP 32 bits, lisibles partout.
    /// </summary>
    private static void SaveIcon(MagickImage image, string outputPath, IReadOnlyList<int> sizes)
    {
        var chosen = sizes.Where(s => s is >= 1 and <= IconSizes.Max).Distinct().OrderByDescending(s => s).ToList();
        if (chosen.Count == 0) throw new ArgumentException(L.T("Choisis au moins une taille d'icône."));

        image.Alpha(AlphaAction.Set);
        var entries = new List<(int Size, byte[] Data)>();
        foreach (var size in chosen)
        {
            using var frame = (MagickImage)image.Clone();
            var side = (uint)size;
            frame.FilterType = FilterType.Lanczos;
            frame.Resize(new MagickGeometry(side, side) { IgnoreAspectRatio = false });
            frame.BackgroundColor = MagickColors.Transparent;
            frame.Extent(side, side, Gravity.Center);
            entries.Add((size, size >= IconSizes.Max ? frame.ToByteArray(MagickFormat.Png32) : BmpIconEntry(frame)));
        }

        var dir = Path.GetDirectoryName(Path.GetFullPath(outputPath));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        using var stream = File.Create(outputPath);
        using var writer = new BinaryWriter(stream);
        writer.Write((ushort)0);              // réservé
        writer.Write((ushort)1);              // type : icône
        writer.Write((ushort)entries.Count);
        var offset = 6 + 16 * entries.Count;
        foreach (var (size, data) in entries)
        {
            writer.Write((byte)(size >= 256 ? 0 : size)); // 0 = 256
            writer.Write((byte)(size >= 256 ? 0 : size));
            writer.Write((byte)0);            // pas de palette
            writer.Write((byte)0);
            writer.Write((ushort)1);          // plans
            writer.Write((ushort)32);         // bits par pixel
            writer.Write(data.Length);
            writer.Write(offset);
            offset += data.Length;
        }
        foreach (var (_, data) in entries) writer.Write(data);
    }

    /// <summary>Données BMP d'une image d'icône (sans l'en-tête du fichier ICO), produites par ImageMagick.</summary>
    private static byte[] BmpIconEntry(MagickImage frame)
    {
        var ico = frame.ToByteArray(MagickFormat.Ico);
        var size = BitConverter.ToInt32(ico, 6 + 8);
        var offset = BitConverter.ToInt32(ico, 6 + 12);
        return ico.AsSpan(offset, size).ToArray();
    }

    internal static MagickFormat ToMagick(ImageFormatKind format) => format switch
    {
        ImageFormatKind.Png => MagickFormat.Png,
        ImageFormatKind.Jpeg => MagickFormat.Jpeg,
        ImageFormatKind.Bmp => MagickFormat.Bmp,
        ImageFormatKind.Gif => MagickFormat.Gif,
        ImageFormatKind.Tiff => MagickFormat.Tiff,
        ImageFormatKind.Webp => MagickFormat.WebP,
        ImageFormatKind.Avif => MagickFormat.Avif,
        ImageFormatKind.Ico => MagickFormat.Ico,
        _ => throw new ArgumentOutOfRangeException(nameof(format)),
    };
}
