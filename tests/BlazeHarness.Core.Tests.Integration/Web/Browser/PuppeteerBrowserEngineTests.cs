using BlazeHarness.Core.Web.Browser;
using BlazeHarness.Tests.Shared;
using Microsoft.Extensions.Time.Testing;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace BlazeHarness.Core.Tests.Integration.Web.Browser;

internal sealed class PuppeteerBrowserEngineTests : IDisposable
{
    private const string Chat = "chat1";
    private const string Reason = "Couldn't download Chrome (offline?); set BLAZEHARNESS_TEST_CHROME to a Chrome program.";

    private readonly HttpListener _listener;
    private readonly TempFolder _folder = new("bh-browser-");
    private readonly CancellationTokenSource _stop = new();
    private readonly int _port;
    private int _workerHits;

    public PuppeteerBrowserEngineTests()
    {
        (_listener, _port) = LocalHttpListener.Start("127.0.0.1", "localhost");
        _ = Task.Run(ServeAsync, _stop.Token);
    }

    /// <summary>
    /// Gets a script expression that fetches an unapproved origin at once and resolves to whether the fetch got through.
    /// </summary>
    private string WorkerFetch => $"fetch('http://localhost:{_port}/worker-hit', {{ mode: 'no-cors' }}).then(() => 'loaded', () => 'blocked')";

    public void Dispose()
    {
        _stop.Cancel();
        _listener.Close();
        _stop.Dispose();
        _folder.Dispose();
    }

    [Test]
    public async Task IsInstalledAsync_NothingDownloaded_ReturnsFalse(CancellationToken cancellationToken)
    {
        // Arrange
        using var sut = Create(executablePath: null);

        // Act
        var result = await sut.IsInstalledAsync(cancellationToken);

        // Assert
        await Assert.That(result).IsFalse();
    }

    [Test]
    public async Task NavigateAsync_NotInstalled_ExplainsHowToInstall(CancellationToken cancellationToken)
    {
        // Arrange
        using var sut = Create(executablePath: null);

        // Act
        var act = async () => { await sut.NavigateAsync(Chat, Url("/"), cancellationToken); };

        // Assert
        await Assert.That(act).Throws<BrowserException>().WithMessageContaining("Install browser", StringComparison.Ordinal);
    }

    [Test]
    public async Task NavigateAsync_AppPort_Refused(CancellationToken cancellationToken)
    {
        // Arrange
        using var sut = Create(executablePath: null, appPort: _port);

        // Act
        var act = async () => { await sut.NavigateAsync(Chat, Url("/"), cancellationToken); };

        // Assert
        await Assert.That(act).Throws<BrowserException>().WithMessageContaining(AppConstants.AppName, StringComparison.Ordinal);
    }

    [Test]
    public async Task SnapshotAsync_NothingOpened_Throws(CancellationToken cancellationToken)
    {
        // Arrange
        using var sut = Create();

        // Act
        var act = async () => { await sut.SnapshotAsync(Chat, cancellationToken); };

        // Assert
        await Assert.That(act).Throws<BrowserException>().WithMessageContaining("browser_navigate", StringComparison.Ordinal);
    }

    [Test]

    [SkipUnless(Reason, nameof(TestChrome.IsAvailable), typeof(TestChrome))]
    public async Task NavigateAsync_Page_ReadsTitleStatusAndOutline(CancellationToken cancellationToken)
    {
        // Arrange
        using var sut = Create();

        // Act
        var view = await sut.NavigateAsync(Chat, Url("/"), cancellationToken).Bounded();

        // Assert
        await Assert.That(view.Title).IsEqualTo("Demo page");
        await Assert.That(view.Status).IsEqualTo(200);
        await Assert.That(view.Snapshot).Contains("heading \"Welcome\" [level=1]").And.Contains("button \"Save\"").And.Contains("link \"Docs\"");
        await Assert.That(view.Problems).IsEmpty();
    }

    [Test]

    [SkipUnless(Reason, nameof(TestChrome.IsAvailable), typeof(TestChrome))]
    public async Task NavigateAsync_Page_PublishesJpegFrame(CancellationToken cancellationToken)
    {
        // Arrange
        using var sut = Create();
        var first = new TaskCompletionSource<BrowserFrameChangedEventArgs>(TaskCreationOptions.RunContinuationsAsynchronously);
        sut.FrameChanged += (_, args) => first.TrySetResult(args);

        // Act
        await sut.NavigateAsync(Chat, Url("/"), cancellationToken).Bounded();
        var args = await first.Task.Bounded();

        // Assert
        await Assert.That(args.ChatId).IsEqualTo(Chat);
        await Assert.That(args.Frame).IsNotNull();
        byte[] jpegStart = [0xFF, 0xD8];
        await Assert.That(args.Frame.Jpeg.Span[..2].ToArray()).IsEquivalentTo(jpegStart, CollectionOrdering.Matching);
        await Assert.That(args.Frame.Url).IsEqualTo(Url("/"));
        await Assert.That(sut.LatestFrame(Chat)).IsNotNull();
    }

    [Test]

    [SkipUnless(Reason, nameof(TestChrome.IsAvailable), typeof(TestChrome))]
    public async Task Forget_PageOpen_PublishesClosedAndClearsLatestFrame(CancellationToken cancellationToken)
    {
        // Arrange
        using var sut = Create();
        var shown = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        sut.FrameChanged += (_, args) => (args.Frame is null ? closed : shown).TrySetResult();
        await sut.NavigateAsync(Chat, Url("/"), cancellationToken).Bounded();

        // Act
        await shown.Task.Bounded();
        sut.Forget(Chat);
        await closed.Task.Bounded();

        // Assert
        await Assert.That(sut.LatestFrame(Chat)).IsNull();
    }

    [Test]

    [SkipUnless(Reason, nameof(TestChrome.IsAvailable), typeof(TestChrome))]
    public async Task NavigateAsync_ScriptRendersContent_ShowsRenderedText(CancellationToken cancellationToken)
    {
        // Arrange
        using var sut = Create();

        // Act
        var view = await sut.NavigateAsync(Chat, Url("/script"), cancellationToken).Bounded();

        // Assert
        await Assert.That(view.Snapshot).Contains("Rendered by script");
    }

    [Test]

    [SkipUnless(Reason, nameof(TestChrome.IsAvailable), typeof(TestChrome))]
    public async Task NavigateAsync_PageWithErrors_ReportsThem(CancellationToken cancellationToken)
    {
        // Arrange
        using var sut = Create();

        // Act
        var view = await sut.NavigateAsync(Chat, Url("/broken"), cancellationToken).Bounded();

        // Assert
        await Assert.That(view.Problems).Contains(problem => problem.Contains("console error: boom", StringComparison.Ordinal))
            .And.Contains(problem => problem.StartsWith("404 GET", StringComparison.Ordinal));
    }

    [Test]

    [SkipUnless(Reason, nameof(TestChrome.IsAvailable), typeof(TestChrome))]
    public async Task SnapshotAsync_AfterNavigate_ReadsSamePage(CancellationToken cancellationToken)
    {
        // Arrange
        using var sut = Create();
        await sut.NavigateAsync(Chat, Url("/"), cancellationToken).Bounded();

        // Act
        var view = await sut.SnapshotAsync(Chat, cancellationToken).Bounded();

        // Assert
        await Assert.That(view.Title).IsEqualTo("Demo page");
        await Assert.That(view.Status).IsNull();
    }

    [Test]

    [SkipUnless(Reason, nameof(TestChrome.IsAvailable), typeof(TestChrome))]
    public async Task NavigateAsync_NothingListening_ExplainsWhy(CancellationToken cancellationToken)
    {
        // Arrange
        using var sut = Create();
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var closedPort = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();

        // Act
        var act = async () => { await sut.NavigateAsync(Chat, new Uri($"http://127.0.0.1:{closedPort}/"), cancellationToken).Bounded(); };

        // Assert
        await Assert.That(act).Throws<BrowserException>().WithMessageContaining("ERR_CONNECTION_REFUSED", StringComparison.Ordinal);
    }

    [Test]

    [SkipUnless(Reason, nameof(TestChrome.IsAvailable), typeof(TestChrome))]
    public async Task NavigateAsync_RedirectToOtherOrigin_Blocked(CancellationToken cancellationToken)
    {
        // Arrange
        using var sut = Create();

        // Act
        var act = async () => { await sut.NavigateAsync(Chat, Url("/redirect"), cancellationToken).Bounded(); };

        // Assert
        await Assert.That(act).Throws<BrowserException>().WithMessageContaining("may not open", StringComparison.Ordinal);
    }

    [Test]

    [SkipUnless(Reason, nameof(TestChrome.IsAvailable), typeof(TestChrome))]
    public async Task NavigateAsync_SubresourceOutsideLocalhost_Blocked(CancellationToken cancellationToken)
    {
        // Arrange
        using var sut = Create();

        // Act
        var view = await sut.NavigateAsync(Chat, Url("/external"), cancellationToken).Bounded();

        // Assert
        await Assert.That(view.Problems).Contains(problem => problem.Contains("192.0.2.1:81", StringComparison.Ordinal));
    }

    [Test]

    [SkipUnless(Reason, nameof(TestChrome.IsAvailable), typeof(TestChrome))]
    public async Task NavigateAsync_UnapprovedLocalhostSubframeAndFetch_Blocked(CancellationToken cancellationToken)
    {
        // Arrange
        using var sut = Create();

        // Act
        var view = await sut.NavigateAsync(Chat, Url("/cross-local"), cancellationToken).Bounded();

        // Assert
        await Assert.That(view.Problems).Contains(problem => problem.Contains($"localhost:{_port}", StringComparison.Ordinal));
    }

    [Test]

    [SkipUnless(Reason, nameof(TestChrome.IsAvailable), typeof(TestChrome))]
    [Arguments("/worker", "worker: blocked")]
    [Arguments("/shared-worker", "worker: unavailable")]
    [Arguments("/service-worker", "worker: blocked")]
    public async Task NavigateAsync_WorkerFetchesUnapprovedLocalhostAtStart_Blocked(string path, string expected, CancellationToken cancellationToken)
    {
        // Arrange
        using var sut = Create();

        // Act
        var view = await sut.NavigateAsync(Chat, Url(path), cancellationToken).Bounded();
        using var timeout = new CancellationTokenSource(TestTimeouts.Default);
        while (!view.Snapshot.Contains("worker:", StringComparison.Ordinal))
        {
            await Task.Delay(50, timeout.Token);
            view = await sut.SnapshotAsync(Chat, cancellationToken).Bounded();
        }

        // Assert
        await Assert.That(view.Snapshot).Contains(expected);
        await Assert.That(Volatile.Read(ref _workerHits)).IsEqualTo(0);
    }

    [Test]

    [SkipUnless(Reason, nameof(TestChrome.IsAvailable), typeof(TestChrome))]
    public async Task NavigateAsync_TwoChats_ShareNoCookies(CancellationToken cancellationToken)
    {
        // Arrange
        using var sut = Create();
        await sut.NavigateAsync("first", Url("/cookie"), cancellationToken).Bounded();

        // Act
        var second = await sut.NavigateAsync("second", Url("/whoami"), cancellationToken).Bounded();
        var first = await sut.NavigateAsync("first", Url("/whoami"), cancellationToken).Bounded();

        // Assert
        await Assert.That(second.Snapshot).Contains("cookie: none");
        await Assert.That(first.Snapshot).Contains("cookie: seen=1");
    }

    [Test]

    [SkipUnless(Reason, nameof(TestChrome.IsAvailable), typeof(TestChrome))]
    public async Task NavigateAsync_Controls_ShowRefs(CancellationToken cancellationToken)
    {
        // Arrange
        using var sut = Create();

        // Act
        var view = await sut.NavigateAsync(Chat, Url("/form"), cancellationToken).Bounded();

        // Assert
        await Assert.That(view.Snapshot).Matches("button \"Greet\" \\[ref=e\\d+\\]");
        await Assert.That(view.Snapshot).Matches("textbox \"Name\" \\[ref=e\\d+\\]");
    }

    [Test]

    [SkipUnless(Reason, nameof(TestChrome.IsAvailable), typeof(TestChrome))]
    public async Task ClickAsync_Button_RunsItsScriptAndShowsTheResult(CancellationToken cancellationToken)
    {
        // Arrange
        using var sut = Create();
        var page = await sut.NavigateAsync(Chat, Url("/form"), cancellationToken).Bounded();

        // Act
        var view = await sut.ClickAsync(Chat, RefOf(page, "button \"Greet\""), cancellationToken).Bounded();

        // Assert
        await Assert.That(view.Snapshot).Contains("Hello r");
    }

    [Test]

    [SkipUnless(Reason, nameof(TestChrome.IsAvailable), typeof(TestChrome))]
    public async Task TypeAsync_FieldAndDropDown_FillsThemForTheNextClick(CancellationToken cancellationToken)
    {
        // Arrange
        using var sut = Create();
        var page = await sut.NavigateAsync(Chat, Url("/form"), cancellationToken).Bounded();

        // Act
        await sut.TypeAsync(Chat, RefOf(page, "textbox \"Name\""), "Ada", submit: false, cancellationToken).Bounded();
        await sut.TypeAsync(Chat, RefOf(page, "combobox \"Color\""), "Green", submit: false, cancellationToken).Bounded();
        var view = await sut.ClickAsync(Chat, RefOf(page, "button \"Greet\""), cancellationToken).Bounded();

        // Assert
        await Assert.That(view.Snapshot).Contains("Hello Ada g");
    }

    [Test]

    [SkipUnless(Reason, nameof(TestChrome.IsAvailable), typeof(TestChrome))]
    public async Task TypeAsync_Button_ExplainsItDoesNotTakeText(CancellationToken cancellationToken)
    {
        // Arrange
        using var sut = Create();
        var page = await sut.NavigateAsync(Chat, Url("/form"), cancellationToken).Bounded();

        // Act
        var act = async () => { await sut.TypeAsync(Chat, RefOf(page, "button \"Greet\""), "x", submit: false, cancellationToken).Bounded(); };

        // Assert
        await Assert.That(act).Throws<BrowserException>().WithMessageContaining("browser_click", StringComparison.Ordinal);
    }

    [Test]

    [SkipUnless(Reason, nameof(TestChrome.IsAvailable), typeof(TestChrome))]
    public async Task ClickAsync_RefOfRemovedElement_AsksForFreshRefs(CancellationToken cancellationToken)
    {
        // Arrange
        using var sut = Create();
        await sut.NavigateAsync(Chat, Url("/form"), cancellationToken).Bounded();

        // Act
        var act = async () => { await sut.ClickAsync(Chat, "e99999", cancellationToken).Bounded(); };

        // Assert
        await Assert.That(act).Throws<BrowserException>().WithMessageContaining("browser_snapshot", StringComparison.Ordinal);
    }

    [Test]

    [SkipUnless(Reason, nameof(TestChrome.IsAvailable), typeof(TestChrome))]
    public async Task ClickAsync_NotARef_Throws(CancellationToken cancellationToken)
    {
        // Arrange
        using var sut = Create();

        // Act
        var act = async () => { await sut.ClickAsync(Chat, "button", cancellationToken).Bounded(); };

        // Assert
        await Assert.That(act).Throws<BrowserException>().WithMessageContaining("not an element ref", StringComparison.Ordinal);
    }

    [Test]

    [SkipUnless(Reason, nameof(TestChrome.IsAvailable), typeof(TestChrome))]
    public async Task ScreenshotAsync_Page_ReturnsPng(CancellationToken cancellationToken)
    {
        // Arrange
        using var sut = Create();
        await sut.NavigateAsync(Chat, Url("/"), cancellationToken).Bounded();

        // Act
        var png = await sut.ScreenshotAsync(Chat, fullPage: true, cancellationToken).Bounded();

        // Assert
        byte[] pngSignature = [0x89, 0x50, 0x4E, 0x47];
        await Assert.That(png.AsSpan(0, 4).ToArray()).IsEquivalentTo(pngSignature, CollectionOrdering.Matching);
    }

    [Test]

    [SkipUnless(Reason, nameof(TestChrome.IsAvailable), typeof(TestChrome))]
    public async Task DownloadAsync_FileLink_SavesTheFileAndLeavesNoTemporaryFolder(CancellationToken cancellationToken)
    {
        // Arrange
        using var sut = Create();
        var page = await sut.NavigateAsync(Chat, Url("/form"), cancellationToken).Bounded();
        var destination = Path.Combine(_folder.Root, "out", "saved.txt");

        // Act
        var download = await sut.DownloadAsync(Chat, RefOf(page, "link \"Get file\""), destination, cancellationToken).Bounded();

        // Assert
        await Assert.That(download.FileName).IsEqualTo("report.txt");
        await Assert.That(download.Bytes).IsEqualTo(5);
        await Assert.That(await File.ReadAllTextAsync(destination, cancellationToken)).IsEqualTo("hello");
        await Assert.That(Directory.GetDirectories(Path.Combine(_folder.Root, "downloads"))).IsEmpty();
    }

    [Test]

    [SkipUnless(Reason, nameof(TestChrome.IsAvailable), typeof(TestChrome))]
    public async Task DownloadAsync_ElementOffersNoFile_ExplainsNothingWasDownloaded(CancellationToken cancellationToken)
    {
        // Arrange
        using var sut = Create(time: TimeProvider.System, downloadTimeout: TimeSpan.FromSeconds(1));
        var page = await sut.NavigateAsync(Chat, Url("/form"), cancellationToken).Bounded();

        // Act
        var act = async () => { await sut.DownloadAsync(Chat, RefOf(page, "button \"Greet\""), Path.Combine(_folder.Root, "x.txt"), cancellationToken).Bounded(); };

        // Assert
        await Assert.That(act).Throws<BrowserException>().WithMessageContaining("Nothing was downloaded", StringComparison.Ordinal);
    }

    [Test]

    [SkipUnless(Reason, nameof(TestChrome.IsAvailable), typeof(TestChrome))]
    public async Task UserClickAndKey_FieldAndButton_ReachThePage(CancellationToken cancellationToken)
    {
        // Arrange
        using var sut = Create();
        await sut.NavigateAsync(Chat, Url("/click"), cancellationToken).Bounded();

        // Act
        await sut.UserClickAsync(Chat, 0.5, 0.5, cancellationToken).Bounded();
        await sut.UserKeyAsync(Chat, "A", cancellationToken).Bounded();
        await sut.UserKeyAsync(Chat, "Enter", cancellationToken).Bounded();
        var view = await sut.SnapshotAsync(Chat, cancellationToken).Bounded();

        // Assert
        await Assert.That(view.Snapshot).Contains("clicked").And.Contains("typed A").And.Contains("enter");
    }

    [Test]

    [SkipUnless(Reason, nameof(TestChrome.IsAvailable), typeof(TestChrome))]
    public async Task UserMoveAsync_OverElement_ShowsItsHoverEffect(CancellationToken cancellationToken)
    {
        // Arrange
        using var sut = Create();
        await sut.NavigateAsync(Chat, Url("/hover"), cancellationToken).Bounded();

        // Act
        await sut.UserMoveAsync(Chat, 0.5, 0.5, cancellationToken).Bounded();
        var view = await sut.SnapshotAsync(Chat, cancellationToken).Bounded();

        // Assert
        await Assert.That(view.Snapshot).Contains("hovered");
    }

    [Test]

    [SkipUnless(Reason, nameof(TestChrome.IsAvailable), typeof(TestChrome))]
    public async Task ScrollAsync_DownAndUp_MovesThePageByAScreen(CancellationToken cancellationToken)
    {
        // Arrange
        using var sut = Create();
        await sut.NavigateAsync(Chat, Url("/scroll"), cancellationToken).Bounded();

        // Act
        var down = await sut.ScrollAsync(Chat, BrowserScrollDirection.Down, cancellationToken).Bounded();
        var up = await sut.ScrollAsync(Chat, BrowserScrollDirection.Up, cancellationToken).Bounded();

        // Assert
        await Assert.That(down.Snapshot).Contains("scrolled 640");
        await Assert.That(up.Snapshot).Contains("scrolled 0");
    }

    [Test]

    [SkipUnless(Reason, nameof(TestChrome.IsAvailable), typeof(TestChrome))]
    public async Task ScrollAsync_BottomThenTop_ReachesBothEnds(CancellationToken cancellationToken)
    {
        // Arrange
        using var sut = Create();
        await sut.NavigateAsync(Chat, Url("/scroll"), cancellationToken).Bounded();

        // Act
        var bottom = await sut.ScrollAsync(Chat, BrowserScrollDirection.Bottom, cancellationToken).Bounded();
        var top = await sut.ScrollAsync(Chat, BrowserScrollDirection.Top, cancellationToken).Bounded();

        // Assert
        await Assert.That(bottom.Snapshot).Matches("scrolled [1-9]\\d{3}");
        await Assert.That(top.Snapshot).Contains("scrolled 0");
    }

    [Test]

    [SkipUnless(Reason, nameof(TestChrome.IsAvailable), typeof(TestChrome))]
    public async Task ScrollAsync_NothingOpened_Throws(CancellationToken cancellationToken)
    {
        // Arrange
        using var sut = Create();

        // Act
        var act = async () => { await sut.ScrollAsync(Chat, BrowserScrollDirection.Down, cancellationToken); };

        // Assert
        await Assert.That(act).Throws<BrowserException>().WithMessageContaining("browser_navigate", StringComparison.Ordinal);
    }

    [Test]

    [SkipUnless(Reason, nameof(TestChrome.IsAvailable), typeof(TestChrome))]
    public async Task WaitAsync_TextAppearsLater_ReturnsThePageWithIt(CancellationToken cancellationToken)
    {
        // Arrange
        using var sut = Create(time: TimeProvider.System);
        await sut.NavigateAsync(Chat, Url("/delayed"), cancellationToken).Bounded();

        // Act
        var view = await sut.WaitAsync(Chat, TimeSpan.FromSeconds(10), "Finally ready", cancellationToken).Bounded();

        // Assert
        await Assert.That(view.Snapshot).Contains("Finally ready");
    }

    [Test]

    [SkipUnless(Reason, nameof(TestChrome.IsAvailable), typeof(TestChrome))]
    public async Task WaitAsync_TextNeverAppears_ReturnsThePageAfterTheLimit(CancellationToken cancellationToken)
    {
        // Arrange
        using var sut = Create(time: TimeProvider.System);
        await sut.NavigateAsync(Chat, Url("/"), cancellationToken).Bounded();

        // Act
        var view = await sut.WaitAsync(Chat, TimeSpan.FromMilliseconds(300), "never shown", cancellationToken).Bounded();

        // Assert
        await Assert.That(view.Title).IsEqualTo("Demo page");
        await Assert.That(view.Snapshot).DoesNotContain("never shown");
    }

    [Test]

    [SkipUnless(Reason, nameof(TestChrome.IsAvailable), typeof(TestChrome))]
    public async Task WaitAsync_NoText_WaitsThenReadsThePage(CancellationToken cancellationToken)
    {
        // Arrange
        using var sut = Create(time: TimeProvider.System);
        await sut.NavigateAsync(Chat, Url("/delayed"), cancellationToken).Bounded();

        // Act
        var view = await sut.WaitAsync(Chat, TimeSpan.FromSeconds(1), null, cancellationToken).Bounded();

        // Assert
        await Assert.That(view.Snapshot).Contains("Finally ready");
    }

    [Test]

    [SkipUnless(Reason, nameof(TestChrome.IsAvailable), typeof(TestChrome))]
    public async Task WaitAsync_NothingOpened_Throws(CancellationToken cancellationToken)
    {
        // Arrange
        using var sut = Create(time: TimeProvider.System);

        // Act
        var act = async () => { await sut.WaitAsync(Chat, TimeSpan.FromMilliseconds(100), null, cancellationToken); };

        // Assert
        await Assert.That(act).Throws<BrowserException>().WithMessageContaining("browser_navigate", StringComparison.Ordinal);
    }

    private static string RefOf(BrowserPageView view, string line)
    {
        return Regex.Match(view.Snapshot, Regex.Escape(line) + @" .*?\[ref=(e\d+)\]", RegexOptions.None, TimeSpan.FromSeconds(5)).Groups[1].Value;
    }

    private static string Html(string title, string body)
    {
        return $"<!doctype html><html><head><title>{title}</title></head><body>{body}</body></html>";
    }

    private PuppeteerBrowserEngine Create(string? executablePath = "default", int? appPort = null, TimeProvider? time = null, TimeSpan? downloadTimeout = null)
    {
        return new(
            appPort,
            _folder.Root,
            Mock.Logger<PuppeteerBrowserEngine>(),
            time ?? new FakeTimeProvider(),
            executablePath: executablePath == "default" ? TestChrome.Path : executablePath,
            downloadTimeout: downloadTimeout);
    }

    private Uri Url(string path)
    {
        return new($"http://127.0.0.1:{_port}{path}");
    }

    private async Task ServeAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            HttpListenerContext context;
            try
            {
                context = await _listener.GetContextAsync();
            }
            catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException)
            {
                return;
            }

            var response = context.Response;
            var body = string.Empty;
            response.ContentType = "text/html";
            switch (context.Request.Url!.AbsolutePath)
            {
                case "/":
                    body = Html("Demo page", "<h1>Welcome</h1><button>Save</button><a href=\"/docs\">Docs</a>");
                    break;
                case "/form":
                    var formMarkup =
                        "<label for=\"n\">Name</label><input id=\"n\">" +
                        "<label for=\"c\">Color</label><select id=\"c\"><option value=\"r\">Red</option><option value=\"g\">Green</option></select>" +
                        "<button onclick=\"document.getElementById('out').textContent = 'Hello ' + document.getElementById('n').value + ' ' + document.getElementById('c').value\">Greet</button>" +
                        "<p id=\"out\">nothing yet</p><a href=\"/file\">Get file</a>";
                    body = Html("Form", formMarkup);
                    break;
                case "/click":
                    var clickMarkup =
                        "<style>body{margin:0}#target{width:1280px;height:800px;display:block}</style>" +
                        "<div id=\"log\"></div><button id=\"target\" onclick=\"log.append('clicked ')\">Target</button>" +
                        "<script>document.addEventListener('keydown', event => log.append(event.key === 'Enter' ? 'enter ' : 'typed ' + event.key + ' '));</script>";
                    body = Html("Click", clickMarkup);
                    break;
                case "/hover":
                    var hoverMarkup =
                        "<style>body{margin:0}#target{width:1280px;height:800px}</style>" +
                        "<div id=\"target\">Target</div><p id=\"out\">waiting</p>" +
                        "<script>target.addEventListener('mouseover', () => out.textContent = 'hovered');</script>";
                    body = Html("Hover", hoverMarkup);
                    break;
                case "/scroll":
                    var scrollMarkup =
                        "<style>body{margin:0}#y{position:fixed;top:0}#tall{height:5000px}</style>" +
                        "<div id=\"y\">scrolled 0</div><div id=\"tall\"></div>" +
                        "<script>addEventListener('scroll', () => y.textContent = 'scrolled ' + Math.round(scrollY));</script>";
                    body = Html("Scroll", scrollMarkup);
                    break;
                case "/delayed":
                    body = Html("Delayed", "<div id=\"out\">loading</div><script>setTimeout(() => out.textContent = 'Finally ready', 400);</script>");
                    break;
                case "/file":
                    response.ContentType = "application/octet-stream";
                    response.AppendHeader("Content-Disposition", "attachment; filename=\"report.txt\"");
                    body = "hello";
                    break;
                case "/script":
                    body = Html("Script", "<div id=\"out\"></div><script>document.getElementById('out').textContent = 'Rendered by script';</script>");
                    break;
                case "/broken":
                    body = Html("Broken", "<script>console.error('boom');</script><script src=\"/missing.js\"></script>");
                    break;
                case "/redirect":
                    response.StatusCode = 302;
                    response.RedirectLocation = $"http://localhost:{_port}/";
                    break;
                case "/external":
                    body = Html("External", "<img src=\"http://192.0.2.1:81/x.png\">");
                    break;
                case "/cross-local":
                    body = Html("Cross", $"<iframe src=\"http://localhost:{_port}/\"></iframe><script>fetch('http://localhost:{_port}/', {{ mode: 'no-cors' }}).catch(() => {{}});</script>");
                    break;
                case "/worker":
                    body = Html("Worker", "<p id=\"out\">waiting</p><script>new Worker('/worker.js').onmessage = event => out.textContent = 'worker: ' + event.data;</script>");
                    break;
                case "/worker.js":
                    response.ContentType = "text/javascript";
                    body = $"{WorkerFetch}.then(postMessage);";
                    break;
                case "/shared-worker":
                    body = Html("Shared worker", "<p id=\"out\">waiting</p><script>try { new SharedWorker('/shared-worker.js').port.onmessage = event => out.textContent = 'worker: ' + event.data; } catch { out.textContent = 'worker: unavailable'; }</script>");
                    break;
                case "/shared-worker.js":
                    response.ContentType = "text/javascript";
                    body = $"const result = {WorkerFetch}; onconnect = event => result.then(value => event.ports[0].postMessage(value));";
                    break;
                case "/service-worker":
                    body = Html("Service worker", "<p id=\"out\">waiting</p><script>if (navigator.serviceWorker) { navigator.serviceWorker.onmessage = event => out.textContent = 'worker: ' + event.data; navigator.serviceWorker.register('/service-worker.js').catch(() => out.textContent = 'worker: unavailable'); } else { out.textContent = 'worker: unavailable'; }</script>");
                    break;
                case "/service-worker.js":
                    response.ContentType = "text/javascript";
                    body = $"const result = {WorkerFetch}; addEventListener('install', event => event.waitUntil(result.then(async value => {{ for (const client of await clients.matchAll({{ includeUncontrolled: true }})) client.postMessage(value); }})));";
                    break;
                case "/worker-hit":
                    Interlocked.Increment(ref _workerHits);
                    break;
                case "/cookie":
                    response.AppendHeader("Set-Cookie", "seen=1; Path=/");
                    body = Html("Cookie", "<p>set</p>");
                    break;
                case "/whoami":
                    var cookie = context.Request.Cookies["seen"] is { } seen ? "seen=" + seen.Value : "none";
                    body = Html("Who", $"<p>cookie: {cookie}</p>");
                    break;
                default:
                    response.StatusCode = 404;
                    break;
            }

            var bytes = System.Text.Encoding.UTF8.GetBytes(body);
            response.ContentLength64 = bytes.Length;
            await response.OutputStream.WriteAsync(bytes, _stop.Token);
            response.Close();
        }
    }
}
