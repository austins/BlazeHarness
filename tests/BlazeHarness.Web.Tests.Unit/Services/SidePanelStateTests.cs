using BlazeHarness.Web.Services;

namespace BlazeHarness.Web.Tests.Unit.Services;

internal sealed class SidePanelStateTests
{
    private readonly SidePanelState _sut = new();
    private int _changes;

    public SidePanelStateTests()
    {
        _sut.Changed += (_, _) => _changes++;
    }

    [Test]
    public async Task Current_NothingAvailable_IsNull()
    {
        // Assert
        await Assert.That(_sut.Current).IsNull();
        await Assert.That(_sut.IsVisible).IsFalse();
    }

    [Test]
    public async Task Open_OnlyChangesAvailable_ShowsChanges()
    {
        // Arrange
        _sut.SetChangeCount(2);

        // Act
        _sut.Open();

        // Assert
        await Assert.That(_sut.Current).IsEqualTo(SidePanelTab.Changes);
        await Assert.That(_sut.IsVisible).IsTrue();
    }

    [Test]
    public async Task Current_SelectedTabHasNothing_FallsBackToTheOther()
    {
        // Arrange
        _sut.SetBrowser(true);
        _sut.SetChangeCount(1);
        _sut.Open(SidePanelTab.Changes);

        // Act
        _sut.SetChangeCount(0);

        // Assert
        await Assert.That(_sut.Current).IsEqualTo(SidePanelTab.Browser);
    }

    [Test]
    public async Task SetChangeCount_LastViewDisappears_ClosesSoItDoesNotReopenByItself()
    {
        // Arrange
        _sut.SetChangeCount(1);
        _sut.Open();

        // Act
        _sut.SetChangeCount(0);
        _sut.SetChangeCount(3);

        // Assert
        await Assert.That(_sut.IsOpen).IsFalse();
        await Assert.That(_sut.IsVisible).IsFalse();
    }

    [Test]
    public async Task SetChangeCount_ChangesAppear_DoesNotOpenThePanel()
    {
        // Act
        _sut.SetChangeCount(4);

        // Assert
        await Assert.That(_sut.HasChanges).IsTrue();
        await Assert.That(_sut.IsVisible).IsFalse();
    }

    [Test]
    public async Task Toggle_VisiblePanel_ClosesAndThenReopens()
    {
        // Arrange
        _sut.SetBrowser(true);
        _sut.Open();

        // Act
        _sut.Toggle();
        var closed = _sut.IsVisible;
        _sut.Toggle();

        // Assert
        await Assert.That(closed).IsFalse();
        await Assert.That(_sut.IsVisible).IsTrue();
    }

    [Test]
    public async Task Open_AlreadyOpenOnThatView_RaisesNothing()
    {
        // Arrange
        _sut.SetBrowser(true);
        _sut.Open(SidePanelTab.Browser);
        var before = _changes;

        // Act
        _sut.Open(SidePanelTab.Browser);

        // Assert
        await Assert.That(_changes).IsEqualTo(before);
    }

    [Test]
    public async Task Reset_AfterUse_ForgetsEverything()
    {
        // Arrange
        _sut.SetBrowser(true);
        _sut.SetChangeCount(2);
        _sut.Open(SidePanelTab.Changes);

        // Act
        _sut.Reset();

        // Assert
        await Assert.That((_sut.IsOpen, _sut.HasBrowser, _sut.ChangeCount, _sut.Selected))
            .IsEqualTo((false, false, 0, SidePanelTab.Browser));
    }

    [Test]
    public async Task SetChangeCount_Negative_CountsAsNone()
    {
        // Act
        _sut.SetChangeCount(-3);

        // Assert
        await Assert.That(_sut.ChangeCount).IsEqualTo(0);
    }
}
