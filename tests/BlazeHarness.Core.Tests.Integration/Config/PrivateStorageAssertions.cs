using System.Security.AccessControl;
using System.Security.Principal;

namespace BlazeHarness.Core.Tests.Integration.Config;

internal static class PrivateStorageAssertions
{
    extension(FileInfo entry)
    {
        public async Task ShouldBeOwnerOnly()
        {
            if (OperatingSystem.IsWindows())
            {
                var security = entry.GetAccessControl(AccessControlSections.Access);
                await Assert.That(security.AreAccessRulesProtected).IsTrue();
                var rules = security.GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier))
                    .Cast<FileSystemAccessRule>().ToList();
                await Assert.That(rules).HasSingleItem();
                var rule = rules[0];
                using var identity = WindowsIdentity.GetCurrent();
                await Assert.That(rule.IdentityReference).IsEqualTo(identity.User);
                await Assert.That(rule.AccessControlType).IsEqualTo(AccessControlType.Allow);
                await Assert.That(rule.FileSystemRights).IsEqualTo(FileSystemRights.FullControl);
                await Assert.That(rule.InheritanceFlags).IsEqualTo(InheritanceFlags.None);
            }
            else
            {
                await Assert.That(File.GetUnixFileMode(entry.FullName)).IsEqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }
        }
    }
}
