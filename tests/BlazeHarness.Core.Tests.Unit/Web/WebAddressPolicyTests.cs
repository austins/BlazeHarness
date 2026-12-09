using BlazeHarness.Core.Web;
using System.Net;

namespace BlazeHarness.Core.Tests.Unit.Web;

internal sealed class WebAddressPolicyTests
{
    [Test]
    [Arguments("127.0.0.1")]
    [Arguments("10.1.2.3")]
    [Arguments("192.168.0.5")]
    [Arguments("172.16.0.1")]
    [Arguments("169.254.169.254")]
    [Arguments("100.64.0.1")]
    [Arguments("0.0.0.0")]
    [Arguments("::1")]
    [Arguments("fd00::1")]
    [Arguments("fe80::1")]
    [Arguments("::ffff:10.0.0.1")]
    public async Task IsPublic_PrivateOrLocal_False(string address)
    {
        // Act
        var result = WebAddressPolicy.IsPublic(IPAddress.Parse(address));

        // Assert
        await Assert.That(result).IsFalse();
    }

    [Test]
    [Arguments("8.8.8.8")]
    [Arguments("1.1.1.1")]
    [Arguments("2606:4700:4700::1111")]
    public async Task IsPublic_PublicAddress_True(string address)
    {
        // Act
        var result = WebAddressPolicy.IsPublic(IPAddress.Parse(address));

        // Assert
        await Assert.That(result).IsTrue();
    }
}
