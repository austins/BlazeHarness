using BlazeHarness.Core.Web;
using BlazeHarness.Core.Web.Content;
using Microsoft.Extensions.Time.Testing;

namespace BlazeHarness.Core.Tests.Unit.Web;

internal sealed class WebCacheTests
{
    private readonly FakeTimeProvider _time = new();
    private readonly WebCache _sut;

    public WebCacheTests()
    {
        _sut = new WebCache(_time);
    }

    [Test]
    public async Task Find_AfterAdd_ReturnsPageOnlyForSameChat()
    {
        // Arrange
        var address = new Uri("https://example.com/a");
        _sut.Add("one", address, Page(address));

        // Act / Assert
        await Assert.That(_sut.Find("one", address)).IsNotNull();
        await Assert.That(_sut.Find("two", address)).IsNull();
    }

    [Test]
    public async Task Find_AfterLifetime_ReturnsNull()
    {
        // Arrange
        var address = new Uri("https://example.com/a");
        _sut.Add("one", address, Page(address));

        // Act
        _time.Advance(WebCache.Lifetime + TimeSpan.FromSeconds(1));

        // Assert
        await Assert.That(_sut.Find("one", address)).IsNull();
    }

    [Test]
    public async Task Add_PastPageLimit_DropsOldest()
    {
        // Arrange
        for (var i = 0; i <= WebCache.MaxPagesPerChat; i++)
        {
            var address = new Uri($"https://example.com/{i}");
            _sut.Add("one", address, Page(address));
        }

        // Act / Assert
        await Assert.That(_sut.Find("one", new Uri("https://example.com/0"))).IsNull();
        await Assert.That(_sut.Find("one", new Uri($"https://example.com/{WebCache.MaxPagesPerChat}"))).IsNotNull();
    }

    [Test]
    public async Task Forget_RemovesChatPages()
    {
        // Arrange
        var address = new Uri("https://example.com/a");
        _sut.Add("one", address, Page(address));

        // Act
        _sut.Forget("one");

        // Assert
        await Assert.That(_sut.Find("one", address)).IsNull();
    }

    private static CachedPage Page(Uri address)
    {
        return new(address, new ExtractedDocument("t", "text", []));
    }
}
