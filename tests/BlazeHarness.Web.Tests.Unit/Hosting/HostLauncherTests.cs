#pragma warning disable S1313 // The addresses and http URLs are sample inputs for URL formatting; nothing connects to them.
#pragma warning disable S5332 // The addresses and http URLs are sample inputs for URL formatting; nothing connects to them.
using BlazeHarness.Core.Logging;
using BlazeHarness.Web.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using System.Net;

namespace BlazeHarness.Web.Tests.Unit.Hosting;

internal sealed class HostLauncherTests
{
    [Test]
    public async Task ConfigureLogging_DefaultProviders_LeavesOnlyTheRedactingProvider()
    {
        // Arrange
        var services = new ServiceCollection();
        services.AddLogging(logging =>
        {
            logging.AddConsole();
            logging.AddDebug();
            HostLauncher.ConfigureLogging(logging, Path.GetFullPath("."), new FakeTimeProvider());
        });
        using var provider = services.BuildServiceProvider();

        // Act
        var loggers = provider.GetServices<ILoggerProvider>();

        // Assert
        var logger = await Assert.That(loggers).HasSingleItem();
        await Assert.That(logger).IsTypeOf<FileLoggerProvider>();
    }

    [Test]
    [Arguments("0.0.0.0", true)]
    [Arguments(" 0.0.0.0 ", true)]
    [Arguments("localhost", false)]
    [Arguments("127.0.0.1", false)]
    [Arguments("192.168.1.5", false)]
    [Arguments("", false)]
    public async Task ConfiguredHost_FromEnvironment_OnlyAllInterfacesOptsIn(string value, bool expectedAny)
    {
        // Act
        var address = HostLauncher.ConfiguredHost([], Setting(HostLauncher.HostSettingKey, value));

        // Assert
        await Assert.That(address).IsEqualTo(expectedAny ? IPAddress.Any : IPAddress.Loopback);
    }

    [Test]
    public async Task ReachableUrls_AddressesAndName_ListsEachWithThePort()
    {
        // Act
        var urls = HostLauncher.ReachableUrls([IPAddress.Parse("192.168.1.38"), IPAddress.Parse("10.0.0.4")], "mypc", 5877);

        // Assert
        await Assert.That(urls).IsEquivalentTo(
            [
                "http://192.168.1.38:5877",
                "http://10.0.0.4:5877",
                "http://mypc:5877 (only if your network resolves the name)",
            ],
            CollectionOrdering.Matching);
    }

    [Test]
    public async Task ReachableUrls_NoName_ListsOnlyAddresses()
    {
        // Act
        var urls = HostLauncher.ReachableUrls([IPAddress.Parse("192.168.1.38")], string.Empty, 5877);

        // Assert
        await Assert.That(urls).IsEquivalentTo(["http://192.168.1.38:5877"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task ConfiguredHost_NothingSet_IsLoopback()
    {
        // Act
        var address = HostLauncher.ConfiguredHost([], Setting("x", null));

        // Assert
        await Assert.That(address).IsEqualTo(IPAddress.Loopback);
    }

    [Test]
    public async Task ConfiguredHost_ArgAndEnvironment_ArgWins()
    {
        // Act
        var address = HostLauncher.ConfiguredHost(["--host", "0.0.0.0"], Setting(HostLauncher.HostSettingKey, "localhost"));

        // Assert
        await Assert.That(address).IsEqualTo(IPAddress.Any);
    }

    [Test]
    public async Task ConfiguredPort_NothingSet_UsesTheDefault()
    {
        // Act
        var port = HostLauncher.ConfiguredPort([], Setting("x", null));

        // Assert
        await Assert.That(port).IsEqualTo(HostLauncher.DefaultPort);
    }

    [Test]
    [Arguments("8123", 8123)]
    [Arguments("0", 0)]
    public async Task ConfiguredPort_FromArgs_ParsesIt(string value, int expected)
    {
        // Act
        var port = HostLauncher.ConfiguredPort(["--port", value], Setting("x", null));

        // Assert
        await Assert.That(port).IsEqualTo(expected);
    }

    [Test]
    [Arguments("abc")]
    [Arguments("70000")]
    [Arguments("-1")]
    public async Task ConfiguredPort_InvalidArg_Throws(string value)
    {
        // Act
        var act = () => HostLauncher.ConfiguredPort(["--port", value], Setting("x", null));

        // Assert
        await Assert.That(act).Throws<InvalidOperationException>();
    }

    [Test]
    public async Task ConfiguredPort_OnlyEnvironment_UsesIt()
    {
        // Act
        var port = HostLauncher.ConfiguredPort([], Setting(HostLauncher.PortSettingKey, "9001"));

        // Assert
        await Assert.That(port).IsEqualTo(9001);
    }

    [Test]
    public async Task ConfiguredPort_ArgAndEnvironment_ArgWins()
    {
        // Act
        var port = HostLauncher.ConfiguredPort(["--port", "8123"], Setting(HostLauncher.PortSettingKey, "9001"));

        // Assert
        await Assert.That(port).IsEqualTo(8123);
    }

    [Test]
    [Arguments("not a number")]
    [Arguments("99999")]
    public async Task ConfiguredPort_InvalidEnvironment_Throws(string value)
    {
        // Act
        var act = () => HostLauncher.ConfiguredPort([], Setting(HostLauncher.PortSettingKey, value));

        // Assert
        await Assert.That(act).Throws<InvalidOperationException>();
    }

    [Test]
    public async Task ConfiguredPort_PortFlagWithoutValue_FallsBackToTheEnvironment()
    {
        // Act
        var port = HostLauncher.ConfiguredPort(["--port"], Setting(HostLauncher.PortSettingKey, "9001"));

        // Assert
        await Assert.That(port).IsEqualTo(9001);
    }

    [Test]
    public async Task ShouldOpenBrowser_Nothing_IsTrue()
    {
        // Act
        var open = HostLauncher.ShouldOpenBrowser([], Setting("x", null));

        // Assert
        await Assert.That(open).IsTrue();
    }

    [Test]
    public async Task ShouldOpenBrowser_NoBrowserFlag_IsFalse()
    {
        // Act
        var open = HostLauncher.ShouldOpenBrowser(["--no-browser"], Setting("x", null));

        // Assert
        await Assert.That(open).IsFalse();
    }

    [Test]
    public async Task ShouldOpenBrowser_EnvironmentSet_IsFalse()
    {
        // Act
        var open = HostLauncher.ShouldOpenBrowser([], Setting(HostLauncher.NoBrowserSettingKey, "1"));

        // Assert
        await Assert.That(open).IsFalse();
    }

    [Test]
    public async Task ShouldOpenBrowser_EnvironmentEmpty_IsTrue()
    {
        // Act
        var open = HostLauncher.ShouldOpenBrowser([], Setting(HostLauncher.NoBrowserSettingKey, string.Empty));

        // Assert
        await Assert.That(open).IsTrue();
    }

    private static IConfiguration Setting(string key, string? value)
    {
        var configuration = IConfiguration.Mock();
        configuration.Item(key).Returns(value);
        return configuration.Object;
    }
}
