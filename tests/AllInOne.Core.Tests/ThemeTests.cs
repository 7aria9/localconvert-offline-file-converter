using AllInOne.Core.Themes;

namespace AllInOne.Core.Tests;

public class ThemeTests
{
    [Theory]
    [InlineData("dark", false)]
    [InlineData("light", true)]
    public void BuiltInThemesDefineEveryColorAndGradient(string id, bool light)
    {
        var theme = ThemeCatalog.BuiltIn.Single(t => t.Id == id);
        Assert.Equal(light, theme.IsLight);
        foreach (var key in ThemeCatalog.ColorKeys) Assert.True(theme.Colors.ContainsKey(key), $"{id} : couleur {key} manquante");
        foreach (var key in ThemeCatalog.GradientKeys) Assert.True(theme.Gradients.ContainsKey(key), $"{id} : dégradé {key} manquant");
        foreach (var lang in new[] { "fr", "en", "de", "es" }) Assert.True(theme.Names.ContainsKey(lang), $"{id} : nom {lang} manquant");
    }

    [Fact]
    public void PartialThemeIsCompletedFromItsBase()
    {
        var theme = ThemeCatalog.Parse("""{ "name": "Bleu", "base": "light", "colors": { "Accent": "#0EA5E9" } }""", "bleu");
        Assert.Equal("bleu", theme.Id);
        Assert.Equal("Bleu", theme.Name("de"));
        Assert.Equal("#0EA5E9", theme.Colors["Accent"]);
        var light = ThemeCatalog.BuiltIn.Single(t => t.Id == "light");
        Assert.Equal(light.Colors["Bg"], theme.Colors["Bg"]);
        Assert.Equal(ThemeCatalog.GradientKeys.Order(), theme.Gradients.Keys.Order());
    }

    [Fact]
    public void ExampleThemeIsValid()
    {
        var theme = ThemeCatalog.Parse(ThemeCatalog.ExampleTheme, "x");
        Assert.Equal("mon-theme", theme.Id);
        Assert.Equal("Mon thème", theme.Name("fr"));
        Assert.Equal(GradientDirection.Horizontal, theme.Gradients["HeaderGradient"].Direction);
        Assert.Equal(0.55, theme.Gradients["HeaderGradient"].Stops[1].Offset, 3);
    }

    [Theory]
    [InlineData("""{ "colors": { "Bg": "rouge" } }""")]
    [InlineData("""{ "base": "gris" }""")]
    [InlineData("""{ "gradients": { "AccentGradient": { "stops": ["#FFF 150%"] } } }""")]
    [InlineData("""[1, 2]""")]
    public void InvalidThemesAreRejected(string json) =>
        Assert.Throws<FormatException>(() => ThemeCatalog.Parse(json, "x"));

    [Fact]
    public void FolderThemesAreAddedOrReplaceBuiltIns()
    {
        var dir = Directory.CreateTempSubdirectory("themes").FullName;
        try
        {
            File.WriteAllText(Path.Combine(dir, "dark.json"), """{ "id": "dark", "name": "Nuit", "colors": { "Bg": "#000000" } }""");
            File.WriteAllText(Path.Combine(dir, "vert.json"), """{ "base": "light", "colors": { "Accent": "#22C55E" } }""");
            File.WriteAllText(Path.Combine(dir, "casse.json"), "{ pas du json");
            var themes = ThemeCatalog.Load(out var errors, dir);
            Assert.Equal(["dark", "light", "vert"], themes.Select(t => t.Id));
            Assert.Equal("#000000", themes[0].Colors["Bg"]);
            Assert.Single(errors);
            Assert.Contains("casse.json", errors[0]);
        }
        finally { Directory.Delete(dir, true); }
    }
}
