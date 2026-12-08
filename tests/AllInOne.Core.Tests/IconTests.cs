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
    public void Whole_image_option_centers_it_on_transparent_background()
    {
        var input = _files.Image("wide.png", 200, 100, "blue");
        var output = ImageConverter.Convert(input, _files.Path_("wide.ico"), ImageFormatKind.Ico,
            new ImageConversionOptions { IcoSizes = [64], IconWholeImage = true });

        using var icon = new MagickImageCollection(output);
        var frame = Assert.Single(icon);
        Assert.Equal(64u, frame.Width);
        Assert.Equal(64u, frame.Height);
        using var pixels = frame.GetPixels();
        Assert.Equal(0, pixels.GetPixel(32, 2)!.ToColor()!.A);    // bande transparente en haut
        Assert.NotEqual(0, pixels.GetPixel(32, 32)!.ToColor()!.A); // image au centre
    }

    /// <summary>Image 200×100 : moitié gauche rouge, moitié droite bleue.</summary>
    private string RedBlue()
    {
        var path = _files.Path_("redblue.png");
        using var image = new MagickImage(MagickColors.Red, 200, 100);
        using var blue = new MagickImage(MagickColors.Blue, 100, 100);
        image.Composite(blue, 100, 0, CompositeOperator.Over);
        image.Write(path, MagickFormat.Png);
        return path;
    }

    private static IMagickColor<byte> Center(string ico)
    {
        using var icon = new MagickImageCollection(ico);
        var frame = Assert.Single(icon);
        Assert.Equal(32u, frame.Width);
        Assert.Equal(32u, frame.Height);
        using var pixels = frame.GetPixels();
        return pixels.GetPixel(16, 16)!.ToColor()!;
    }

    [Fact]
    public void Default_framing_keeps_the_centered_square_without_transparency()
    {
        var output = ImageConverter.Convert(RedBlue(), _files.Path_("c.ico"), ImageFormatKind.Ico, new ImageConversionOptions { IcoSizes = [32] });
        using var icon = new MagickImageCollection(output);
        using var pixels = icon[0].GetPixels();
        Assert.Equal(255, pixels.GetPixel(0, 0)!.ToColor()!.A);   // pas de bande transparente
        Assert.True(pixels.GetPixel(2, 16)!.ToColor()!.R > 200);  // rouge à gauche
        Assert.True(pixels.GetPixel(29, 16)!.ToColor()!.B > 200); // bleu à droite
    }

    [Fact]
    public void Chosen_crop_is_used()
    {
        var output = ImageConverter.Convert(RedBlue(), _files.Path_("r.ico"), ImageFormatKind.Ico,
            new ImageConversionOptions { IcoSizes = [32], IconCrop = new IconCrop(110, 0, 90) });
        var color = Center(output);
        Assert.True(color.B > 200 && color.R < 50, color.ToString());
    }

    [Fact]
    public void Crop_outside_the_image_is_brought_back_inside()
    {
        Assert.Equal(new IconCrop(100, 0, 100), new IconCrop(150, 20, 100).ClampTo(200, 100));
        Assert.Equal(new IconCrop(0, 0, 100), new IconCrop(-5, 0, 500).ClampTo(200, 100));
        Assert.Equal(new IconCrop(50, 0, 100), IconCrop.Centered(200, 100));
        Assert.Equal(new IconCrop(10, 20, 30), IconCrop.Parse("10, 20, 30"));
        Assert.Throws<ArgumentException>(() => IconCrop.Parse("10,20"));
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
