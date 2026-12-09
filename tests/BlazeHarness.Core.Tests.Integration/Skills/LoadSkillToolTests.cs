using BlazeHarness.Core.Skills;
using BlazeHarness.Core.Tests.Integration.Tools;
using BlazeHarness.Core.Tools;
using BlazeHarness.Tests.Shared;
using System.Text.Json;

namespace BlazeHarness.Core.Tests.Integration.Skills;

internal sealed class LoadSkillToolTests : IDisposable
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

    [Test]
    public async Task ExecuteAsync_NameOnly_ReturnsTheFolderFilesAndInstructionsWithoutFrontMatter(CancellationToken cancellationToken)
    {
        // Act
        var result = await RunAsync(new { name = "report" }, cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsFalse();
        await Assert.That(result.Output).Contains("Skill: report").And.Contains($"Folder: {_folder}")
            .And.Contains("- logo.png").And.Contains("- templates/weekly.md")
            .And.Contains("Step one.\nStep two.")
            .And.DoesNotContain("description:").And.DoesNotContain("SKILL.md");
    }

    [Test]
    public async Task ExecuteAsync_UnknownName_ListsTheKnownOnes(CancellationToken cancellationToken)
    {
        // Act
        var result = await RunAsync(new { name = "nope" }, cancellationToken);

        // Assert
        await Assert.That(result).IsEqualTo(ToolResult.Error("There is no skill named 'nope'. The skills are: report."));
    }

    [Test]
    public async Task ExecuteAsync_WithPath_ReadsABundledFile(CancellationToken cancellationToken)
    {
        // Act
        var result = await RunAsync(new { name = "report", path = "templates/weekly.md", offset = 2 }, cancellationToken);

        // Assert
        await Assert.That(result.Output).StartsWith("line2\nline3");
    }

    [Test]
    [SkipUnless(SymlinkSupport.Reason, nameof(SymlinkSupport.CanCreate), typeof(SymlinkSupport))]
    public async Task ExecuteAsync_SkillFolderThroughALink_ReadsABundledFile(CancellationToken cancellationToken)
    {
        // Arrange
        var alias = Path.Combine(_folders.Root, "alias");
        Directory.CreateSymbolicLink(alias, Path.Combine(_folders.Root, "skills"));
        var sut = new LoadSkillTool(new SkillSet([new SkillInfo("report", "Write reports.", Path.Combine(alias, "report"), SkillSource.App)]));

        // Act
        var result = await RunAsync(sut, new { name = "report", path = "templates/weekly.md" }, cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsFalse();
        await Assert.That(result.Output).StartsWith("line1\nline2\nline3");
    }

    [Test]
    [Arguments("../../secret.txt")]
    [Arguments("../report/../../secret.txt")]
    public async Task ExecuteAsync_PathOutsideTheSkillFolder_IsAnError(string path, CancellationToken cancellationToken)
    {
        // Act
        var result = await RunAsync(new { name = "report", path }, cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(result.Output).DoesNotContain("TOPSECRET");
    }

    [Test]
    [SkipUnless(SymlinkSupport.Reason, nameof(SymlinkSupport.CanCreate), typeof(SymlinkSupport))]
    public async Task ExecuteAsync_PathThroughALinkOutside_IsAnError(CancellationToken cancellationToken)
    {
        // Arrange
        Directory.CreateSymbolicLink(Path.Combine(_folder, "escape"), _folders.Root);

        // Act
        var result = await RunAsync(new { name = "report", path = "escape/secret.txt" }, cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(result.Output).DoesNotContain("TOPSECRET");
    }

    [Test]
    [SkipUnless(SymlinkSupport.Reason, nameof(SymlinkSupport.CanCreate), typeof(SymlinkSupport))]
    public async Task ExecuteAsync_FolderLinkLoop_IsListedOnceAndDoesNotFail(CancellationToken cancellationToken)
    {
        // Arrange
        Directory.CreateSymbolicLink(Path.Combine(_folder, "templates", "again"), _folder);

        // Act
        var result = await RunAsync(new { name = "report" }, cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsFalse();
        await Assert.That(result.Output).Contains("- templates/weekly.md").And.DoesNotContain("again/");
    }

    [Test]
    public async Task ExecuteAsync_InstructionsGrewPastTheLimit_IsAnError(CancellationToken cancellationToken)
    {
        // Arrange
        await File.WriteAllTextAsync(Path.Combine(_folder, SkillInfo.FileName), new string('x', (int)SkillScanner.MaxFileBytes + 1), cancellationToken);

        // Act
        var result = await RunAsync(new { name = "report" }, cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(result.Output).Contains("larger than 256 KB");
    }

    [Test]
    public async Task ExecuteAsync_BinaryFileOrMissingFile_IsAnError(CancellationToken cancellationToken)
    {
        // Act
        var binary = await RunAsync(new { name = "report", path = "logo.png" }, cancellationToken);
        var missing = await RunAsync(new { name = "report", path = "nothing.md" }, cancellationToken);

        // Assert
        await Assert.That(binary.Output).Contains("binary");
        await Assert.That(missing).IsEqualTo(ToolResult.Error("The skill 'report' has no file 'nothing.md'."));
    }

    [Test]
    public async Task ExecuteAsync_LongInstructions_ComeInPagesThatFitTheOutputLimit(CancellationToken cancellationToken)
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
            var result = await sut.ExecuteAsync(TempRoot.Args(new { name = "huge", offset }), _context, cancellationToken);
            pages.Add(result.Output);
            var match = System.Text.RegularExpressions.Regex.Match(result.Output, @"and offset (\d+) to read the rest", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(10));
            offset = match.Success ? int.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : 0;
        }

        // Assert
        await Assert.That(pages.Count).IsGreaterThan(1);
        await Assert.That(pages).All(p => p.Length <= ToolSet.MaxOutputCharacters);
        var text = string.Concat(pages);
        await Assert.That(lines).All(line => text.Contains(line + "\n", StringComparison.Ordinal));
        await Assert.That(pages[1]).StartsWith("Skill: huge, instructions from line");
    }

    [Test]
    public async Task ExecuteAsync_OneLineLongerThanAPage_IsCutWithANote(CancellationToken cancellationToken)
    {
        // Arrange
        var huge = _folders.Add("skills", "huge", "Big.", new string('x', 100_000));
        var sut = new LoadSkillTool(new SkillSet([new SkillInfo("huge", "Big.", huge, SkillSource.App)]));

        // Act
        var result = await sut.ExecuteAsync(TempRoot.Args(new { name = "huge" }), _context, cancellationToken);

        // Assert
        await Assert.That(result.Output).Contains("[rest of this line cut]");
        await Assert.That(result.Output.Length).IsLessThanOrEqualTo(ToolSet.MaxOutputCharacters);
    }

    [Test]
    public async Task ExecuteAsync_OffsetPastTheEnd_IsAnError(CancellationToken cancellationToken)
    {
        // Act
        var result = await RunAsync(new { name = "report", offset = 99 }, cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsTrue();
    }

    [Test]
    public async Task ExecuteAsync_HiddenSkillNobodyStarted_IsRefusedAndNotNamed(CancellationToken cancellationToken)
    {
        // Arrange
        var sut = ToolWith(started: new HashSet<string>());

        // Act
        var result = await RunAsync(sut, new { name = "manual" }, cancellationToken);

        // Assert
        await Assert.That(result).IsEqualTo(ToolResult.Error("There is no skill named 'manual'. The skills are: guide, report."));
    }

    [Test]
    public async Task ExecuteAsync_HiddenSkillTheUserStarted_Loads(CancellationToken cancellationToken)
    {
        // Arrange
        var sut = ToolWith(started: new HashSet<string> { "manual" });

        // Act
        var result = await RunAsync(sut, new { name = "manual" }, cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsFalse();
        await Assert.That(result.Output).Contains("Skill: manual");
    }

    [Test]
    public async Task ExecuteAsync_HiddenSkillNamedByALoadableSkill_Loads(CancellationToken cancellationToken)
    {
        // Arrange
        var sut = ToolWith(started: new HashSet<string>(), guideBody: "Finish by running manual.");

        // Act
        var result = await RunAsync(sut, new { name = "manual" }, cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsFalse();
    }

    [Test]
    public async Task ExecuteAsync_HiddenSkillOnlyNamedInsideAnotherWord_IsRefused(CancellationToken cancellationToken)
    {
        // Arrange
        var sut = ToolWith(started: new HashSet<string>(), guideBody: "Use manual-labor and manuals.");

        // Act
        var result = await RunAsync(sut, new { name = "manual" }, cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsTrue();
    }

    [Test]
    public async Task ExecuteAsync_HiddenSkillNamedAfterAWordThatContainsIt_Loads(CancellationToken cancellationToken)
    {
        // Arrange
        var sut = ToolWith(started: new HashSet<string>(), guideBody: "Not manuals, but manual");

        // Act
        var result = await RunAsync(sut, new { name = "manual" }, cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsFalse();
    }

    [Test]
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
        await Assert.That(unreachable).IsEquivalentTo(["guide"]);
        await Assert.That(reachable).IsEquivalentTo(["guide", "manual", "chained"]);
    }

    [Test]
    public async Task Summarize_WithAndWithoutPath_ShowsTheTarget()
    {
        // Arrange
        using var plain = JsonDocument.Parse("""{"name":"report"}""");
        using var file = JsonDocument.Parse("""{"name":"report","path":"a.md"}""");

        // Act
        var summaries = new[] { _sut.Summarize(plain.RootElement), _sut.Summarize(file.RootElement) };

        // Assert
        await Assert.That(summaries).IsEquivalentTo(["report", "report/a.md"], CollectionOrdering.Matching);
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

    private Task<ToolResult> RunAsync(LoadSkillTool tool, object args, CancellationToken cancellationToken)
    {
        return tool.ExecuteAsync(TempRoot.Args(args), _context, cancellationToken);
    }

    private Task<ToolResult> RunAsync(object args, CancellationToken cancellationToken)
    {
        return _sut.ExecuteAsync(TempRoot.Args(args), _context, cancellationToken);
    }
}
