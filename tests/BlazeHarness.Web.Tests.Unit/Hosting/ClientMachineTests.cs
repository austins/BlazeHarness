using BlazeHarness.Web.Hosting;
using System.Net;

namespace BlazeHarness.Web.Tests.Unit.Hosting;

internal sealed class ClientMachineTests
{
    [Test]
    [Arguments("127.0.0.1", "127.0.0.1", true)]
    [Arguments("::1", "::1", true)]
    [Arguments("::ffff:127.0.0.1", "::ffff:127.0.0.1", true)]
    [Arguments("192.168.1.5", "192.168.1.5", true)]
    [Arguments("::ffff:192.168.1.5", "192.168.1.5", true)]
    [Arguments("192.168.1.9", "192.168.1.5", false)]
    public async Task IsLocalConnection_Addresses_ComparesThem(string remote, string local, bool expected)
    {
        // Act
        var isLocal = ClientMachine.IsLocalConnection(IPAddress.Parse(remote), IPAddress.Parse(local));

        // Assert
        await Assert.That(isLocal).IsEqualTo(expected);
    }

    [Test]
    public async Task IsLocalConnection_NoRemoteAddress_ReturnsFalse()
    {
        // Act
        var isLocal = ClientMachine.IsLocalConnection(null, IPAddress.Loopback);

        // Assert
        await Assert.That(isLocal).IsFalse();
    }
}
