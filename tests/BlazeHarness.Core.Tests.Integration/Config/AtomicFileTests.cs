using BlazeHarness.Core.Config;
using BlazeHarness.Tests.Shared;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;

namespace BlazeHarness.Core.Tests.Integration.Config;

internal sealed class AtomicFileTests : IDisposable
{
    private const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    private readonly TempFolder _temp = new("bh-atomic-");

    public static bool IsWindows => OperatingSystem.IsWindows();

    public void Dispose()
    {
        _temp.Dispose();
    }

    [Test]
    public async Task Write_ExistingFile_ReplacesItAndLeavesNoTempFile(CancellationToken cancellationToken)
    {
        // Arrange
        var path = _temp.Combine("data.bin");
        await File.WriteAllBytesAsync(path, [9, 9, 9, 9], cancellationToken);

        // Act
        AtomicFile.Write(path, [1, 2]);

        // Assert
        await Assert.That(await File.ReadAllBytesAsync(path, cancellationToken)).IsEquivalentTo(new byte[] { 1, 2 }, CollectionOrdering.Matching);
        await Assert.That(Directory.GetFiles(_temp.Root).Select(f => Path.GetFileName(f))).IsEquivalentTo(["data.bin"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task Write_MissingFolder_CreatesIt(CancellationToken cancellationToken)
    {
        // Arrange
        var path = _temp.Combine("a", "b", "data.bin");

        // Act
        AtomicFile.Write(path, [1]);

        // Assert
        await Assert.That(await File.ReadAllBytesAsync(path, cancellationToken)).IsEquivalentTo(new byte[] { 1 }, CollectionOrdering.Matching);
    }

    [Test]

    [SkipWhen("Unix file modes don't exist on Windows.", nameof(IsWindows))]
    [Arguments(UnixFileMode.UserRead | UnixFileMode.UserWrite)]
    [Arguments(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.GroupRead)]
    [UnsupportedOSPlatform("windows")]
    public async Task Write_ExistingFile_KeepsItsUnixMode(UnixFileMode mode, CancellationToken cancellationToken)
    {
        // Arrange
        var path = _temp.Combine("secret.bin");
        await File.WriteAllBytesAsync(path, [0], cancellationToken);
        File.SetUnixFileMode(path, mode);

        // Act
        AtomicFile.Write(path, [1]);

        // Assert
        await Assert.That(File.GetUnixFileMode(path)).IsEqualTo(mode);
    }

    [Test]

    [SkipWhen("Unix file modes don't exist on Windows.", nameof(IsWindows))]
    [UnsupportedOSPlatform("windows")]
    public async Task CreateStagingFile_RestrictiveTarget_IsRestrictedBeforeContentIsWritten(CancellationToken cancellationToken)
    {
        // Arrange
        var target = _temp.Combine("private.bin");
        await File.WriteAllBytesAsync(target, [0], cancellationToken);
        File.SetUnixFileMode(target, OwnerOnly);
        var staging = _temp.Combine("staging.bin");

        // Act
        using var stream = AtomicFile.CreateStagingFile(staging, target);

        // Assert
        await Assert.That(stream.Length).IsEqualTo(0);
        await Assert.That(File.GetUnixFileMode(staging)).IsEqualTo(OwnerOnly);
    }

    [Test]
    public async Task WriteAllOwnerOnlyTextAsync_Text_IsUtf8WithoutBomAndLeavesNoTempFile(CancellationToken cancellationToken)
    {
        // Arrange
        var path = _temp.Combine("nested", "doc.json");

        // Act
        await AtomicFile.WriteAllOwnerOnlyTextAsync(path, "caf\u00e9", cancellationToken);

        // Assert
        await Assert.That(await File.ReadAllBytesAsync(path, cancellationToken)).IsEquivalentTo(Encoding.UTF8.GetBytes("caf\u00e9"), CollectionOrdering.Matching);
        await Assert.That(Directory.GetFiles(_temp.Combine("nested")).Select(f => Path.GetFileName(f))).IsEquivalentTo(["doc.json"], CollectionOrdering.Matching);
    }

    [Test]

    [SkipWhen("Unix file modes don't exist on Windows.", nameof(IsWindows))]
    [UnsupportedOSPlatform("windows")]
    public async Task WriteAllOwnerOnlyTextAsync_NewFile_IsReadableOnlyByTheOwner(CancellationToken cancellationToken)
    {
        // Arrange
        var path = _temp.Combine("key.txt");

        // Act
        await AtomicFile.WriteAllOwnerOnlyTextAsync(path, "secret", cancellationToken);

        // Assert
        await Assert.That(File.GetUnixFileMode(path)).IsEqualTo(OwnerOnly);
        await Assert.That(await File.ReadAllTextAsync(path, cancellationToken)).IsEqualTo("secret");
    }

    [Test]
    public async Task WriteAllOwnerOnlyTextAsync_Replacement_RestrictsFileAndAllowsManualEditing(CancellationToken cancellationToken)
    {
        // Arrange
        var path = _temp.Combine("config.json");
        await File.WriteAllTextAsync(path, "before", cancellationToken);

        // Act
        await AtomicFile.WriteAllOwnerOnlyTextAsync(path, "saved", cancellationToken);

        // Assert
        await new FileInfo(path).ShouldBeOwnerOnly();
        await File.WriteAllTextAsync(path, "manually edited", cancellationToken);
        await Assert.That(await File.ReadAllTextAsync(path, cancellationToken)).IsEqualTo("manually edited");
        await Assert.That(Directory.GetFiles(_temp.Root).Select(f => Path.GetFileName(f))).IsEquivalentTo(["config.json"], CollectionOrdering.Matching);
    }

    [Test]

    [SkipUnless("Windows ACLs only.", nameof(IsWindows))]
    [Arguments(false)]
    [Arguments(true)]
    [SupportedOSPlatform("windows")]
    public async Task WriteAllOwnerOnlyTextAsync_OnWindows_OnlyGrantsTheCurrentUserAccess(bool replace, CancellationToken cancellationToken)
    {
        // Arrange
        var path = _temp.Combine("key.txt");
        if (replace)
        {
            await File.WriteAllTextAsync(path, "before", cancellationToken);
        }

        // Act
        await AtomicFile.WriteAllOwnerOnlyTextAsync(path, "secret", cancellationToken);

        // Assert
        using var identity = WindowsIdentity.GetCurrent();
        var security = new FileInfo(path).GetAccessControl(AccessControlSections.Access);
        await Assert.That(security.AreAccessRulesProtected).IsTrue();
        var rules = security.GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier))
            .Cast<FileSystemAccessRule>().ToList();
        await Assert.That(rules).HasSingleItem();
        var rule = rules[0];
        await Assert.That(rule.IdentityReference).IsEqualTo(identity.User);
        await Assert.That(rule.AccessControlType).IsEqualTo(AccessControlType.Allow);
        await Assert.That(rule.FileSystemRights).IsEqualTo(FileSystemRights.FullControl);
        await Assert.That(await File.ReadAllTextAsync(path, cancellationToken)).IsEqualTo("secret");
        await Assert.That(Directory.GetFiles(_temp.Root).Select(f => Path.GetFileName(f))).IsEquivalentTo(["key.txt"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task WriteAllOwnerOnlyTextAsync_Cancelled_LeavesTheOldContentAndNoTempFile(CancellationToken cancellationToken)
    {
        // Arrange
        var path = _temp.Combine("doc.txt");
        await File.WriteAllTextAsync(path, "old", cancellationToken);

        // Act
        var act = () => AtomicFile.WriteAllOwnerOnlyTextAsync(path, "new", new CancellationToken(canceled: true));

        // Assert
        await Assert.That(act).Throws<OperationCanceledException>();
        await Assert.That(await File.ReadAllTextAsync(path, cancellationToken)).IsEqualTo("old");
        await Assert.That(Directory.GetFiles(_temp.Root).Select(f => Path.GetFileName(f))).IsEquivalentTo(["doc.txt"], CollectionOrdering.Matching);
    }
}
