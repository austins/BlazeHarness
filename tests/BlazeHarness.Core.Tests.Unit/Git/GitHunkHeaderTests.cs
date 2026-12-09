using BlazeHarness.Core.Git;

namespace BlazeHarness.Core.Tests.Unit.Git;

internal sealed class GitHunkHeaderTests
{
    [Test]
    [Arguments("@@ -1,3 +1,4 @@", 1, 3, 1, 4)]
    [Arguments("@@ -12,5 +14,6 @@ void M()", 12, 5, 14, 6)]
    [Arguments("@@ -10 +10,2 @@", 10, 1, 10, 2)]
    [Arguments("@@ -3 +2,0 @@", 3, 1, 2, 0)]
    [Arguments("@@ -2,0 +3 @@", 2, 0, 3, 1)]
    [Arguments("@@ -0,0 +1,3 @@", 0, 0, 1, 3)]
    public async Task TryParse_ValidHeader_ReadsBothRanges(string line, int oldStart, int oldCount, int newStart, int newCount)
    {
        // Act
        var ok = GitHunkHeader.TryParse(line, out var header);

        // Assert
        await Assert.That(ok).IsTrue();
        await Assert.That(header).IsEqualTo(new GitHunkHeader(oldStart, oldCount, newStart, newCount));
    }

    [Test]
    [Arguments("")]
    [Arguments("@@")]
    [Arguments("@@ -1,3 +1,4")]
    [Arguments("@@ +1,3 -1,4 @@")]
    [Arguments("@@ -a,3 +1,4 @@")]
    [Arguments("@@ -1,x +1,4 @@")]
    [Arguments("@@ -1 @@")]
    [Arguments(" -1,3 +1,4 @@")]
    public async Task TryParse_InvalidHeader_ReturnsFalse(string line)
    {
        // Act
        var ok = GitHunkHeader.TryParse(line, out _);

        // Assert
        await Assert.That(ok).IsFalse();
    }
}
