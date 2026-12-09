using BlazeHarness.Core.Permissions;
using BlazeHarness.Core.Tools;
using BlazeHarness.Tests.Shared;

namespace BlazeHarness.Core.Tests.Integration.Tools;

internal sealed class ToolContextTests : IDisposable
{
    private readonly TempFolder _temp = new("context-");

    public void Dispose()
    {
        _temp.Dispose();
    }

    [Test]
    public async Task TryResolve_ProtectedFile_IsRefusedAtExecution()
    {
        // Arrange
        var path = _temp.Combine("private.txt");
        var context = new ToolContext(_temp.Root).WithOutsideAllowed().WithSensitive(new SensitivePaths([path]));

        // Act
        var allowed = context.TryResolve(path, out _, out var error);

        // Assert
        await Assert.That(allowed).IsFalse();
        await Assert.That(error).Contains("protected");
    }

    [Test]
    public async Task TryResolve_RefusedFile_IsRefusedAtExecution()
    {
        // Arrange
        var rules = new[] { new PermissionRule(RuleTarget.FilePath, PermissionVerdict.Deny, "private.txt") };
        var context = new ToolContext(_temp.Root);
        context = context.WithRefused(new RefusedPaths(rules, context.Root));

        // Act
        var allowed = context.TryResolve("private.txt", out _, out var error);

        // Assert
        await Assert.That(allowed).IsFalse();
        await Assert.That(error).Contains("refused");
    }

    [Test]
    public async Task WithOutputLine_ThenWithCheckedPaths_KeepsBoth()
    {
        // Arrange
        List<string> seen = [];

        // Act
        var context = new ToolContext(_temp.Root).WithOutputLine(seen.Add).WithCheckedPaths([_temp.Combine("approved.txt")]);

        // Assert
        await Assert.That(context.OutputLine).IsNotNull();
        await Assert.That(context.TryResolve("other.txt", out _, out _)).IsFalse();
    }

    [Test]
    public async Task TryResolve_TargetOutsideCheckedPaths_IsRefused()
    {
        // Arrange
        var context = new ToolContext(_temp.Root).WithCheckedPaths([_temp.Combine("approved.txt")]);

        // Act
        var allowed = context.TryResolve("other.txt", out _, out var error);

        // Assert
        await Assert.That(allowed).IsFalse();
        await Assert.That(error).Contains("changed");
    }
}
