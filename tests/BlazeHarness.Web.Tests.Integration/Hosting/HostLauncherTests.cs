using BlazeHarness.Tests.Shared;
using BlazeHarness.Web.Hosting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.Extensions.DependencyInjection;
using System.Net;

namespace BlazeHarness.Web.Tests.Integration.Hosting;

internal sealed class HostLauncherTests
{
    [Test]
    public async Task ListeningPort_EphemeralListener_ReturnsTheBoundPort(CancellationToken cancellationToken)
    {
        // Arrange
        var builder = WebApplication.CreateBuilder();
        builder.Configuration[HostLauncher.NoBrowserSettingKey] = "1";
        HostLauncher.ConfigureKestrel(builder, IPAddress.Loopback, 0);
        await using var app = builder.Build();
        await app.StartAsync(cancellationToken).Bounded();
        try
        {
            // Act
            var port = HostLauncher.ListeningPort(app.Services.GetRequiredService<IServer>());

            // Assert
            await Assert.That(port).IsBetween(1, 65535);
            using var client = new HttpClient();
            using var response = await client.GetAsync(new Uri($"http://127.0.0.1:{port}/"), cancellationToken).Bounded();
            await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.NotFound);
        }
        finally
        {
            await app.StopAsync(cancellationToken).Bounded();
        }
    }
}
