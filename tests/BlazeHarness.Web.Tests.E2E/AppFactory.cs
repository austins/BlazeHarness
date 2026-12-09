using BlazeHarness.Core;
using BlazeHarness.Core.Sandbox;
using BlazeHarness.Web.Hosting;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Hosting;
using TUnit.AspNetCore;

namespace BlazeHarness.Web.Tests.E2E;

/// <summary>
/// Hosts the app on a real Kestrel port with its own data folder, so instances can run side by side.
/// </summary>
internal sealed class AppFactory : TestWebApplicationFactory<Program>
{
    private readonly string _home;

    public AppFactory(string home)
    {
        _home = home;

        // Leave port selection to HostLauncher.PortSettingKey="0", which exercises the app's dynamic port 0 binding.
        UseKestrel();

        StartServer();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // Static web assets are read from the project's manifest instead of published wwwroot files.
        builder.UseStaticWebAssets();
        builder.UseEnvironment(Environments.Staging);
        builder.UseSetting(AppPaths.HomeSettingKey, _home);

        // A free port per instance, so parallel tests do not fight over the default one.
        builder.UseSetting(HostLauncher.PortSettingKey, "0");

        // Program starts the launcher, which would open the developer's default browser without this.
        builder.UseSetting(HostLauncher.NoBrowserSettingKey, "1");
        builder.ConfigureTestServices(services => services.AddSingleton<IShellSandbox, UnavailableShellSandbox>());
    }
}
