using Microsoft.Extensions.Configuration;

namespace BlazeHarness.Core.Tests.Unit;

internal sealed class AppPathsTests
{
    private readonly AppPaths _sut = new(Path.Combine(Path.GetTempPath(), "bh-home"), Path.Combine(Path.GetTempPath(), "bh-user"));

    [Test]
    public async Task Files_Default_AreUnderHome()
    {
        // Act
        var config = _sut.ConfigFile;

        // Assert
        await Assert.That(config).IsEqualTo(Path.Combine(_sut.Home, "config.json"));
        await Assert.That(_sut.ProvidersFile).IsEqualTo(Path.Combine(_sut.Home, "providers.json"));
        await Assert.That(_sut.ChatsDirectory).StartsWith(_sut.Home);
    }

    [Test]
    public async Task InstructionsFile_Default_IsInstructionsMdUnderHome()
    {
        // Assert
        await Assert.That(_sut.InstructionsFile).IsEqualTo(Path.Combine(_sut.Home, "instructions.md"));
    }

    [Test]
    public async Task UserAgentsSkillsDirectory_Default_IsUnderUserHome()
    {
        // Assert
        await Assert.That(_sut.UserAgentsSkillsDirectory).IsEqualTo(Path.Combine(_sut.UserHome, ".agents", "skills"));
    }

    [Test]
    [Arguments(".")]
    [Arguments("..")]
    [Arguments("a/b")]
    [Arguments("a\0b")]
    [Arguments("")]
    public async Task ChatDirectory_InvalidId_Throws(string id)
    {
        // Act
        var act = () => _sut.ChatDirectory(id);

        // Assert
        await Assert.That(act).Throws<ArgumentException>();
    }

    [Test]
    public async Task ChatDirectory_ValidId_IsUnderChats()
    {
        // Act
        var dir = _sut.ChatDirectory("abc123");

        // Assert
        await Assert.That(dir).IsEqualTo(Path.Combine(_sut.ChatsDirectory, "abc123"));
    }

    [Test]
    public async Task FromConfiguration_HomeSet_UsesIt()
    {
        // Arrange
        var home = Path.Combine(Path.GetTempPath(), "bh-configured");
        var configuration = IConfiguration.Mock();
        configuration.Item(AppPaths.HomeSettingKey).Returns(home);

        // Act
        var paths = AppPaths.FromConfiguration(configuration.Object);

        // Assert
        await Assert.That(paths.Home).IsEqualTo(home);
    }

    [Test]
    [Arguments(null)]
    [Arguments("  ")]
    public async Task FromConfiguration_HomeMissingOrBlank_UsesDotFolderInUserHome(string? value)
    {
        // Arrange
        var configuration = IConfiguration.Mock();
        configuration.Item(AppPaths.HomeSettingKey).Returns(value);

        // Act
        var paths = AppPaths.FromConfiguration(configuration.Object);

        // Assert
        await Assert.That(paths.Home).IsEqualTo(Path.Combine(paths.UserHome, ".blazeharness"));
    }
}
