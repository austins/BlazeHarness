using BlazeHarness.Core.Config;
using BlazeHarness.Core.Permissions;
using BlazeHarness.Core.Tools.Files;
using BlazeHarness.Tests.Shared;
using Microsoft.Extensions.Logging.Abstractions;

namespace BlazeHarness.Core.Tests.Integration.Permissions;

internal sealed class PermissionDefaultsTests : IDisposable
{
    private static readonly string[] FilesAndWeb = ["files", "web"];
    private static readonly string[] WebOnly = ["web"];

    private readonly TempFolder _temp = new("bh-defaults-");
    private readonly JsonFileStore<AppConfig> _config;
    private readonly PermissionDefaults _sut;

    public PermissionDefaultsTests()
    {
        _config = new JsonFileStore<AppConfig>(Path.Combine(_temp.Root, "config.json"), NullLogger<JsonFileStore<AppConfig>>.Instance, TimeProvider.System, watch: false);
        _sut = new PermissionDefaults(_config, new AppPaths(Path.Combine(_temp.Root, "app"), _temp.Root));
    }

    public void Dispose()
    {
        _config.Dispose();
        _temp.Dispose();
    }

    [Test]
    public async Task SetMcpServerTrustedAsync_TrustThenUntrust_UpdatesTheList(CancellationToken cancellationToken)
    {
        // Act
        await _sut.SetMcpServerTrustedAsync("files", trusted: true, cancellationToken);
        await _sut.SetMcpServerTrustedAsync("files", trusted: true, cancellationToken);
        await _sut.SetMcpServerTrustedAsync("web", trusted: true, cancellationToken);
        var trusted = _sut.TrustedMcpServers.ToList();
        await _sut.SetMcpServerTrustedAsync("files", trusted: false, cancellationToken);

        // Assert
        await Assert.That(trusted).IsEquivalentTo(FilesAndWeb, CollectionOrdering.Matching);
        await Assert.That(_sut.TrustedMcpServers).IsEquivalentTo(WebOnly, CollectionOrdering.Matching);
        await Assert.That(_sut.IsMcpServerTrusted("web")).IsTrue();
        await Assert.That(_sut.IsMcpServerTrusted("files")).IsFalse();
    }

    [Test]
    public async Task IsMcpServerTrusted_NothingSaved_IsFalse()
    {
        // Assert
        await Assert.That(_sut.IsMcpServerTrusted("files")).IsFalse();
    }

    [Test]
    public async Task ProtectedFolders_NothingSaved_IsTheBuiltInList()
    {
        // Assert
        await Assert.That(_sut.UsesDefaultProtectedFolders).IsTrue();
        await Assert.That(_sut.ProtectedFolders).Contains(Path.Combine(_temp.Root, ".ssh"));
    }

    [Test]
    public async Task SaveProtectedFoldersAsync_AList_ReplacesTheBuiltInListKeepsTheAppFolderAndDropsRelativePaths(CancellationToken cancellationToken)
    {
        // Arrange
        var mine = Path.Combine(_temp.Root, "mine");

        // Act
        await _sut.SaveProtectedFoldersAsync([mine, "  ", mine, "relative/dir"], cancellationToken);

        // Assert
        await Assert.That(_sut.UsesDefaultProtectedFolders).IsFalse();
        await Assert.That(_sut.ProtectedFolders).IsEquivalentTo(new[] { mine }, CollectionOrdering.Matching);
        var sensitive = _sut.Sensitive();
        await Assert.That(sensitive.IsProtected(Path.Combine(mine, "a.txt"))).IsTrue();
        await Assert.That(sensitive.IsProtected(Path.Combine(_temp.Root, ".ssh", "id_rsa"))).IsFalse();
        await Assert.That(sensitive.IsProtected(Path.Combine(_temp.Root, "app", "config.json"))).IsTrue();
    }

    [Test]
    public async Task Sensitive_AskedAgain_ReusesTheListUntilTheSavedFoldersChange(CancellationToken cancellationToken)
    {
        // Arrange
        var first = _sut.Sensitive("s1");

        // Act
        var again = _sut.Sensitive("s1");
        var other = _sut.Sensitive("s2");
        await _sut.SaveProtectedFoldersAsync([Path.Combine(_temp.Root, "mine")], cancellationToken);
        var changed = _sut.Sensitive("s1");

        // Assert
        await Assert.That(again).IsSameReferenceAs(first);
        await Assert.That(other).IsNotSameReferenceAs(first);
        await Assert.That(changed).IsNotSameReferenceAs(first);
        await Assert.That(changed.Folders).Contains(RootedPath.CanonicalRoot(Path.Combine(_temp.Root, "mine")));
    }

    [Test]
    public async Task SaveProtectedFoldersAsync_Null_GoesBackToTheBuiltInList(CancellationToken cancellationToken)
    {
        // Arrange
        await _sut.SaveProtectedFoldersAsync([], cancellationToken);

        // Act
        await _sut.SaveProtectedFoldersAsync(null, cancellationToken);

        // Assert
        await Assert.That(_sut.UsesDefaultProtectedFolders).IsTrue();
    }

    [Test]
    [Arguments(true, AccessLevel.WriteInFolder)]
    [Arguments(false, AccessLevel.ReadOnly)]
    public async Task For_NothingSaved_GivesTheBuiltInStart(bool hasFolder, AccessLevel expected)
    {
        // Act
        var settings = _sut.For(hasFolder);

        // Assert
        await Assert.That(settings.Access).IsEqualTo(expected);
        await Assert.That(settings.Approvals).IsEqualTo(ApprovalMode.AskFirst);
        await Assert.That(_sut.AllowBypass).IsTrue();
    }

    [Test]
    public async Task SaveAsync_ReadOnlyAndAutoApprove_AppliesToNewChats(CancellationToken cancellationToken)
    {
        // Act
        await _sut.SaveAsync(new PermissionSettings(AccessLevel.ReadOnly, ApprovalMode.AutoApprove), allowBypass: false, cancellationToken);

        // Assert
        await Assert.That(_sut.For(hasFolder: true)).IsEqualTo(new PermissionSettings(AccessLevel.ReadOnly, ApprovalMode.AutoApprove));
        await Assert.That(_sut.AllowBypass).IsFalse();
    }

    [Test]
    public async Task SaveAsync_RiskyChoices_AreSavedAsTheBuiltInStart(CancellationToken cancellationToken)
    {
        // Act
        await _sut.SaveAsync(new PermissionSettings(AccessLevel.Unrestricted, ApprovalMode.NeverAsk), allowBypass: true, cancellationToken);

        // Assert
        await Assert.That(_sut.For(hasFolder: true)).IsEqualTo(PermissionSettings.Default);
        await Assert.That(_config.Current.DefaultAccess).IsEqualTo(AccessLevel.WriteInFolder);
        await Assert.That(_config.Current.DefaultApprovals).IsEqualTo(ApprovalMode.AskFirst);
    }

    [Test]
    public async Task Current_RiskyValuesEditedIntoTheConfig_AreIgnored(CancellationToken cancellationToken)
    {
        // Arrange
        await _config.UpdateAsync(c => c with { DefaultAccess = AccessLevel.Unrestricted, DefaultApprovals = ApprovalMode.NeverAsk }, cancellationToken);

        // Act
        var settings = _sut.For(hasFolder: true);

        // Assert
        await Assert.That(settings).IsEqualTo(PermissionSettings.Default);
    }

    [Test]
    public async Task SaveRulesAsync_Rules_AreKeptInOrderWithoutEmptyPatterns(CancellationToken cancellationToken)
    {
        // Arrange
        var deny = new PermissionRule(RuleTarget.ShellCommand, PermissionVerdict.Deny, "  git push*  ");
        var empty = new PermissionRule(RuleTarget.FilePath, PermissionVerdict.Ask, "  ");
        var allow = new PermissionRule(RuleTarget.FilePath, PermissionVerdict.Allow, "docs/**");

        // Act
        await _sut.SaveRulesAsync([deny, empty, allow], cancellationToken);

        // Assert
        await Assert.That(_sut.Rules).IsEquivalentTo(new[] { deny with { Pattern = "git push*" }, allow }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task SaveRulesAsync_Rules_SurviveReadingTheFileAgain(CancellationToken cancellationToken)
    {
        // Arrange
        var rule = new PermissionRule(RuleTarget.FilePath, PermissionVerdict.Ask, "**/.env");
        await _sut.SaveRulesAsync([rule], cancellationToken);
        var json = await File.ReadAllTextAsync(Path.Combine(_temp.Root, "config.json"), cancellationToken);

        // Assert
        await Assert.That(json).Contains("\"filePath\"");
        await Assert.That(json).Contains("\"ask\"");
    }
}
