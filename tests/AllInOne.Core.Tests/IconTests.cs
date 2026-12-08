using AllInOne.Core.Images;
using ImageMagick;

namespace AllInOne.Core.Tests;

public class IconTests : IDisposable
{
    private readonly TestFiles _files = new();
    public void Dispose() => _files.Dispose();

    [Fact]
    public void Convert_to_ico_stores_every_requested_size()
    {
        var input = _files.Image("logo.png", 512, 512, "red");
        var outputs = ImageConverter.ConvertMany(new[] { input }, _files.Path_("out"), ImageFormatKind.Ico,
            new ImageConversionOptions { IcoSizes = [16, 32, 48, 256] });

        Assert.EndsWith("logo.ico", outputs[0]);
        using var icon = new MagickImageCollection(outputs[0]);
        Assert.Equal(new uint[] { 16, 32, 48, 256 }, icon.Select(f => f.Width).Order().ToArray());
        Assert.All(icon, f => Assert.Equal(f.Width, f.Height));
    }

    [Fact]
    public void Non_square_image_is_centered_on_transparent_background()
    {
        var input = _files.Image("wide.png", 200, 100, "blue");
        var output = ImageConverter.Convert(input, _files.Path_("wide.ico"), ImageFormatKind.Ico,
            new ImageConversionOptions { IcoSizes = [64] });

        using var icon = new MagickImageCollection(output);
        var frame = Assert.Single(icon);
        Assert.Equal(64u, frame.Width);
        Assert.Equal(64u, frame.Height);
        using var pixels = frame.GetPixels();
        Assert.Equal(0, pixels.GetPixel(32, 2)!.ToColor()!.A);    // bande transparente en haut
        Assert.NotEqual(0, pixels.GetPixel(32, 32)!.ToColor()!.A); // image au centre
    }

    [Fact]
    public void Parse_icon_sizes()
    {
        Assert.Equal(new[] { 16, 32, 256 }, IconSizes.Parse("256, 16,32,16"));
        Assert.Throws<ArgumentException>(() => IconSizes.Parse("512"));
        Assert.Throws<ArgumentException>(() => IconSizes.Parse(""));
        Assert.Equal(ImageFormatKind.Ico, ImageFormats.Parse(".ico"));
    }
}
