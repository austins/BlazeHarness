#pragma warning disable S5332 // The policy under test must accept and reject plain http addresses.
using BlazeHarness.Core.Web.Browser;

namespace BlazeHarness.Core.Tests.Unit.Web.Browser;

internal sealed class BrowserAddressPolicyTests
{
    [Test]
    [Arguments("http://localhost:3000/")]
    [Arguments("https://localhost/")]
    [Arguments("http://127.0.0.1:8080/a?b=1")]
    [Arguments("http://127.5.6.7/")]
    [Arguments("http://[::1]:5000/")]
    [Arguments("http://app.localhost:3000/")]
    [Arguments("http://LOCALHOST:3000/")]
    public async Task Refusal_LoopbackPage_IsAllowed(string address)
    {
        // Act
        var result = BrowserAddressPolicy.Refusal(new Uri(address), 5380);

        // Assert
        await Assert.That(result).IsNull();
    }

    [Test]
    [Arguments("https://example.com/")]
    [Arguments("http://192.168.1.10:3000/")]
    [Arguments("http://10.0.0.1/")]
    [Arguments("http://169.254.169.254/")]
    [Arguments("http://localhost.evil.com/")]
    [Arguments("http://[::ffff:8.8.8.8]/")]
    public async Task Refusal_NotThisComputer_IsRefused(string address)
    {
        // Act
        var result = BrowserAddressPolicy.Refusal(new Uri(address), 5380);

        // Assert
        await Assert.That(result).Contains("this computer");
    }

    [Test]
    [Arguments("file:///etc/passwd")]
    [Arguments("ftp://localhost/")]
    [Arguments("data:text/html,hi")]
    public async Task Refusal_OtherScheme_IsRefused(string address)
    {
        // Act
        var result = BrowserAddressPolicy.Refusal(new Uri(address), null);

        // Assert
        await Assert.That(result).Contains("http");
    }

    [Test]
    [Arguments("http://localhost:5380/")]
    [Arguments("http://127.0.0.1:5380/_blazor")]
    [Arguments("http://[::1]:5380/")]
    public async Task Refusal_AppPort_IsRefused(string address)
    {
        // Act
        var result = BrowserAddressPolicy.Refusal(new Uri(address), 5380);

        // Assert
        await Assert.That(result).Contains(AppConstants.AppName);
    }

    [Test]
    public async Task Refusal_UnknownAppPort_AllowsAnyLoopbackPort()
    {
        // Act
        var result = BrowserAddressPolicy.Refusal(new Uri("http://localhost:5380/"), null);

        // Assert
        await Assert.That(result).IsNull();
    }

    [Test]
    [Arguments("http://LocalHost:3000/x", "localhost:3000")]
    [Arguments("http://localhost/", "localhost:80")]
    [Arguments("https://localhost/", "localhost:443")]
    [Arguments("http://[::1]:5000/", "[::1]:5000")]
    public async Task OriginOf_Address_GivesHostAndPort(string address, string expected)
    {
        // Act
        var result = BrowserAddressPolicy.OriginOf(new Uri(address));

        // Assert
        await Assert.That(result).IsEqualTo(expected);
    }
}
