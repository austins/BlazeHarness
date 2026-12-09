using BlazeHarness.Web.Hosting;
using BlazeHarness.Web.Resources;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using System.Globalization;

namespace BlazeHarness.Web.Tests.Unit.Hosting;

internal sealed class CultureEndpointsTests
{
    private readonly UiLanguages _languages = new([CultureInfo.GetCultureInfo("zh-Hans"), CultureInfo.GetCultureInfo("ru")]);

    [Test]
    [Arguments("en-US")]
    [Arguments("zh-Hans")]
    public async Task Set_UiLanguage_StoresTheCultureCookieForTheWholeApp(string culture)
    {
        // Arrange
        var context = new DefaultHttpContext();

        // Act
        var result = CultureEndpoints.Set(culture, _languages, context);

        // Assert
        await Assert.That(result).IsTypeOf<NoContent>();
        var cookie = context.Response.Headers.SetCookie.ToString();
        await Assert.That(cookie)
            .StartsWith($".AspNetCore.Culture={Uri.EscapeDataString($"c={culture}|uic={culture}")};")
            .And.Contains("path=/")
            .And.Contains("samesite=lax")
            .And.Contains("httponly")
            .And.Contains("max-age=31536000");
    }

    [Test]
    [Arguments("fr-FR")]
    [Arguments("zh")]
    [Arguments("not a culture")]
    public async Task Set_NotAUiLanguage_IsABadRequestAndSetsNoCookie(string culture)
    {
        // Arrange
        var context = new DefaultHttpContext();

        // Act
        var result = CultureEndpoints.Set(culture, _languages, context);

        // Assert
        await Assert.That(result).IsTypeOf<BadRequest>();
        await Assert.That(context.Response.Headers.SetCookie.ToString()).IsEmpty();
    }
}
