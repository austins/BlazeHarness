using BlazeHarness.Web.Resources;

namespace BlazeHarness.Web.Tests.Integration.Resources;

internal sealed class UiLanguagesDiscoveryTests
{
    [Test]
    public async Task Discover_BuiltApp_ListsEveryTranslatedResourceFile()
    {
        // Arrange
        var translated = Directory
            .EnumerateFiles(Path.Combine(WebProject(), "Resources", "Strings"), "WebStrings.*.resx")
            .Select(file => Path.GetFileNameWithoutExtension(file)["WebStrings.".Length..]);
        string[] expected = [UiLanguages.DefaultCulture, .. translated];

        // Act
        var languages = UiLanguages.Discover();

        // Assert
        await Assert.That(languages.All.Select(language => language.Culture)).IsEquivalentTo(expected);
    }

    private static string WebProject()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "src", "BlazeHarness.Web", "BlazeHarness.Web.csproj")))
        {
            directory = directory.Parent;
        }

        return Path.Combine(directory!.FullName, "src", "BlazeHarness.Web");
    }
}
