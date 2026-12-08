using BlazeHarness.Core.Skills;
using BlazeHarness.Core.Tests.Integration.Tools;
using BlazeHarness.Core.Tools;
using BlazeHarness.Tests.Shared;
using System.Text.Json;

namespace BlazeHarness.Core.Tests.Integration.Skills;

public sealed class LoadSkillToolTests : IDisposable
{
    private readonly SkillFolders _folders = new();
    private readonly ToolContext _context;
    private readonly string _folder;
    private readonly LoadSkillTool _sut;

    public LoadSkillToolTests()
    {
        _folder = _folders.Add("skills", "report", "Write reports.", "Step one.\nStep two.");
        Directory.CreateDirectory(Path.Combine(_folder, "templates"));
        File.WriteAllText(Path.Combine(_folder, "templates", "weekly.md"), "line1\nline2\nline3");
        File.WriteAllBytes(Path.Combine(_folder, "logo.png"), [0x89, 0x50, 0x4E, 0x47, 0, 0, 0, 1, 2, 3]);
        File.WriteAllText(Path.Combine(_folders.Root, "secret.txt"), "TOPSECRET");
        _context = new ToolContext(_folders.Root);
        _sut = new LoadSkillTool(new SkillSet([new SkillInfo("report", "Write reports.", _folder, SkillSource.App)]));
    }

    public void Dispose()
    {
        _folders.Dispose();
    }

    [Fact]
    public async Task ExecuteAsync_NameOnly_ReturnsTheFolderFilesAndInstructionsWithoutFrontMatter()
    {
        // Arrange

        // Act
        var result = await RunAsync(new { name = "report" });

        // Assert
        result.IsError.Should().BeFalse();
        result.Output.Should().Contain("Skill: report").And.Contain($"Folder: {_folder}")
            .And.Contain("- logo.png").And.Contain("- templates/weekly.md")
            .And.Contain("Step one.\nStep two.")
            .And.NotContain("description:").And.NotContain("SKILL.md");
    }

    [Fact]
    public async Task ExecuteAsync_UnknownName_ListsTheKnownOnes()
    {
        // Arrange

        // Act
        var result = await RunAsync(new { name = "nope" });

        // Assert
        result.Should().Be(ToolResult.Error("There is no skill named 'nope'. The skills are: report."));
    }

    [Fact]
    public async Task ExecuteAsync_WithPath_ReadsABundledFile()
    {
        // Arrange

        // Act
        var result = await RunAsync(new { name = "report", path = "templates/weekly.md", offset = 2 });

        // Assert
        result.Output.Should().StartWith("line2\nline3");
    }

    [Fact(Skip = SymlinkSupport.Reason, SkipUnless = nameof(SymlinkSupport.CanCreate), SkipType = typeof(SymlinkSupport))]
    public async Task ExecuteAsync_SkillFolderThroughALink_ReadsABundledFile()
    {
        // Arrange
        var alias = Path.Combine(_folders.Root, "alias");
        Directory.CreateSymbolicLink(alias, Path.Combine(_folders.Root, "skills"));
        var sut = new LoadSkillTool(new SkillSet([new SkillInfo("report", "Write reports.", Path.Combine(alias, "report"), SkillSource.App)]));

        // Act
        var result = await RunAsync(sut, new { name = "report", path = "templates/weekly.md" });

        // Assert
        result.IsError.Should().BeFalse();
        result.Output.Should().StartWith("line1\nline2\nline3");
    }

    [Theory]
    [InlineData("../../secret.txt")]
    [InlineData("../report/../../secret.txt")]
    public async Task ExecuteAsync_PathOutsideTheSkillFolder_IsAnError(string path)
    {
        // Arrange

        // Act
        var result = await RunAsync(new { name = "report", path });

        // Assert
        result.IsError.Should().BeTrue();
        result.Output.Should().NotContain("TOPSECRET");
    }

    [Fact(Skip = SymlinkSupport.Reason, SkipUnless = nameof(SymlinkSupport.CanCreate), SkipType = typeof(SymlinkSupport))]
    public async Task ExecuteAsync_PathThroughALinkOutside_IsAnError()
    {
        // Arrange
        Directory.CreateSymbolicLink(Path.Combine(_folder, "escape"), _folders.Root);

        // Act
        var result = await RunAsync(new { name = "report", path = "escape/secret.txt" });

        // Assert
        result.IsError.Should().BeTrue();
        result.Output.Should().NotContain("TOPSECRET");
    }

    [Fact(Skip = SymlinkSupport.Reason, SkipUnless = nameof(SymlinkSupport.CanCreate), SkipType = typeof(SymlinkSupport))]
    public async Task ExecuteAsync_FolderLinkLoop_IsListedOnceAndDoesNotFail()
    {
        // Arrange
        Directory.CreateSymbolicLink(Path.Combine(_folder, "templates", "again"), _folder);

        // Act
        var result = await RunAsync(new { name = "report" });

        // Assert
        result.IsError.Should().BeFalse();
        result.Output.Should().Contain("- templates/weekly.md").And.NotContain("again/");
    }

    [Fact]
    public async Task ExecuteAsync_InstructionsGrewPastTheLimit_IsAnError()
    {
        // Arrange
        await File.WriteAllTextAsync(Path.Combine(_folder, SkillInfo.FileName), new string('x', (int)SkillScanner.MaxFileBytes + 1), TestContext.Current.CancellationToken);

        // Act
        var result = await RunAsync(new { name = "report" });

        // Assert
        result.IsError.Should().BeTrue();
        result.Output.Should().Contain("larger than 256 KB");
    }

    [Fact]
    public async Task ExecuteAsync_BinaryFileOrMissingFile_IsAnError()
    {
        // Arrange

        // Act
        var binary = await RunAsync(new { name = "report", path = "logo.png" });
        var missing = await RunAsync(new { name = "report", path = "nothing.md" });

        // Assert
        binary.Output.Should().Contain("binary");
        missing.Should().Be(ToolResult.Error("The skill 'report' has no file 'nothing.md'."));
    }

    [Fact]
    public async Task ExecuteAsync_LongInstructions_ComeInPagesThatFitTheOutputLimit()
    {
        // Arrange
        var lines = Enumerable.Range(1, 2_000).Select(i => $"Line {i} of the long skill.");
        var huge = _folders.Add("skills", "huge", "Big.", string.Join('\n', lines));
        var sut = new LoadSkillTool(new SkillSet([new SkillInfo("huge", "Big.", huge, SkillSource.App)]));
        var pages = new List<string>();
        var offset = 1;

        // Act
        while (offset > 0 && pages.Count < 10)
        {
            var result = await sut.ExecuteAsync(TempRoot.Args(new { name = "huge", offset }), _context, TestContext.Current.CancellationToken);
            pages.Add(result.Output);
            var match = System.Text.RegularExpressions.Regex.Match(result.Output, @"and offset (\d+) to read the rest");
            offset = match.Success ? int.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : 0;
        }

        // Assert
        pages.Should().HaveCountGreaterThan(1).And.OnlyContain(p => p.Length <= ToolSet.MaxOutputCharacters);
        var text = string.Concat(pages);
        lines.Should().OnlyContain(line => text.Contains(line + "\n", StringComparison.Ordinal));
        pages[1].Should().StartWith("Skill: huge, instructions from line");
    }

    [Fact]
    public async Task ExecuteAsync_OneLineLongerThanAPage_IsCutWithANote()
    {
        // Arrange
        var huge = _folders.Add("skills", "huge", "Big.", new string('x', 100_000));
        var sut = new LoadSkillTool(new SkillSet([new SkillInfo("huge", "Big.", huge, SkillSource.App)]));

        // Act
        var result = await sut.ExecuteAsync(TempRoot.Args(new { name = "huge" }), _context, TestContext.Current.CancellationToken);

        // Assert
        result.Output.Should().Contain("[rest of this line cut]");
        result.Output.Length.Should().BeLessThanOrEqualTo(ToolSet.MaxOutputCharacters);
    }

    [Fact]
    public async Task ExecuteAsync_OffsetPastTheEnd_IsAnError()
    {
        // Arrange

        // Act
        var result = await RunAsync(new { name = "report", offset = 99 });

        // Assert
        result.IsError.Should().BeTrue();
    }

    [Fact]
    public async Task ExecuteAsync_HiddenSkillNobodyStarted_IsRefusedAndNotNamed()
    {
        // Arrange
        var sut = ToolWith(started: new HashSet<string>());

        // Act
        var result = await RunAsync(sut, new { name = "manual" });

        // Assert
        result.Should().Be(ToolResult.Error("There is no skill named 'manual'. The skills are: guide, report."));
    }

    [Fact]
    public async Task ExecuteAsync_HiddenSkillTheUserStarted_Loads()
    {
        // Arrange
        var sut = ToolWith(started: new HashSet<string> { "manual" });

        // Act
        var result = await RunAsync(sut, new { name = "manual" });

        // Assert
        result.IsError.Should().BeFalse();
        result.Output.Should().Contain("Skill: manual");
    }

    [Fact]
    public async Task ExecuteAsync_HiddenSkillNamedByALoadableSkill_Loads()
    {
        // Arrange
        var sut = ToolWith(started: new HashSet<string>(), guideBody: "Finish by running manual.");

        // Act
        var result = await RunAsync(sut, new { name = "manual" });

        // Assert
        result.IsError.Should().BeFalse();
    }

    [Fact]
    public async Task ExecuteAsync_HiddenSkillOnlyNamedInsideAnotherWord_IsRefused()
    {
        // Arrange
        var sut = ToolWith(started: new HashSet<string>(), guideBody: "Use manual-labor and manuals.");

        // Act
        var result = await RunAsync(sut, new { name = "manual" });

        // Assert
        result.IsError.Should().BeTrue();
    }

    [Fact]
    public async Task ExecuteAsync_HiddenSkillNamedAfterAWordThatContainsIt_Loads()
    {
        // Arrange
        var sut = ToolWith(started: new HashSet<string>(), guideBody: "Not manuals, but manual");

        // Act
        var result = await RunAsync(sut, new { name = "manual" });

        // Assert
        result.IsError.Should().BeFalse();
    }

    [Fact]
    public async Task LoadableBy_ChainOfHiddenSkills_FollowsMentionsFromReachableOnesOnly()
    {
        // Arrange
        var chained = _folders.Add("skills", "chained", "Second hidden.", "Done.");
        var manual = _folders.Add("skills", "manual", "First hidden.", "Then run chained.");
        var guide = _folders.Add("skills", "guide", "Visible.", "Nothing here.");
        var skills = new SkillSet(
        [
            new SkillInfo("guide", "Visible.", guide, SkillSource.App),
            new SkillInfo("manual", "First hidden.", manual, SkillSource.App, ModelInvocable: false),
            new SkillInfo("chained", "Second hidden.", chained, SkillSource.App, ModelInvocable: false),
        ]);

        // Act
        var unreachable = skills.LoadableBy(new HashSet<string>());
        var reachable = skills.LoadableBy(new HashSet<string> { "manual" });

        // Assert
        unreachable.Should().BeEquivalentTo("guide");
        reachable.Should().BeEquivalentTo("guide", "manual", "chained");
    }

    [Fact]
    public void Summarize_WithAndWithoutPath_ShowsTheTarget()
    {
        // Arrange
        using var plain = JsonDocument.Parse("""{"name":"report"}""");
        using var file = JsonDocument.Parse("""{"name":"report","path":"a.md"}""");

        // Act
        var summaries = new[] { _sut.Summarize(plain.RootElement), _sut.Summarize(file.RootElement) };

        // Assert
        summaries.Should().Equal("report", "report/a.md");
    }

    private LoadSkillTool ToolWith(IReadOnlySet<string> started, string guideBody = "Nothing here.")
    {
        var manual = _folders.Add("skills", "manual", "Only by hand.");
        var guide = _folders.Add("skills", "guide", "Visible.", guideBody);
        var skills = new SkillSet(
        [
            new SkillInfo("report", "Write reports.", _folder, SkillSource.App),
            new SkillInfo("guide", "Visible.", guide, SkillSource.App),
            new SkillInfo("manual", "Only by hand.", manual, SkillSource.App, ModelInvocable: false),
        ]);
        return new LoadSkillTool(skills, started);
    }

    private Task<ToolResult> RunAsync(LoadSkillTool tool, object args)
    {
        return tool.ExecuteAsync(TempRoot.Args(args), _context, TestContext.Current.CancellationToken);
    }

    private Task<ToolResult> RunAsync(object args)
    {
        return _sut.ExecuteAsync(TempRoot.Args(args), _context, TestContext.Current.CancellationToken);
    }
}
