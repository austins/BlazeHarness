using BlazeHarness.Core.Permissions;

namespace BlazeHarness.Core.Tests.Unit.Permissions;

internal sealed class SensitivePathsTests
{
    private readonly AppPaths _paths = new(Path.Combine(Path.GetTempPath(), "bh-home"), Path.Combine(Path.GetTempPath(), "bh-user"));

    [Test]
    [Arguments(".ssh/id_ed25519")]
    [Arguments(".aws/credentials")]
    [Arguments(".gnupg")]
    [Arguments(".microsoft/usersecrets/abc/secrets.json")]
    [Arguments(".config/gh/hosts.yml")]
    [Arguments(".config/gcloud/credentials.db")]
    [Arguments(".password-store/mail.gpg")]
    [Arguments(".local/share/keyrings/login.keyring")]
    [Arguments(".netrc")]
    [Arguments(".git-credentials")]
    [Arguments(".npmrc")]
    public async Task IsProtected_CredentialFolderOrFileInHome_IsTrue(string relative)
    {
        // Arrange
        var sut = SensitivePaths.Default(_paths);

        // Act
        var result = sut.IsProtected(Path.Combine(_paths.UserHome, relative));

        // Assert
        await Assert.That(result).IsTrue();
    }

    [Test]
    public async Task IsProtected_AppDataFolder_IsTrue()
    {
        // Arrange
        var sut = SensitivePaths.Default(_paths);

        // Act
        var result = sut.IsProtected(_paths.ConfigFile);

        // Assert
        await Assert.That(result).IsTrue();
    }

    [Test]
    public async Task IsProtected_CurrentChatWorkFolders_IsFalse()
    {
        // Arrange
        var sut = SensitivePaths.Default(_paths, "s1");

        // Act
        var outputs = sut.IsProtected(Path.Combine(_paths.ChatOutputsDirectory("s1"), "a.txt"));
        var attachment = sut.IsProtected(Path.Combine(_paths.ChatAttachmentsDirectory("s1"), "a.png"));
        var worktree = sut.IsProtected(Path.Combine(_paths.ChatWorktreeDirectory("s1"), "src", "a.cs"));
        var other = sut.IsProtected(Path.Combine(_paths.ChatOutputsDirectory("s2"), "a.txt"));

        // Assert
        await Assert.That(outputs).IsFalse();
        await Assert.That(attachment).IsFalse();
        await Assert.That(worktree).IsFalse();
        await Assert.That(other).IsTrue();
    }

    [Test]
    [Arguments("chat.json")]
    [Arguments("messages.jsonl")]
    [Arguments("tool-outputs")]
    public async Task IsProtected_CurrentChatOwnState_IsTrue(string name)
    {
        // Arrange
        var sut = SensitivePaths.Default(_paths, "s1");

        // Act
        var result = sut.IsProtected(Path.Combine(_paths.ChatDirectory("s1"), name));

        // Assert
        await Assert.That(result).IsTrue();
    }

    [Test]
    public async Task IsProtected_OrdinaryProjectFolder_IsFalse()
    {
        // Arrange
        var sut = SensitivePaths.Default(_paths);

        // Act
        var result = sut.IsProtected(Path.Combine(_paths.UserHome, "projects", "app", "a.cs"));

        // Assert
        await Assert.That(result).IsFalse();
    }

    [Test]
    public async Task IsProtected_NameSharingAPrefix_IsFalse()
    {
        // Arrange
        var sut = SensitivePaths.Default(_paths);

        // Act
        var result = sut.IsProtected(Path.Combine(_paths.UserHome, ".ssh-notes", "a.txt"));

        // Assert
        await Assert.That(result).IsFalse();
    }

    [Test]
    public async Task None_ProtectsNothing()
    {
        // Act
        var result = SensitivePaths.None.IsProtected(Path.Combine(_paths.UserHome, ".ssh"));

        // Assert
        await Assert.That(result).IsFalse();
    }
}
