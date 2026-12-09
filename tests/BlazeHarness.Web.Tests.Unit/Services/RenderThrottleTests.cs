using BlazeHarness.Tests.Shared;
using BlazeHarness.Web.Services;
using Microsoft.Extensions.Time.Testing;

namespace BlazeHarness.Web.Tests.Unit.Services;

internal sealed class RenderThrottleTests
{
    private static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(50);

    private readonly FakeTimeProvider _time = new();
    private readonly MockLogger<RenderThrottle> _logger = Mock.Logger<RenderThrottle>();

    [Test]
    public async Task Request_ManyCallsInOneInterval_RendersOnce(CancellationToken cancellationToken)
    {
        // Arrange
        var renders = 0;
        var rendered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var sut = new RenderThrottle(
            () =>
            {
                Interlocked.Increment(ref renders);
                rendered.TrySetResult();
                return Task.CompletedTask;
            },
            Interval,
            _logger,
            _time);

        // Act
        for (var i = 0; i < 100; i++)
        {
            sut.Request();
        }

        _time.Advance(Interval);
        await rendered.Task.WaitAsync(TestTimeouts.Default, cancellationToken);
        _time.Advance(Interval * 4);

        // Assert
        await Assert.That(renders).IsEqualTo(1);
    }

    [Test]
    public async Task Request_BeforeTheIntervalPasses_DoesNotRender()
    {
        // Arrange
        var renders = 0;
        using var sut = new RenderThrottle(
            () =>
            {
                Interlocked.Increment(ref renders);
                return Task.CompletedTask;
            },
            Interval,
            _logger,
            _time);

        // Act
        sut.Request();
        _time.Advance(Interval - TimeSpan.FromMilliseconds(1));
        await Task.Yield();

        // Assert
        await Assert.That(renders).IsEqualTo(0);
    }

    [Test]
    public async Task Request_AfterARender_SchedulesAnotherRender(CancellationToken cancellationToken)
    {
        // Arrange
        var renders = 0;
        var first = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var second = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var sut = new RenderThrottle(
            () =>
            {
                (Interlocked.Increment(ref renders) == 1 ? first : second).TrySetResult();
                return Task.CompletedTask;
            },
            Interval,
            _logger,
            _time);

        // Act
        sut.Request();
        _time.Advance(Interval);
        await first.Task.WaitAsync(TestTimeouts.Default, cancellationToken);
        sut.Request();
        _time.Advance(Interval);

        // Assert
        await second.Task.WaitAsync(TestTimeouts.Default, cancellationToken);
        await Assert.That(renders).IsEqualTo(2);
    }

    [Test]
    public async Task Dispose_WhileWaiting_SkipsTheRender()
    {
        // Arrange
        var renders = 0;

        // Act
        using (var sut = new RenderThrottle(
            () =>
            {
                Interlocked.Increment(ref renders);
                return Task.CompletedTask;
            },
            Interval,
            _logger,
            _time))
        {
            sut.Request();
        }

        _time.Advance(Interval * 4);
        await Task.Yield();

        // Assert
        await Assert.That(renders).IsEqualTo(0);
    }

    [Test]
    public async Task Request_RenderThrows_LogsTheExceptionAndRendersAgainOnTheNextRequest(CancellationToken cancellationToken)
    {
        // Arrange
        var renders = 0;
        var failed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var second = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var sut = new RenderThrottle(
            () =>
            {
                if (Interlocked.Increment(ref renders) == 1)
                {
                    failed.TrySetResult();
                    throw new InvalidOperationException("secret text");
                }

                second.TrySetResult();
                return Task.CompletedTask;
            },
            Interval,
            _logger,
            _time);

        // Act
        sut.Request();
        _time.Advance(Interval);
        await failed.Task.WaitAsync(TestTimeouts.Default, cancellationToken);
        SpinWait.SpinUntil(() => _logger.Entries.Count > 0, TestTimeouts.Default);
        sut.Request();
        _time.Advance(Interval);
        await second.Task.WaitAsync(TestTimeouts.Default, cancellationToken);

        // Assert
        var entry = await Assert.That(_logger.Entries).HasSingleItem();
        await Assert.That(entry.Exception).IsTypeOf<InvalidOperationException>();
    }
}
