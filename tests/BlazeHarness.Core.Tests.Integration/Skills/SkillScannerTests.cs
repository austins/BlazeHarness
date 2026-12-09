using BlazeHarness.Core.Skills;
using BlazeHarness.Core.Tests.Integration.Tools;
using BlazeHarness.Tests.Shared;

namespace BlazeHarness.Core.Tests.Integration.Skills;

internal sealed class SkillScannerTests : IDisposable
{
    private readonly SkillFolders _folders = new();

    public void Dispose()
    {
        _folders.Dispose();
    }

    [Test]
    public async Task Scan_MissingFolder_FindsNothing()
    {
        // Arrange
        var missing = Path.Combine(_folders.Root, "nope");

        // Act
        var scan = SkillScanner.Scan(missing, SkillSource.App);

        // Assert
        await Assert.That(scan).IsEqualTo(SkillScan.Empty);
    }

    [Test]
    public async Task Scan_SkillFolders_ReadsThemInNameOrder()
    {
        // Arrange
        _folders.Add("skills", "zeta", "Last one.");
        var alpha = _folders.Add("skills", "alpha", "First one.");
        Directory.CreateDirectory(Path.Combine(_folders.Root, "skills", "not-a-skill"));

        // Act
        var scan = SkillScanner.Scan(Path.Combine(_folders.Root, "skills"), SkillSource.App);

        // Assert
        await Assert.That(scan.Skills.Select(s => s.Name)).IsEquivalentTo(["alpha", "zeta"], CollectionOrdering.Matching);
        await Assert.That(scan.Skills[0]).IsEqualTo(new SkillInfo("alpha", "First one.", alpha, SkillSource.App));
        await Assert.That(scan.Problems).IsEmpty();
    }

    [Test]
    public async Task Scan_DisableModelInvocation_MarksTheSkillAsNotModelInvocable()
    {
        // Arrange
        _folders.AddRaw("skills", "manual", "---\nname: manual\ndescription: Only by hand.\ndisable-model-invocation: true\n---\nbody");
        _folders.Add("skills", "auto", "Either way.");

        // Act
        var scan = SkillScanner.Scan(Path.Combine(_folders.Root, "skills"), SkillSource.App);

        // Assert
        await Assert.That(scan.Skills.Where(s => s.Name == "manual")).HasSingleItem();
        await Assert.That(scan.Skills.Single(s => s.Name == "manual").ModelInvocable).IsFalse();
        await Assert.That(scan.Skills.Where(s => s.Name == "auto")).HasSingleItem();
        await Assert.That(scan.Skills.Single(s => s.Name == "auto").ModelInvocable).IsTrue();
    }

    [Test]
    public async Task Scan_NameMissing_UsesTheFolderName()
    {
        // Arrange
        _folders.AddRaw("skills", "from-folder", "---\ndescription: No name field.\n---\nbody");

        // Act
        var scan = SkillScanner.Scan(Path.Combine(_folders.Root, "skills"), SkillSource.App);

        // Assert
        await Assert.That(scan.Skills).HasSingleItem();
        await Assert.That(scan.Skills.Single().Name).IsEqualTo("from-folder");
    }

    [Test]
    [Arguments("Upper")]
    [Arguments("has space")]
    [Arguments("-leading")]
    [Arguments("double--hyphen")]
    public async Task Scan_InvalidName_IsSkippedWithAProblem(string name)
    {
        // Arrange
        _folders.AddRaw("skills", "folder", $"---\nname: \"{name}\"\ndescription: Fine.\n---\nbody");

        // Act
        var scan = SkillScanner.Scan(Path.Combine(_folders.Root, "skills"), SkillSource.App);

        // Assert
        await Assert.That(scan.Skills).IsEmpty();
        await Assert.That(scan.Problems).HasSingleItem();
        await Assert.That(scan.Problems.Single()).StartsWith("folder:").And.Contains("not a valid name");
    }

    [Test]
    public async Task Scan_NameLongerThanTheLimit_IsSkipped()
    {
        // Arrange
        _folders.AddRaw("skills", "folder", $"---\nname: {new string('a', 65)}\ndescription: Fine.\n---\nbody");

        // Act
        var scan = SkillScanner.Scan(Path.Combine(_folders.Root, "skills"), SkillSource.App);

        // Assert
        await Assert.That(scan.Skills).IsEmpty();
        await Assert.That(scan.Problems).HasSingleItem();
    }

    [Test]
    public async Task Scan_NoDescription_IsSkippedWithAProblem()
    {
        // Arrange
        _folders.AddRaw("skills", "bare", "---\nname: bare\n---\nbody");

        // Act
        var scan = SkillScanner.Scan(Path.Combine(_folders.Root, "skills"), SkillSource.App);

        // Assert
        await Assert.That(scan.Skills).IsEmpty();
        await Assert.That(scan.Problems).HasSingleItem();
        await Assert.That(scan.Problems.Single()).IsEqualTo("bare: The front matter has no description.");
    }

    [Test]
    public async Task Scan_LongDescription_IsCutToTheLimit()
    {
        // Arrange
        _folders.Add("skills", "wordy", new string('w', 3000));

        // Act
        var scan = SkillScanner.Scan(Path.Combine(_folders.Root, "skills"), SkillSource.App);

        // Assert
        await Assert.That(scan.Skills).HasSingleItem();
        var description = scan.Skills.Single().Description;
        await Assert.That(description).Length().IsEqualTo(SkillScanner.MaxDescriptionLength);
        await Assert.That(description).EndsWith("…");
    }

    [Test]
    public async Task Scan_HugeFile_IsSkipped()
    {
        // Arrange
        _folders.AddRaw("skills", "huge", $"---\nname: huge\ndescription: Big.\n---\n{new string('x', (int)SkillScanner.MaxFileBytes)}");

        // Act
        var scan = SkillScanner.Scan(Path.Combine(_folders.Root, "skills"), SkillSource.App);

        // Assert
        await Assert.That(scan.Skills).IsEmpty();
        await Assert.That(scan.Problems).HasSingleItem();
        await Assert.That(scan.Problems.Single()).Contains("larger than 256 KB");
    }

    [Test]
    public async Task Scan_MoreThanTheLimit_ReadsTheFirstOnes()
    {
        // Arrange
        foreach (var i in Enumerable.Range(0, SkillScanner.MaxSkills + 5))
        {
            _folders.Add("skills", $"s{i:D4}", "Fine.");
        }

        // Act
        var scan = SkillScanner.Scan(Path.Combine(_folders.Root, "skills"), SkillSource.App);

        // Assert
        await Assert.That(scan.Skills).Count().IsEqualTo(SkillScanner.MaxSkills);
        await Assert.That(scan.Problems).HasSingleItem();
        await Assert.That(scan.Problems.Single()).Contains("only the first");
    }

    [Test]

    [SkipUnless(SymlinkSupport.Reason, nameof(SymlinkSupport.CanCreate), typeof(SymlinkSupport))]
    public async Task Scan_ProjectLinkLeavingTheFolder_IsSkipped()
    {
        // Arrange
        var outside = _folders.Add("elsewhere", "sneaky", "Outside the project.");
        var project = Path.Combine(_folders.Root, "project");
        Directory.CreateDirectory(Path.Combine(project, ".agents", "skills"));
        Directory.CreateSymbolicLink(Path.Combine(project, ".agents", "skills", "sneaky"), outside);
        _folders.Add("project/.agents/skills", "honest", "Inside the project.");

        // Act
        var scan = SkillScanner.Scan(Path.Combine(project, ".agents", "skills"), SkillSource.Project, project);

        // Assert
        await Assert.That(scan.Skills.Select(s => s.Name)).IsEquivalentTo(["honest"], CollectionOrdering.Matching);
        await Assert.That(scan.Problems).HasSingleItem();
        await Assert.That(scan.Problems.Single()).Contains("links outside");
    }

    [Test]

    [SkipUnless(SymlinkSupport.Reason, nameof(SymlinkSupport.CanCreate), typeof(SymlinkSupport))]
    public async Task Scan_LinkInsideTheProject_IsKept()
    {
        // Arrange
        var inside = _folders.Add("project/shared", "reused", "Shared inside the project.");
        var skills = Path.Combine(_folders.Root, "project", ".agents", "skills");
        Directory.CreateDirectory(skills);
        Directory.CreateSymbolicLink(Path.Combine(skills, "reused"), inside);

        // Act
        var scan = SkillScanner.Scan(skills, SkillSource.Project, Path.Combine(_folders.Root, "project"));

        // Assert
        await Assert.That(scan.Skills).HasSingleItem();
        await Assert.That(scan.Skills.Single().Name).IsEqualTo("reused");
    }

    [Test]

    [SkipUnless(SymlinkSupport.Reason, nameof(SymlinkSupport.CanCreate), typeof(SymlinkSupport))]
    public async Task Scan_LinkTargetThroughAProjectAlias_IsKept()
    {
        // Arrange
        _folders.Add("project/shared", "reused", "Shared inside the project.");
        var project = Path.Combine(_folders.Root, "project");
        var alias = Path.Combine(_folders.Root, "alias");
        Directory.CreateSymbolicLink(alias, project);
        var skills = Path.Combine(project, ".agents", "skills");
        Directory.CreateDirectory(skills);
        Directory.CreateSymbolicLink(Path.Combine(skills, "reused"), Path.Combine(alias, "shared", "reused"));

        // Act
        var scan = SkillScanner.Scan(skills, SkillSource.Project, project);

        // Assert
        await Assert.That(scan.Skills).HasSingleItem();
        await Assert.That(scan.Skills.Single().Name).IsEqualTo("reused");
        await Assert.That(scan.Problems).IsEmpty();
    }

    [Test]

    [SkipUnless(SymlinkSupport.Reason, nameof(SymlinkSupport.CanCreate), typeof(SymlinkSupport))]
    public async Task Scan_LinkTargetThroughAnEscapingProjectAlias_IsSkipped()
    {
        // Arrange
        _folders.Add("elsewhere", "sneaky", "Outside the project.");
        var project = Path.Combine(_folders.Root, "project");
        var skills = Path.Combine(project, ".agents", "skills");
        Directory.CreateDirectory(skills);
        Directory.CreateSymbolicLink(Path.Combine(project, "escape"), Path.Combine(_folders.Root, "elsewhere"));
        Directory.CreateSymbolicLink(Path.Combine(skills, "sneaky"), Path.Combine(project, "escape", "sneaky"));

        // Act
        var scan = SkillScanner.Scan(skills, SkillSource.Project, project);

        // Assert
        await Assert.That(scan.Skills).IsEmpty();
        await Assert.That(scan.Problems).HasSingleItem();
        await Assert.That(scan.Problems.Single()).IsEqualTo("sneaky: skipped because it links outside the project folder.");
    }

    [Test]

    [SkipUnless(SymlinkSupport.Reason, nameof(SymlinkSupport.CanCreate), typeof(SymlinkSupport))]
    public async Task Scan_LinkWithoutABoundary_IsFollowed()
    {
        // Arrange
        var outside = _folders.Add("elsewhere", "shared", "Linked from the user's folder.");
        var skills = Path.Combine(_folders.Root, "skills");
        Directory.CreateDirectory(skills);
        Directory.CreateSymbolicLink(Path.Combine(skills, "shared"), outside);

        // Act
        var scan = SkillScanner.Scan(skills, SkillSource.UserAgents);

        // Assert
        await Assert.That(scan.Skills).HasSingleItem();
        await Assert.That(scan.Skills.Single().Name).IsEqualTo("shared");
    }

    [Test]

    [SkipUnless(SymlinkSupport.Reason, nameof(SymlinkSupport.CanCreate), typeof(SymlinkSupport))]
    public async Task Scan_ProjectSkillsFolderIsALinkOutside_IsSkipped()
    {
        // Arrange
        _folders.Add("elsewhere", "sneaky", "Outside the project.");
        var project = Path.Combine(_folders.Root, "project");
        Directory.CreateDirectory(Path.Combine(project, ".agents"));
        Directory.CreateSymbolicLink(Path.Combine(project, ".agents", "skills"), Path.Combine(_folders.Root, "elsewhere"));

        // Act
        var scan = SkillScanner.Scan(Path.Combine(project, ".agents", "skills"), SkillSource.Project, project);

        // Assert
        await Assert.That(scan.Skills).IsEmpty();
        await Assert.That(scan.Problems).HasSingleItem();
        await Assert.That(scan.Problems.Single()).Contains("links outside");
    }

    [Test]

    [SkipUnless(SymlinkSupport.Reason, nameof(SymlinkSupport.CanCreate), typeof(SymlinkSupport))]
    public async Task Scan_ProjectAgentsFolderIsALinkOutside_IsSkipped()
    {
        // Arrange
        _folders.Add("elsewhere/skills", "sneaky", "Outside the project.");
        var project = Path.Combine(_folders.Root, "project");
        Directory.CreateDirectory(project);
        Directory.CreateSymbolicLink(Path.Combine(project, ".agents"), Path.Combine(_folders.Root, "elsewhere"));

        // Act
        var scan = SkillScanner.Scan(Path.Combine(project, ".agents", "skills"), SkillSource.Project, project);

        // Assert
        await Assert.That(scan.Skills).IsEmpty();
        await Assert.That(scan.Problems).HasSingleItem();
        await Assert.That(scan.Problems.Single()).Contains("links outside");
    }

    [Test]

    [SkipUnless("Named pipes are a Unix feature.", nameof(TempRoot.CanMakeFifo), typeof(TempRoot))]
    public async Task Scan_SkillFileIsANamedPipe_IsSkippedWithoutReadingIt(CancellationToken cancellationToken)
    {
        // Arrange
        var folder = Path.Combine(_folders.Root, "skills", "pipe");
        Directory.CreateDirectory(folder);
        using (var mkfifo = System.Diagnostics.Process.Start("/usr/bin/mkfifo", Path.Combine(folder, SkillInfo.FileName)))
        {
            await mkfifo.WaitForExitAsync(cancellationToken);
        }

        // Act
        var scan = SkillScanner.Scan(Path.Combine(_folders.Root, "skills"), SkillSource.App);

        // Assert
        await Assert.That(scan.Skills).IsEmpty();
        await Assert.That(scan.Problems).HasSingleItem();
        await Assert.That(scan.Problems.Single()).Contains("empty");
    }
}
