using BlazeHarness.Core.Config;
using BlazeHarness.Tests.Shared;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;

namespace BlazeHarness.Core.Tests.Integration.Config;

internal sealed class PrivateStorageTests : IDisposable
{
    private readonly TempFolder _temp = new("bh-private-");

    public static bool IsWindows => OperatingSystem.IsWindows();

    public void Dispose()
    {
        _temp.Dispose();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task OpenWrite_PrivateWrites_LeaveDirectoryAndOtherFilePermissionsAlone(bool append, CancellationToken cancellationToken)
    {
        // Arrange
        var path = _temp.CreateDirectory("private");
        var script = Path.Combine(path, "script");
        await File.WriteAllTextAsync(script, "content", cancellationToken);
        var executable = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.OtherRead;
        var directoryMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.GroupRead | UnixFileMode.GroupExecute;
        string? directoryAcl = null;
        string? scriptAcl = null;
        if (OperatingSystem.IsWindows())
        {
            directoryAcl = new DirectoryInfo(path).GetAccessControl(AccessControlSections.Access).GetSecurityDescriptorSddlForm(AccessControlSections.Access);
            scriptAcl = new FileInfo(script).GetAccessControl(AccessControlSections.Access).GetSecurityDescriptorSddlForm(AccessControlSections.Access);
        }
        else
        {
            File.SetUnixFileMode(path, directoryMode);
            File.SetUnixFileMode(script, executable);
        }

        // Act
        var target = Path.Combine(path, "private.txt");
        if (append)
        {
            await using var stream = PrivateStorage.OpenWrite(target, FileMode.Append);
            await stream.WriteAsync(Encoding.UTF8.GetBytes("private"), cancellationToken);
        }
        else
        {
            await AtomicFile.WriteAllOwnerOnlyTextAsync(target, "private", cancellationToken);
        }

        // Assert
        await new FileInfo(target).ShouldBeOwnerOnly();
        await Assert.That(await File.ReadAllTextAsync(script, cancellationToken)).IsEqualTo("content");
        if (OperatingSystem.IsWindows())
        {
            await Assert.That(new DirectoryInfo(path).GetAccessControl(AccessControlSections.Access).GetSecurityDescriptorSddlForm(AccessControlSections.Access)).IsEqualTo(directoryAcl);
            await Assert.That(new FileInfo(script).GetAccessControl(AccessControlSections.Access).GetSecurityDescriptorSddlForm(AccessControlSections.Access)).IsEqualTo(scriptAcl);
        }
        else
        {
            await Assert.That(File.GetUnixFileMode(path)).IsEqualTo(directoryMode);
            await Assert.That(File.GetUnixFileMode(script)).IsEqualTo(executable);
        }
    }

    [Test]
    public async Task OpenWrite_MissingFile_IsOwnerOnlyBeforeContentIsWritten()
    {
        // Arrange
        var path = _temp.Combine("private.txt");

        // Act
        using var stream = PrivateStorage.OpenWrite(path, FileMode.CreateNew);

        // Assert
        await Assert.That(stream.Length).IsEqualTo(0);
        await new FileInfo(path).ShouldBeOwnerOnly();
    }

    [Test]
    public async Task OpenWrite_Append_RestrictsPermissionsAndKeepsContents(CancellationToken cancellationToken)
    {
        // Arrange
        var path = _temp.Combine("private.txt");
        await File.WriteAllTextAsync(path, "before", cancellationToken);
        if (OperatingSystem.IsWindows())
        {
            var security = new FileInfo(path).GetAccessControl();
#pragma warning disable S2612 // The test deliberately widens the mode so OpenWrite must restore owner-only.
            security.AddAccessRule(new FileSystemAccessRule(
                new SecurityIdentifier(WellKnownSidType.WorldSid, null),
                FileSystemRights.Read,
                AccessControlType.Allow));
#pragma warning restore S2612
            new FileInfo(path).SetAccessControl(security);
        }
        else
        {
#pragma warning disable S2612 // The test deliberately widens the mode so OpenWrite must restore owner-only.
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
#pragma warning restore S2612
        }

        // Act
        await using (var stream = PrivateStorage.OpenWrite(path, FileMode.Append))
        {
            await new FileInfo(path).ShouldBeOwnerOnly();
            await stream.WriteAsync(Encoding.UTF8.GetBytes("after"), cancellationToken);
        }

        // Assert
        await Assert.That(await File.ReadAllTextAsync(path, cancellationToken)).IsEqualTo("beforeafter");
    }

    [Test]

    [SkipUnless("Windows ACLs only.", nameof(IsWindows))]
    [Arguments(FileMode.CreateNew, FileOptions.None)]
    [Arguments(FileMode.CreateNew, FileOptions.Asynchronous)]
    [Arguments(FileMode.Append, FileOptions.None)]
    [Arguments(FileMode.Append, FileOptions.Asynchronous)]
    [SupportedOSPlatform("windows")]
    public async Task OpenWrite_OnWindows_HandleCanReadAndUpdatePermissions(FileMode mode, FileOptions options, CancellationToken cancellationToken)
    {
        // Arrange
        var path = _temp.Combine("private.txt");
        var before = mode == FileMode.Append ? "before" : string.Empty;
        if (mode == FileMode.Append)
        {
            await File.WriteAllTextAsync(path, before, cancellationToken);
        }

        // Act
        await using (var stream = PrivateStorage.OpenWrite(path, mode, options: options))
        {
            var security = stream.GetAccessControl();
            security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            stream.SetAccessControl(security);
            await new FileInfo(path).ShouldBeOwnerOnly();
            await stream.WriteAsync(Encoding.UTF8.GetBytes("after"), cancellationToken);
        }

        // Assert
        await Assert.That(await File.ReadAllTextAsync(path, cancellationToken)).IsEqualTo(before + "after");
        await new FileInfo(path).ShouldBeOwnerOnly();
    }

    [Test]
    public async Task OpenWrite_ExclusiveCreationCannotReplaceFile_PreservesContents(CancellationToken cancellationToken)
    {
        // Arrange
        var path = _temp.Combine("private.txt");
        await File.WriteAllTextAsync(path, "kept", cancellationToken);

        // Act
        var act = () => PrivateStorage.OpenWrite(path, FileMode.CreateNew);

        // Assert
        await Assert.That(act).Throws<IOException>();
        await Assert.That(await File.ReadAllTextAsync(path, cancellationToken)).IsEqualTo("kept");
    }

    [Test]
    [SkipUnless(SymlinkSupport.Reason, nameof(SymlinkSupport.CanCreate), typeof(SymlinkSupport))]
    public async Task OpenWrite_Link_ThrowsWithoutChangingTarget(CancellationToken cancellationToken)
    {
        // Arrange
        var target = _temp.Combine("target");
        await File.WriteAllTextAsync(target, "kept", cancellationToken);
        var link = _temp.Combine("link");
        File.CreateSymbolicLink(link, target);
        var mode = OperatingSystem.IsWindows() ? default : File.GetUnixFileMode(target);

        // Act
        var act = () => PrivateStorage.OpenWrite(link, FileMode.Append);

        // Assert
        await Assert.That(act).Throws<IOException>();
        await Assert.That(await File.ReadAllTextAsync(target, cancellationToken)).IsEqualTo("kept");
        if (!OperatingSystem.IsWindows())
        {
            await Assert.That(File.GetUnixFileMode(target)).IsEqualTo(mode);
        }
    }
}
