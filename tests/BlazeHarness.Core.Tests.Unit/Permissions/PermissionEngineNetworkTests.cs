using BlazeHarness.Core.Permissions;

namespace BlazeHarness.Core.Tests.Unit.Permissions;

internal sealed class PermissionEngineNetworkTests
{
    private readonly PermissionEngine _sut = new();

    [Test]
    [Arguments(ApprovalMode.AskFirst)]
    [Arguments(ApprovalMode.AutoApprove)]
    public async Task EvaluateNetworkHost_UnlistedHost_AsksAndKeysByHost(ApprovalMode approvals)
    {
        // Arrange
        _sut.Settings = new PermissionSettings(AccessLevel.WriteInFolder, approvals);

        // Act
        var decision = _sut.EvaluateNetworkHost("Registry.NPMJS.org");

        // Assert
        await Assert.That(decision.Verdict).IsEqualTo(PermissionVerdict.Ask);
        await Assert.That(decision.GrantKey).IsEqualTo("net:registry.npmjs.org");
    }

    [Test]
    public async Task EvaluateNetworkHost_NeverAsk_RefusesAnUnlistedHost()
    {
        // Arrange
        _sut.Settings = new PermissionSettings(AccessLevel.WriteInFolder, ApprovalMode.NeverAsk);

        // Act
        var decision = _sut.EvaluateNetworkHost("example.com");

        // Assert
        await Assert.That(decision.Verdict).IsEqualTo(PermissionVerdict.Deny);
    }

    [Test]
    public async Task EvaluateNetworkHost_NeverAskWithAllowRule_Allows()
    {
        // Arrange
        _sut.Settings = new PermissionSettings(AccessLevel.WriteInFolder, ApprovalMode.NeverAsk);
        _sut.Rules = () => [new PermissionRule(RuleTarget.NetworkHost, PermissionVerdict.Allow, "*.npmjs.org")];

        // Act
        var decision = _sut.EvaluateNetworkHost("registry.npmjs.org");

        // Assert
        await Assert.That(decision.Verdict).IsEqualTo(PermissionVerdict.Allow);
    }

    [Test]
    public async Task EvaluateNetworkHost_DenyRuleBeatsAnAllowRuleAndAGrant()
    {
        // Arrange
        _sut.Remember("net:evil.example.com");
        _sut.Rules = () =>
        [
            new PermissionRule(RuleTarget.NetworkHost, PermissionVerdict.Allow, "*.example.com"),
            new PermissionRule(RuleTarget.NetworkHost, PermissionVerdict.Deny, "evil.example.com"),
        ];

        // Act
        var decision = _sut.EvaluateNetworkHost("evil.example.com");

        // Assert
        await Assert.That(decision.Verdict).IsEqualTo(PermissionVerdict.Deny);
    }

    [Test]
    public async Task EvaluateNetworkHost_AskRule_AsksEveryTimeEvenAfterAGrant()
    {
        // Arrange
        _sut.Remember("net:example.com");
        _sut.Rules = () => [new PermissionRule(RuleTarget.NetworkHost, PermissionVerdict.Ask, "example.com")];

        // Act
        var decision = _sut.EvaluateNetworkHost("example.com");

        // Assert
        await Assert.That(decision.Verdict).IsEqualTo(PermissionVerdict.Ask);
        await Assert.That(decision.GrantKey).IsNull();
    }

    [Test]
    public async Task EvaluateNetworkHost_AskRuleWhenNeverAsk_Refuses()
    {
        // Arrange
        _sut.Settings = new PermissionSettings(AccessLevel.WriteInFolder, ApprovalMode.NeverAsk);
        _sut.Rules = () => [new PermissionRule(RuleTarget.NetworkHost, PermissionVerdict.Ask, "example.com")];

        // Act
        var decision = _sut.EvaluateNetworkHost("example.com");

        // Assert
        await Assert.That(decision.Verdict).IsEqualTo(PermissionVerdict.Deny);
    }

    [Test]
    public async Task EvaluateNetworkHost_AfterRemember_Allows()
    {
        // Arrange
        _sut.Remember("net:example.com");

        // Act
        var decision = _sut.EvaluateNetworkHost("EXAMPLE.com");

        // Assert
        await Assert.That(decision.Verdict).IsEqualTo(PermissionVerdict.Allow);
    }

    [Test]
    public async Task EvaluateNetworkHost_WebHostRule_DoesNotApply()
    {
        // Arrange
        _sut.Rules = () => [new PermissionRule(RuleTarget.WebHost, PermissionVerdict.Allow, "example.com")];

        // Act
        var decision = _sut.EvaluateNetworkHost("example.com");

        // Assert
        await Assert.That(decision.Verdict).IsEqualTo(PermissionVerdict.Ask);
    }
}
