using BlazeHarness.Core.Permissions;
using BlazeHarness.Core.Sandbox;

namespace BlazeHarness.Core.Tests.Unit.Permissions;

internal sealed class ForbiddenRuleTests
{
    [Test]
    public async Task New_NothingSet_HasNoMatchersAndTheDefaultStyle()
    {
        // Act
        var sut = new ForbiddenRule();

        // Assert
        await Assert.That(sut.Programs).IsEmpty();
        await Assert.That(sut.Arguments).IsEmpty();
        await Assert.That(sut.Flags).IsEmpty();
        await Assert.That(sut.Contains).IsEmpty();
        await Assert.That(sut.Platforms).IsEmpty();
        await Assert.That(sut.FlagStyle).IsEqualTo(FlagStyle.Posix);
        await Assert.That(sut.Risk).IsEmpty();
    }

    [Test]
    public async Task Find_RuleWithArgumentsAndNoFlags_MatchesTheLeadingArgumentsOnly()
    {
        // Arrange
        var sut = ForbiddenCommands.FromJson("""{ "rules": [ { "programs": ["dotnet"], "arguments": ["user-secrets", "list"], "risk": "Prints secrets." } ] }""", SandboxPlatform.Linux);

        // Act
        var match = sut.Find("dotnet user-secrets list");
        var other = sut.Find("dotnet user-secrets set a b");
        var shorter = sut.Find("dotnet user-secrets");

        // Assert
        await Assert.That(match).IsEqualTo(new ForbiddenMatch("Prints secrets."));
        await Assert.That(other).IsNull();
        await Assert.That(shorter).IsNull();
    }
}
