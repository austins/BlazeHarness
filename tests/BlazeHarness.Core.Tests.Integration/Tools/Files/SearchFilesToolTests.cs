using BlazeHarness.Core.Permissions;
using BlazeHarness.Core.Tools;
using BlazeHarness.Core.Tools.Files;
using BlazeHarness.Tests.Shared;

namespace BlazeHarness.Core.Tests.Integration.Tools.Files;

public sealed class SearchFilesToolTests : IDisposable
{
    private readonly TempRoot _root = new();
    private readonly SearchFilesTool _sut = new();

    public void Dispose()
    {
        _root.Dispose();
    }

    [Fact]
    public async Task ExecuteAsync_Regex_ReturnsPathLineAndTrimmedText()
    {
        // Arrange
        _root.Write("src/a.cs", "class A\n    void Run() { }\n");
        _root.Write("b.txt", "nothing\n");

        // Act
        var result = await RunAsync(new { pattern = @"void \w+\(" });

        // Assert
        result.Should().Be(ToolResult.Ok("src/a.cs:2: void Run() { }"));
    }

    [Fact]
    public async Task ExecuteAsync_IgnoreCase_MatchesRegardlessOfCase()
    {
        // Arrange
        _root.Write("a.txt", "Hello\n");

        // Act
        var strict = await RunAsync(new { pattern = "hello" });
        var loose = await RunAsync(new { pattern = "hello", ignore_case = true });

        // Assert
        strict.Output.Should().Be("[No matches.]");
        loose.Output.Should().Be("a.txt:1: Hello");
    }

    [Fact]
    public async Task ExecuteAsync_Literal_TreatsRegexCharactersAsText()
    {
        // Arrange
        _root.Write("a.txt", "a.b\naxb\n");

        // Act
        var result = await RunAsync(new { pattern = "a.b", literal = true });

        // Assert
        result.Output.Should().Be("a.txt:1: a.b");
    }

    [Fact]
    public async Task ExecuteAsync_GlobAndPath_LimitTheFilesSearched()
    {
        // Arrange
        _root.Write("src/a.cs", "needle\n");
        _root.Write("src/a.md", "needle\n");
        _root.Write("other/b.cs", "needle\n");

        // Act
        var result = await RunAsync(new { pattern = "needle", path = "src", glob = "*.cs" });

        // Assert
        result.Output.Should().Be("src/a.cs:1: needle");
    }

    [Fact]
    public async Task ExecuteAsync_PathIsAFile_SearchesJustThatFile()
    {
        // Arrange
        _root.Write("a.txt", "needle\n");
        _root.Write("b.txt", "needle\n");

        // Act
        var result = await RunAsync(new { pattern = "needle", path = "b.txt" });

        // Assert
        result.Output.Should().Be("b.txt:1: needle");
    }

    [Fact]
    public async Task ExecuteAsync_IgnoredAndBinaryFiles_AreSkipped()
    {
        // Arrange
        _root.Write(".gitignore", "build/\n");
        _root.Write("build/out.txt", "needle\n");
        _root.Write("data.bin", new byte[] { 0, (byte)'n', (byte)'e', (byte)'e', (byte)'d', (byte)'l', (byte)'e' });
        _root.Write("src/real.txt", "needle\n");

        // Act
        var result = await RunAsync(new { pattern = "needle" });

        // Assert
        result.Output.Should().Be("src/real.txt:1: needle");
    }

    [Fact(Skip = SymlinkSupport.Reason, SkipUnless = nameof(SymlinkSupport.CanCreate), SkipType = typeof(SymlinkSupport))]
    public async Task ExecuteAsync_SymlinkedFile_IsNotFollowed()
    {
        // Arrange
        using var outside = new TempFolder("bh-outside-");
        var target = Path.Combine(outside.Root, "secret.txt");
        await File.WriteAllTextAsync(target, "needle\n", TestContext.Current.CancellationToken);
        File.CreateSymbolicLink(Path.Combine(_root.Root, "link.txt"), target);

        // Act
        var result = await RunAsync(new { pattern = "needle" });

        // Assert
        result.Output.Should().Be("[No matches.]");
    }

    [Fact]
    public async Task ExecuteAsync_MoreMatchesThanTheLimit_StopsAndSaysSo()
    {
        // Arrange
        _root.Write("a.txt", string.Join('\n', Enumerable.Repeat("hit", 10)));

        // Act
        var result = await RunAsync(new { pattern = "hit", max_results = 4 });

        // Assert
        result.Output.Split('\n').Should().HaveCount(5);
        result.Output.Should().EndWith("[Showing the first 4 matches. Use a narrower path, glob or pattern to see the rest.]");
    }

    [Fact]
    public async Task ExecuteAsync_LongLine_IsCut()
    {
        // Arrange
        _root.Write("a.txt", "needle " + new string('x', 1000));

        // Act
        var result = await RunAsync(new { pattern = "needle" });

        // Assert
        result.Output.Should().EndWith("[line cut]");
    }

    [Fact]
    public async Task ExecuteAsync_ProtectedFolder_IsNotSearched()
    {
        // Arrange
        _root.Write(".ssh/id_rsa", "PRIVATE KEY\n");
        _root.Write("a.txt", "PRIVATE KEY\n");
        var context = _root.Context.WithSensitive(new SensitivePaths([Path.Combine(_root.Root, ".ssh")]));

        // Act
        var result = await _sut.ExecuteAsync(TempRoot.Args(new { pattern = "PRIVATE KEY", include_ignored = true }), context, TestContext.Current.CancellationToken);

        // Assert
        result.Output.Should().Be("a.txt:1: PRIVATE KEY");
    }

    [Fact]
    public async Task ExecuteAsync_ProtectedFile_IsNotSearchedFromItsParent()
    {
        // Arrange
        _root.Write("private.txt", "secret\n");
        _root.Write("public.txt", "secret\n");
        var context = _root.Context.WithSensitive(new SensitivePaths([Path.Combine(_root.Root, "private.txt")]));

        // Act
        var result = await _sut.ExecuteAsync(TempRoot.Args(new { pattern = "secret", include_ignored = true }), context, TestContext.Current.CancellationToken);

        // Assert
        result.Output.Should().Be("public.txt:1: secret");
    }

    [Fact]
    public async Task ExecuteAsync_LargeFile_IsSkippedWithANote()
    {
        // Arrange
        _root.Write("big.txt", new string('a', (2 * 1024 * 1024) + 10) + "\nneedle\n");
        _root.Write("small.txt", "needle\n");

        // Act
        var result = await RunAsync(new { pattern = "needle" });

        // Assert
        result.Output.Should().Be("small.txt:1: needle\n[Skipped files over 2 MiB: 1.]");
    }

    [Theory]
    [InlineData("(unclosed", "not valid")]
    [InlineData("", "empty")]
    public async Task ExecuteAsync_BadPattern_IsAnError(string pattern, string message)
    {
        // Act
        var result = await RunAsync(new { pattern });

        // Assert
        result.IsError.Should().BeTrue();
        result.Output.Should().Contain(message);
    }

    [Fact]
    public async Task ExecuteAsync_LongLineEndingMidSurrogatePair_DoesNotSplitSurrogatePair()
    {
        // Arrange
        _root.Write("a.txt", "needle " + new string('x', 492) + "🔥tail");

        // Act
        var result = await RunAsync(new { pattern = "needle" });

        // Assert
        result.Output.Should().EndWith("[line cut]");
        result.Output.EnumerateRunes().Any(r => r == System.Text.Rune.ReplacementChar).Should().BeFalse();
        result.Output.Any(char.IsSurrogate).Should().BeFalse();
    }

    [Fact]
    public async Task ExecuteAsync_CatastrophicPatternWithoutBackreferences_CompletesInLinearTime()
    {
        // Arrange
        _root.Write("a.txt", new string('a', 60) + "!");
        var sut = new SearchFilesTool(TimeSpan.FromMilliseconds(200));

        // Act
        var result = await sut.ExecuteAsync(TempRoot.Args(new { pattern = "^(a+)+$" }), _root.Context, TestContext.Current.CancellationToken);

        // Assert
        result.IsError.Should().BeFalse();
        result.Output.Should().Be("[No matches.]");
    }

    [Fact]
    public async Task ExecuteAsync_SlowPattern_ReportsATimeoutInsteadOfHanging()
    {
        // Arrange
        _root.Write("a.txt", new string('a', 60) + "!");
        var sut = new SearchFilesTool(TimeSpan.FromMilliseconds(50));

        // Act
        var result = await sut.ExecuteAsync(TempRoot.Args(new { pattern = @"^(a+)+\1?$" }), _root.Context, TestContext.Current.CancellationToken);

        // Assert
        result.IsError.Should().BeTrue();
        result.Output.Should().Contain("took too long");
    }

    [Fact]
    public async Task ExecuteAsync_PathOutside_IsAnError()
    {
        // Act
        var result = await RunAsync(new { pattern = "x", path = ".." });

        // Assert
        result.IsError.Should().BeTrue();
    }

    [Fact(Skip = "Named pipes are a Unix feature.", SkipUnless = nameof(TempRoot.CanMakeFifo), SkipType = typeof(TempRoot))]
    public async Task ExecuteAsync_NamedPipe_IsSkippedWithoutBlocking()
    {
        // Arrange
        _root.MakeFifo("pipe");
        _root.Write("a.txt", "needle\n");

        // Act
        var result = await RunAsync(new { pattern = "needle" }).Bounded();

        // Assert
        result.Output.Should().Be("a.txt:1: needle");
    }

    private Task<ToolResult> RunAsync(object args)
    {
        return _sut.ExecuteAsync(TempRoot.Args(args), _root.Context, TestContext.Current.CancellationToken);
    }
}
