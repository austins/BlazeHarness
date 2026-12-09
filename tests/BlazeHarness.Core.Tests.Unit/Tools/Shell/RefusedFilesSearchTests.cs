using BlazeHarness.Core.Tools.Shell;

namespace BlazeHarness.Core.Tests.Unit.Tools.Shell;

internal sealed class RefusedFilesSearchTests
{
    private readonly RefusedFilesSearch _sut = new(2, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".env" }, "**/.env");

    [Test]
    public async Task With_DeeperRuleAndMoreNames_TakesTheDeeperDepthAndBothNames()
    {
        // Act
        var result = _sut.With(5, new HashSet<string>(StringComparer.Ordinal) { "id_rsa" });

        // Assert
        await Assert.That(result.Depth).IsEqualTo(5);
        await Assert.That(result.Names).IsEquivalentTo([".env", "id_rsa"]);
        await Assert.That(result.Pattern).IsEqualTo("**/.env");
    }

    [Test]
    public async Task With_ShallowerRule_KeepsTheDepth()
    {
        // Act
        var result = _sut.With(1, new HashSet<string>(StringComparer.Ordinal) { ".env" });

        // Assert
        await Assert.That(result.Depth).IsEqualTo(2);
        await Assert.That(result.Names).HasSingleItem();
    }

    [Test]
    public async Task With_AnyName_MatchesEveryName()
    {
        // Act
        var result = _sut.With(1, null);

        // Assert
        await Assert.That(result.Names).IsNull();
    }

    [Test]
    public async Task With_Names_KeepsTheComparerOfTheFirstSearch()
    {
        // Act
        var result = _sut.With(1, new HashSet<string>(StringComparer.Ordinal) { "Key.pem" });

        // Assert
        await Assert.That(result.Names!.Contains(".ENV")).IsTrue();
        await Assert.That(result.Names.Contains("key.pem")).IsTrue();
        await Assert.That(_sut.Names!).HasSingleItem();
    }
}
