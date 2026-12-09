using BlazeHarness.Core.Diff;
using BlazeHarness.Core.Git;
using BlazeHarness.Web.Services;

namespace BlazeHarness.Web.Tests.Unit.Services;

internal sealed class ChangesReviewTests
{
    private readonly ChangesReview _sut = new();

    [Test]
    public async Task IsViewed_FileChangedSinceMarked_ReturnsFalse()
    {
        // Arrange
        _sut.SetViewed(File("a.cs", "1"), viewed: true);

        // Act
        var unchanged = _sut.IsViewed(File("a.cs", "1"));
        var changed = _sut.IsViewed(File("a.cs", "2"));

        // Assert
        await Assert.That(unchanged).IsTrue();
        await Assert.That(changed).IsFalse();
    }

    [Test]
    public async Task SetViewed_False_ClearsTheMark()
    {
        // Arrange
        var file = File("a.cs", "1");
        _sut.SetViewed(file, viewed: true);

        // Act
        _sut.SetViewed(file, viewed: false);

        // Assert
        await Assert.That(_sut.IsViewed(file)).IsFalse();
    }

    [Test]
    public async Task IsUpdated_FileNeverShown_ReturnsFalse()
    {
        // Act
        var updated = _sut.IsUpdated(File("a.cs", "1"));

        // Assert
        await Assert.That(updated).IsFalse();
    }

    [Test]
    public async Task IsUpdated_FileChangedAfterItWasShown_ReturnsTrueUntilShownAgain()
    {
        // Arrange
        _sut.Look(File("a.cs", "1"));

        // Act
        var before = _sut.IsUpdated(File("a.cs", "1"));
        var after = _sut.IsUpdated(File("a.cs", "2"));
        _sut.Look(File("a.cs", "2"));
        var seen = _sut.IsUpdated(File("a.cs", "2"));

        // Assert
        await Assert.That(before).IsFalse();
        await Assert.That(after).IsTrue();
        await Assert.That(seen).IsFalse();
    }

    [Test]
    public async Task ContextLines_WholeFile_AsksForTheWholeFile()
    {
        // Arrange
        _sut.Context += ChangesReview.ContextStep;

        // Act
        var expanded = _sut.ContextLines;
        _sut.WholeFile = true;
        var whole = _sut.ContextLines;
        _sut.ResetContext();

        // Assert
        await Assert.That(expanded).IsEqualTo(ChangesReview.DefaultContext + ChangesReview.ContextStep);
        await Assert.That(whole).IsEqualTo(GitChangesReader.WholeFileContext);
        await Assert.That(_sut.ContextLines).IsEqualTo(ChangesReview.DefaultContext);
    }

    [Test]
    public async Task Look_NewChanges_MarksTheFileViewedUntilItChanges()
    {
        // Act
        _sut.Look(File("a.cs", "1"));

        // Assert
        await Assert.That(_sut.IsViewed(File("a.cs", "1"))).IsTrue();
        await Assert.That(_sut.IsViewed(File("a.cs", "2"))).IsFalse();
        await Assert.That(_sut.IsUpdated(File("a.cs", "2"))).IsTrue();
    }

    [Test]
    public async Task SetViewed_FalseAfterLook_ClearsTheMark()
    {
        // Arrange
        var file = File("a.cs", "1");
        _sut.Look(file);

        // Act
        _sut.SetViewed(file, viewed: false);

        // Assert
        await Assert.That(_sut.IsViewed(file)).IsFalse();
    }

    [Test]
    public async Task CanShowMore_BlockAtTheStartWithShortTrailingContext_ReturnsFalse()
    {
        // Arrange
        var hunk = Hunk(firstLine: 1, leading: 0, trailing: 2);

        // Act
        var more = ChangesReview.CanShowMore(hunk, ChangesReview.DefaultContext);

        // Assert
        await Assert.That(more).IsFalse();
    }

    [Test]
    public async Task CanShowMore_FullLeadingContextMidFile_ReturnsTrue()
    {
        // Arrange
        var hunk = Hunk(firstLine: 10, leading: 3, trailing: 1);

        // Act
        var more = ChangesReview.CanShowMore(hunk, ChangesReview.DefaultContext);

        // Assert
        await Assert.That(more).IsTrue();
    }

    [Test]
    public async Task CanShowMore_FullTrailingContext_ReturnsTrue()
    {
        // Arrange
        var hunk = Hunk(firstLine: 1, leading: 0, trailing: 3);

        // Act
        var more = ChangesReview.CanShowMore(hunk, ChangesReview.DefaultContext);

        // Assert
        await Assert.That(more).IsTrue();
    }

    [Test]
    public async Task CanShowMore_TruncatedDiff_ReturnsFalse()
    {
        // Arrange
        var diff = new GitFileDiff("a.cs", IsBinary: false, IsTruncated: true, [Hunk(firstLine: 10, leading: 3, trailing: 3)]);

        // Act
        var more = ChangesReview.CanShowMore(diff, ChangesReview.DefaultContext);

        // Assert
        await Assert.That(more).IsFalse();
    }

    [Test]
    public async Task GetTrackedPaths_IncludesSelectedViewedAndLookedPaths()
    {
        // Arrange
        _sut.SelectedPath = "selected.cs";
        _sut.SetViewed(File("viewed.cs", "1"), viewed: true);
        _sut.Look(File("looked.cs", "2"));

        // Act
        var paths = _sut.GetTrackedPaths();

        // Assert
        await Assert.That(paths).IsEquivalentTo(["selected.cs", "viewed.cs", "looked.cs"]);
    }

    private static GitChangedFile File(string path, string stamp)
    {
        return new(path, GitChangeKind.Modified, false, true, 1, 1, false, stamp);
    }

    private static GitDiffHunk Hunk(int firstLine, int leading, int trailing)
    {
        List<GitDiffLine> lines = [];
        var number = firstLine;
        for (var i = 0; i < leading; i++, number++)
        {
            lines.Add(new GitDiffLine(DiffKind.Same, number, number, "same"));
        }

        lines.Add(new GitDiffLine(DiffKind.Added, null, number, "added"));
        number++;
        for (var i = 0; i < trailing; i++, number++)
        {
            lines.Add(new GitDiffLine(DiffKind.Same, number - 1, number, "same"));
        }

        return new GitDiffHunk("@@", lines);
    }
}
