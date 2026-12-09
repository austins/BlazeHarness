using BlazeHarness.Tests.Shared;

namespace BlazeHarness.Core.Tests.Integration;

internal sealed class TempFolderTests
{
    public static bool IsWindows => OperatingSystem.IsWindows();

    [Test]
    public async Task Dispose_ReadOnlyFile_DeletesTheFolder(CancellationToken cancellationToken)
    {
        // Act
        string root;
        using (var sut = new TempFolder("bh-cleanup-"))
        {
            root = sut.Root;
            var path = sut.Combine("object.bin");
            await File.WriteAllTextAsync(path, "x", cancellationToken);
            File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.ReadOnly);
        }

        // Assert
        await Assert.That(Directory.Exists(root)).IsFalse();
    }

    [Test]
    [SkipUnless("Windows file locking only.", nameof(IsWindows))]
    public async Task Dispose_FileOpenForAMoment_WaitsAndDeletesTheFolder()
    {
        // Arrange
        using var sut = new TempFolder("bh-cleanup-");
        using var busy = new FileStream(sut.Combine("busy.bin"), FileMode.Create, FileAccess.ReadWrite, FileShare.None);
        using var release = new Timer(_ => busy.Dispose(), null, TimeSpan.FromMilliseconds(500), Timeout.InfiniteTimeSpan);

        // Act
#pragma warning disable IDISP016, IDISP017 // Disposing explicitly is the act under test; the second dispose at scope end does nothing.
        sut.Dispose();
#pragma warning restore IDISP016, IDISP017

        // Assert
        await Assert.That(Directory.Exists(sut.Root)).IsFalse();
    }

    [Test]
    [SkipUnless("Windows file attributes only.", nameof(IsWindows))]
    public async Task Dispose_HiddenGitFolderWithAReadOnlyObject_DeletesTheFolder(CancellationToken cancellationToken)
    {
        // Act
        string root;
        using (var sut = new TempFolder("bh-cleanup-"))
        {
            root = sut.Root;
            var git = sut.CreateDirectory(".git");
            File.SetAttributes(git, File.GetAttributes(git) | FileAttributes.Hidden);
            var path = Path.Combine(sut.CreateDirectory(".git", "objects", "ab"), "object.bin");
            await File.WriteAllTextAsync(path, "x", cancellationToken);
            File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.ReadOnly);
        }

        // Assert
        await Assert.That(Directory.Exists(root)).IsFalse();
    }
}
