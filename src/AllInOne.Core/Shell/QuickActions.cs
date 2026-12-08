using AllInOne.Core.Documents;
using AllInOne.Core.Images;
using AllInOne.Core.Localization;
using AllInOne.Core.Pdf;
using AllInOne.Core.Video;

namespace AllInOne.Core.Shell;

/// <summary>Type de fichiers auquel s'applique une conversion rapide.</summary>
public enum QuickActionGroup
{
    Image,
    Pdf,
    Video,
    Audio,
}

/// <summary>
/// Conversion rapide, lancée depuis le clic droit de l'Explorateur Windows : sans réglage, avec les options par défaut,
/// et le résultat enregistré à côté du fichier d'origine.
/// </summary>
/// <param name="Id">Identifiant stable, passé sur la ligne de commande (« LocalConvert.exe --action &lt;Id&gt; fichier »).</param>
/// <param name="Group">Fichiers concernés.</param>
/// <param name="TargetExtension">Extension produite, pour ne pas proposer « Convertir en PNG » sur un PNG.</param>
/// <param name="CombinesFiles">Tous les fichiers sélectionnés donnent un seul résultat (fusion, PDF à partir d'images).</param>
public sealed record QuickAction(string Id, QuickActionGroup Group, string? TargetExtension = null, bool CombinesFiles = false)
{
    /// <summary>Texte du menu, dans la langue en cours.</summary>
    public string Label => Id switch
    {
        "image-png" => L.T("Convertir en PNG"),
        "image-jpg" => L.T("Convertir en JPEG"),
        "image-webp" => L.T("Convertir en WebP"),
        "images-pdf" => L.T("Créer un PDF avec les images"),
        "image-docx" => L.T("Extraire le texte dans un document Word"),
        "pdf-compress" => L.T("Compresser le PDF"),
        "pdf-merge" => L.T("Fusionner les PDF"),
        "pdf-split" => L.T("Découper (une page par fichier)"),
        "pdf-png" => L.T("Convertir les pages en images PNG"),
        "pdf-docx" => L.T("Convertir en document Word"),
        "video-mp4" => L.T("Convertir en MP4"),
        "video-gif" => L.T("Convertir en GIF animé"),
        "video-mp3" => L.T("Extraire le son en MP3"),
        "audio-mp3" => L.T("Convertir en MP3"),
        "audio-wav" => L.T("Convertir en WAV"),
        _ => Id,
    };

    /// <summary>Besoin de FFmpeg (vidéos et sons).</summary>
    public bool NeedsFfmpeg => Group is QuickActionGroup.Video or QuickActionGroup.Audio;
}

public static class QuickActions
{
    /// <summary>Toutes les conversions rapides, dans l'ordre du menu.</summary>
    public static IReadOnlyList<QuickAction> All { get; } =
    [
        new("image-png", QuickActionGroup.Image, ".png"),
        new("image-jpg", QuickActionGroup.Image, ".jpg"),
        new("image-webp", QuickActionGroup.Image, ".webp"),
        new("images-pdf", QuickActionGroup.Image, CombinesFiles: true),
        new("image-docx", QuickActionGroup.Image),
        new("pdf-compress", QuickActionGroup.Pdf),
        new("pdf-merge", QuickActionGroup.Pdf, CombinesFiles: true),
        new("pdf-split", QuickActionGroup.Pdf),
        new("pdf-png", QuickActionGroup.Pdf),
        new("pdf-docx", QuickActionGroup.Pdf),
        new("video-mp4", QuickActionGroup.Video, ".mp4"),
        new("video-gif", QuickActionGroup.Video, ".gif"),
        new("video-mp3", QuickActionGroup.Video, ".mp3"),
        new("audio-mp3", QuickActionGroup.Audio, ".mp3"),
        new("audio-wav", QuickActionGroup.Audio, ".wav"),
    ];

    public static QuickAction? Find(string id) =>
        All.FirstOrDefault(a => string.Equals(a.Id, id, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Extensions de chaque groupe. Une extension n'appartient qu'à un groupe : .gif reste une image et .ogg un son
    /// (ce sont les cas les plus fréquents).
    /// </summary>
    public static IReadOnlyList<string> Extensions(QuickActionGroup group) => group switch
    {
        QuickActionGroup.Image => ImageFormats.InputExtensions,
        QuickActionGroup.Pdf => [".pdf"],
        QuickActionGroup.Video => VideoFormats.InputExtensions.Where(e => e is not ".gif" and not ".ogg").ToList(),
        QuickActionGroup.Audio => AudioFormats.InputExtensions,
        _ => [],
    };

    /// <summary>Toutes les extensions qui reçoivent un menu LocalConvert.</summary>
    public static IReadOnlyList<string> AllExtensions =>
        Enum.GetValues<QuickActionGroup>().SelectMany(Extensions).Distinct().ToList();

    /// <summary>Conversions proposées pour une extension (sans celle qui ne changerait rien, comme PNG → PNG).</summary>
    public static IReadOnlyList<QuickAction> For(string extension)
    {
        var ext = Normalize(extension);
        var group = Enum.GetValues<QuickActionGroup>().Cast<QuickActionGroup?>()
            .FirstOrDefault(g => Extensions(g!.Value).Contains(ext));
        if (group is null) return [];
        return All.Where(a => a.Group == group && (a.TargetExtension is null || Normalize(a.TargetExtension) != ext)).ToList();
    }

    private static string Normalize(string extension)
    {
        var e = "." + extension.Trim().TrimStart('.').ToLowerInvariant();
        return e switch
        {
            ".jpeg" or ".jfif" => ".jpg",
            ".m4v" => ".mp4",
            _ => e,
        };
    }

    /// <summary>
    /// Exécute une conversion rapide et renvoie le fichier ou le dossier créé, à côté du (premier) fichier d'origine.
    /// Pour une action qui ne combine pas les fichiers, <paramref name="inputs"/> ne contient qu'un fichier.
    /// </summary>
    public static async Task<string> RunAsync(QuickAction action, IReadOnlyList<string> inputs,
        IProgress<double>? progress = null, CancellationToken cancellationToken = default)
    {
        if (inputs.Count == 0) throw new ArgumentException(L.T("Aucun fichier à convertir."));
        if (!action.CombinesFiles && inputs.Count != 1) throw new ArgumentException("Un seul fichier attendu.", nameof(inputs));
        foreach (var file in inputs)
            if (!File.Exists(file)) throw new FileNotFoundException(L.T("Fichier introuvable : {0}", file), file);

        var input = Path.GetFullPath(inputs[0]);
        var folder = Path.GetDirectoryName(input)!;
        var name = Path.GetFileNameWithoutExtension(input);
        string Beside(string fileName) => FileNames.Unique(Path.Combine(folder, fileName));
        string FolderBeside(string folderName) => FileNames.UniqueDirectory(Path.Combine(folder, folderName));

        switch (action.Id)
        {
            case "image-png" or "image-jpg" or "image-webp":
            {
                var format = ImageFormats.Parse(action.TargetExtension!);
                return await Task.Run(() => ImageConverter.Convert(input, Beside(name + format.Extension()), format), cancellationToken);
            }
            case "images-pdf":
            {
                var output = Beside(name + ".pdf");
                await Task.Run(() => PdfTools.ImagesToPdf(inputs, output, null, progress, cancellationToken), cancellationToken);
                return output;
            }
            case "pdf-merge":
            {
                var output = Beside(L.T("{0} (fusion)", name) + ".pdf");
                await Task.Run(() => PdfTools.Merge(inputs, output, null, progress, cancellationToken), cancellationToken);
                return output;
            }
            case "pdf-compress":
            {
                var output = Beside(L.T("{0} (compressé)", name) + ".pdf");
                await Task.Run(() => PdfCompressor.Compress(input, output, PdfCompressionLevel.Medium, progress, cancellationToken), cancellationToken);
                return output;
            }
            case "pdf-split":
            {
                var output = FolderBeside(L.T("{0} (pages)", name));
                await Task.Run(() => PdfTools.SplitPages(input, output), cancellationToken);
                return output;
            }
            case "pdf-png":
            {
                var output = FolderBeside(L.T("{0} (images)", name));
                await Task.Run(() => PdfRenderer.ToImages(input, output, ImageFormatKind.Png, 150, progress: progress,
                    cancellationToken: cancellationToken), cancellationToken);
                return output;
            }
            case "pdf-docx" or "image-docx":
            {
                var output = Beside(name + ".docx");
                var options = new TextExtractionOptions { Ocr = TextRecognizer.UnavailableReason is null };
                await Task.Run(() => PdfToDocument.Convert(input, output, TextDocumentFormat.Docx, options, progress, cancellationToken),
                    cancellationToken);
                return output;
            }
            case "video-mp4" or "video-gif":
            {
                var format = VideoFormats.Parse(action.TargetExtension!);
                var output = Beside(name + format.Extension());
                // Un GIF en pleine résolution serait énorme : 480 lignes au plus.
                var options = new VideoConversionOptions { MaxHeight = format == VideoFormat.Gif ? 480 : null };
                await VideoConverter.ConvertAsync(input, output, format, options, progress, cancellationToken);
                return output;
            }
            case "video-mp3" or "audio-mp3" or "audio-wav":
            {
                var format = AudioFormats.Parse(action.TargetExtension!);
                var output = Beside(name + format.Extension());
                await AudioConverter.ConvertAsync(input, output, format, null, progress, cancellationToken);
                return output;
            }
            default:
                throw new ArgumentException(L.T("Conversion inconnue : {0}", action.Id));
        }
    }
}
