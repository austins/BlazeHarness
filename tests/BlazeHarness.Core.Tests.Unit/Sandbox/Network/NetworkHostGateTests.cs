using BlazeHarness.Core.Agent;
using BlazeHarness.Core.Permissions;
using BlazeHarness.Core.Sandbox.Network;

namespace BlazeHarness.Core.Tests.Unit.Sandbox.Network;

internal sealed class NetworkHostGateTests
{
    private readonly PermissionEngine _permissions = new();
    private readonly Mock<IHostApprover> _approver = IHostApprover.Mock();

    [Test]
    public async Task RequestAsync_AllowRule_AllowsWithoutAsking(CancellationToken cancellationToken)
    {
        // Arrange
        _permissions.Rules = () => [new PermissionRule(RuleTarget.NetworkHost, PermissionVerdict.Allow, "*.npmjs.org")];
        var sut = new NetworkHostGate(_permissions, _approver.Object, "c1");

        // Act
        var access = await sut.RequestAsync("registry.npmjs.org", cancellationToken);

        // Assert
        await Assert.That(access.Allowed).IsTrue();
        _approver.RequestHostAsync(Any<string>(), Any<string>(), Any<bool>(), Any<CancellationToken>()).WasNeverCalled();
    }

    [Test]
    public async Task RequestAsync_DenyRule_RefusesAndRecordsTheReason(CancellationToken cancellationToken)
    {
        // Arrange
        _permissions.Rules = () => [new PermissionRule(RuleTarget.NetworkHost, PermissionVerdict.Deny, "evil.com")];
        var sut = new NetworkHostGate(_permissions, _approver.Object, "c1");

        // Act
        var access = await sut.RequestAsync("evil.com", cancellationToken);

        // Assert
        await Assert.That(access.Allowed).IsFalse();
        var refusal = await Assert.That(sut.GetRefusals()).HasSingleItem();
        await Assert.That(refusal).Contains("evil.com");
    }

    [Test]
    public async Task RequestAsync_AllowOnce_AsksOncePerHostForTheCall(CancellationToken cancellationToken)
    {
        // Arrange
        _approver.RequestHostAsync("c1", "example.com", true, Any<CancellationToken>()).Returns(ApprovalChoice.AllowOnce);
        var sut = new NetworkHostGate(_permissions, _approver.Object, "c1");

        // Act
        var first = await sut.RequestAsync("example.com", cancellationToken);
        var second = await sut.RequestAsync("example.com", cancellationToken);

        // Assert
        await Assert.That((first.Allowed, second.Allowed)).IsEqualTo((true, true));
        _approver.RequestHostAsync("c1", "example.com", true, Any<CancellationToken>()).WasCalled(Times.Once);
        await Assert.That(_permissions.EvaluateNetworkHost("example.com").Verdict).IsEqualTo(PermissionVerdict.Ask);
    }

    [Test]
    public async Task RequestAsync_Deny_RefusesTheHostForTheRestOfTheCall(CancellationToken cancellationToken)
    {
        // Arrange
        _approver.RequestHostAsync("c1", "example.com", true, Any<CancellationToken>()).Returns(ApprovalChoice.Deny);
        var sut = new NetworkHostGate(_permissions, _approver.Object, "c1");

        // Act
        await sut.RequestAsync("example.com", cancellationToken);
        var again = await sut.RequestAsync("example.com", cancellationToken);

        // Assert
        await Assert.That(again.Allowed).IsFalse();
        _approver.RequestHostAsync("c1", "example.com", true, Any<CancellationToken>()).WasCalled(Times.Once);
    }

    [Test]
    public async Task RequestAsync_AllowForChat_RemembersTheHost(CancellationToken cancellationToken)
    {
        // Arrange
        _approver.RequestHostAsync("c1", "example.com", true, Any<CancellationToken>()).Returns(ApprovalChoice.AllowForChat);
        var sut = new NetworkHostGate(_permissions, _approver.Object, "c1");

        // Act
        await sut.RequestAsync("example.com", cancellationToken);

        // Assert
        await Assert.That(_permissions.EvaluateNetworkHost("example.com").Verdict).IsEqualTo(PermissionVerdict.Allow);
    }

    [Test]
    public async Task RequestAsync_AskRule_CannotBeRemembered(CancellationToken cancellationToken)
    {
        // Arrange
        _permissions.Rules = () => [new PermissionRule(RuleTarget.NetworkHost, PermissionVerdict.Ask, "example.com")];
        _approver.RequestHostAsync("c1", "example.com", false, Any<CancellationToken>()).Returns(ApprovalChoice.AllowForChat);
        var sut = new NetworkHostGate(_permissions, _approver.Object, "c1");

        // Act
        var access = await sut.RequestAsync("example.com", cancellationToken);

        // Assert
        await Assert.That(access.Allowed).IsTrue();
        await Assert.That(_permissions.EvaluateNetworkHost("example.com").Verdict).IsEqualTo(PermissionVerdict.Ask);
    }

    [Test]
    public async Task RequestAsync_NoApprover_Refuses(CancellationToken cancellationToken)
    {
        // Arrange
        var sut = new NetworkHostGate(_permissions, null, "c1");

        // Act
        var access = await sut.RequestAsync("example.com", cancellationToken);

        // Assert
        await Assert.That(access.Allowed).IsFalse();
        await Assert.That(sut.GetRefusals()).HasSingleItem();
    }

    [Test]
    public async Task RequestAsync_NeverAsk_RefusesWithoutAsking(CancellationToken cancellationToken)
    {
        // Arrange
        _permissions.Settings = new PermissionSettings(AccessLevel.WriteInFolder, ApprovalMode.NeverAsk);
        var sut = new NetworkHostGate(_permissions, _approver.Object, "c1");

        // Act
        var access = await sut.RequestAsync("example.com", cancellationToken);

        // Assert
        await Assert.That(access.Allowed).IsFalse();
        _approver.RequestHostAsync(Any<string>(), Any<string>(), Any<bool>(), Any<CancellationToken>()).WasNeverCalled();
    }
}
