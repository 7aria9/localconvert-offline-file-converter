using AllInOne.Core.Pdf;
using AllInOne.Core.Shell;

namespace AllInOne.Core.Tests;

public class ExplorerMenuTests
{
    private static IEnumerable<string> Ids(string extension) => QuickActions.For(extension).Select(a => a.Id);

    [Fact]
    public void ActionsDependOnTheFileTypeAndSkipTheSameFormat()
    {
        Assert.DoesNotContain("image-png", Ids(".png"));
        Assert.Contains("image-jpg", Ids(".PNG"));
        Assert.DoesNotContain("image-jpg", Ids(".jpeg"));
        Assert.Contains("images-pdf", Ids(".heic"));
        Assert.Contains("image-png", Ids(".gif")); // un GIF reste une image
        Assert.Equal(["pdf-compress", "pdf-merge", "pdf-split", "pdf-png", "pdf-docx"], Ids(".pdf"));
        Assert.DoesNotContain("video-mp4", Ids(".m4v"));
        Assert.Contains("video-gif", Ids(".mkv"));
        Assert.Equal(["audio-wav"], Ids(".mp3"));
        Assert.Contains("audio-mp3", Ids(".ogg")); // .ogg est traité comme un son
        Assert.Empty(Ids(".txt"));
        Assert.All(QuickActions.All, a => Assert.NotEqual(a.Id, a.Label));
    }

    [Fact]
    public void RegistryEntriesDescribeOneSubmenuPerExtension()
    {
        const string exe = @"C:\Outils\LocalConvert 1.0\LocalConvert.exe";
        var entries = ExplorerMenu.Build(exe);
        Assert.Equal(entries.Count, entries.Select(e => e.Key).Distinct(StringComparer.OrdinalIgnoreCase).Count());

        var root = entries.Single(e => e.Key == @"Software\Classes\SystemFileAssociations\.pdf\shell\LocalConvert");
        Assert.Equal("", root.Values["SubCommands"]);
        Assert.Equal($"\"{exe}\",0", root.Values["Icon"]);

        var commands = entries.Where(e => e.Key.StartsWith(root.Key + @"\shell\", StringComparison.Ordinal) && e.Key.EndsWith(@"\command"))
            .Select(e => e.Values[""]).ToList();
        Assert.Equal(5, commands.Count);
        Assert.Contains($"\"{exe}\" --action pdf-compress \"%1\"", commands);
        Assert.Contains(entries, e => e.Key == root.Key + @"\shell\01-pdf-compress" && e.Values["MultiSelectModel"] == "Player");

        foreach (var ext in QuickActions.AllExtensions)
            Assert.Contains(ExplorerMenu.ExtensionKey(ext), ExplorerMenu.KeysToDelete());
    }

    [Fact]
    public void NaturalOrderPutsPage2BeforePage10()
    {
        var names = new[] { "scan10.jpg", "Scan2.jpg", "scan1.jpg", "autre.jpg" };
        Assert.Equal(["autre.jpg", "scan1.jpg", "Scan2.jpg", "scan10.jpg"], names.Order(NaturalComparer.Instance));
    }

    [Fact]
    public async Task QuickActionsWriteBesideTheOriginal()
    {
        using var files = new TestFiles();
        var png = files.Image("photo.png", 40, 30, "red");

        var jpg = await QuickActions.RunAsync(QuickActions.Find("image-jpg")!, [png]);
        Assert.Equal(files.Path_("photo.jpg"), jpg);
        Assert.True(File.Exists(jpg));
        var again = await QuickActions.RunAsync(QuickActions.Find("image-jpg")!, [png]);
        Assert.Equal(files.Path_("photo (2).jpg"), again); // jamais d'écrasement

        var second = files.Image("photo2.png", 30, 40, "blue");
        var pdf = await QuickActions.RunAsync(QuickActions.Find("images-pdf")!, [png, second]);
        Assert.Equal(2, PdfInfo.GetPageCount(pdf));

        var source = files.Pdf("doc.pdf", 3);
        var pages = await QuickActions.RunAsync(QuickActions.Find("pdf-split")!, [source]);
        Assert.Equal(3, Directory.GetFiles(pages, "*.pdf").Length);

        var merged = await QuickActions.RunAsync(QuickActions.Find("pdf-merge")!, [source, pdf]);
        Assert.Equal(5, PdfInfo.GetPageCount(merged));

        var compressed = await QuickActions.RunAsync(QuickActions.Find("pdf-compress")!, [source]);
        Assert.Equal(3, PdfInfo.GetPageCount(compressed));
        Assert.Equal(files.Dir, Path.GetDirectoryName(compressed));

        await Assert.ThrowsAsync<ArgumentException>(() => QuickActions.RunAsync(QuickActions.Find("image-png")!, [png, second]));
    }

    [Fact]
    public void LaterLaunchesHandTheirFilesToTheFirstOne()
    {
        var key = "test-" + Guid.NewGuid().ToString("N");
        var received = new List<string>();
        using var arrived = new CountdownEvent(2);
        using (var primary = FileQueue.Join(key, ["a.png"]))
        {
            Assert.NotNull(primary);
            // Le premier arrive avant l'abonnement (l'interface démarre encore) : il ne doit pas être perdu.
            Task.Run(() => Assert.Null(FileQueue.Join(key, ["b.png"]))).Wait(TimeSpan.FromSeconds(10));
            primary.Received += files => { lock (received) received.AddRange(files); arrived.Signal(); };
            Task.Run(() => Assert.Null(FileQueue.Join(key, ["c d.png"]))).Wait(TimeSpan.FromSeconds(10));
            Assert.True(arrived.Wait(TimeSpan.FromSeconds(10)));
        }
        Assert.Equal(["b.png", "c d.png"], received.Order());

        // Une fois le principal terminé, le lancement suivant devient le nouveau principal.
        using var next = FileQueue.Join(key, ["e.png"], TimeSpan.FromSeconds(5));
        Assert.NotNull(next);
    }
}
