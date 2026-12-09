using BlazeHarness.Core.Web.Browser;
using PuppeteerSharp;

namespace BlazeHarness.Core.Tests.Unit.Web.Browser;

internal sealed class BrowserSessionTests : IDisposable
{
    private static readonly Uri Page = new("https://example.com/");
    private static readonly TimeSpan MaxAge = TimeSpan.FromSeconds(1);
    private readonly DateTimeOffset _start = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private readonly Mock<IBrowserContext> _context = IBrowserContext.Mock();
    private readonly Mock<IPage> _page = IPage.Mock();
    private readonly BrowserSession _sut;

    public BrowserSessionTests()
    {
        _sut = new BrowserSession(
            _context.Object,
            _page.Object,
            ICDPSession.Mock().Object,
            ICDPSession.Mock().Object,
            _start);
    }

    public void Dispose()
    {
        _context.Object.Dispose();
        _page.Object.Dispose();
    }

    [Test]
    public async Task FreshTitle_NothingRemembered_IsNull()
    {
        // Act
        var result = _sut.FreshTitle(Page, _start, MaxAge);

        // Assert
        await Assert.That(result).IsNull();
    }

    [Test]
    public async Task FreshTitle_SameAddressWithinMaxAge_IsTheRememberedTitle()
    {
        // Arrange
        _sut.RememberTitle(Page, "Example", _start);

        // Act
        var result = _sut.FreshTitle(Page, _start.AddMilliseconds(500), MaxAge);

        // Assert
        await Assert.That(result).IsEqualTo("Example");
    }

    [Test]
    public async Task FreshTitle_OlderThanMaxAge_IsNull()
    {
        // Arrange
        _sut.RememberTitle(Page, "Example", _start);

        // Act
        var result = _sut.FreshTitle(Page, _start.AddSeconds(1), MaxAge);

        // Assert
        await Assert.That(result).IsNull();
    }

    [Test]
    public async Task FreshTitle_OtherAddress_IsNull()
    {
        // Arrange
        _sut.RememberTitle(Page, "Example", _start);

        // Act
        var result = _sut.FreshTitle(new Uri("https://example.org/"), _start, MaxAge);

        // Assert
        await Assert.That(result).IsNull();
    }

    [Test]
    public async Task AddProblem_SurrogatePairOnCutBoundary_DoesNotLeaveUnpairedHighSurrogate()
    {
        // Arrange
        var text = new string('a', 299) + "😀tail";

        // Act
        _sut.AddProblem(text);
        var problems = _sut.TakeProblems();

        // Assert
        var problem = await Assert.That(problems).HasSingleItem();
        await Assert.That(problem).IsEqualTo(new string('a', 299) + "…");
    }
}
