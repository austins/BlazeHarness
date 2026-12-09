using BlazeHarness.Web.Services;

namespace BlazeHarness.Web.Tests.Unit.Services;

internal sealed class ToastServiceTests
{
    private readonly ToastService _sut = new();
    private readonly List<Toast> _shown = [];

    public ToastServiceTests()
    {
        _sut.Shown += (_, e) => _shown.Add(e.Value);
    }

    [Test]
    public async Task TrySaveAsync_ActionSucceeds_ReturnsTrueWithoutToast()
    {
        // Arrange
        var ran = false;

        // Act
        var result = await _sut.TrySaveAsync(Run, "failed");

        // Assert
        await Assert.That(result).IsTrue();
        await Assert.That(ran).IsTrue();
        await Assert.That(_shown).IsEmpty();

        Task Run()
        {
            ran = true;
            return Task.CompletedTask;
        }
    }

    [Test]
    [Arguments(typeof(IOException))]
    [Arguments(typeof(UnauthorizedAccessException))]
    [Arguments(typeof(InvalidOperationException))]
    public async Task TrySaveAsync_StorageFailure_ShowsErrorToastWithoutTheExceptionMessage(Type exceptionType)
    {
        // Arrange
        var exception = (Exception)Activator.CreateInstance(exceptionType, "secret text")!;

        // Act
        var result = await _sut.TrySaveAsync(() => throw exception, "Could not save.");

        // Assert
        await Assert.That(result).IsFalse();
        var toast = await Assert.That(_shown).HasSingleItem();
        await Assert.That(toast.Message).IsEqualTo("Could not save.");
        await Assert.That(toast.Kind).IsEqualTo(ToastKind.Error);
    }

    [Test]
    public async Task TrySaveAsync_OtherException_Propagates()
    {
        // Arrange
        Func<Task> act = () => _sut.TrySaveAsync(() => throw new ArgumentException("bug"), "failed");

        // Act / Assert
        await Assert.That(act).Throws<ArgumentException>();
        await Assert.That(_shown).IsEmpty();
    }
}
