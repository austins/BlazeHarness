using BlazeHarness.Core.Config;
using BlazeHarness.Core.Skills;
using BlazeHarness.Tests.Shared;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace BlazeHarness.Core.Tests.Integration.Skills;

internal sealed class SkillCatalogTests : IDisposable
{
    private readonly SkillFolders _folders = new();
    private readonly FakeTimeProvider _time = new();
    private readonly AppPaths _paths;
    private readonly JsonFileStore<AppConfig> _config;
    private readonly SkillCatalog _sut;

    public SkillCatalogTests()
    {
        _paths = new AppPaths(Path.Combine(_folders.Root, "home"), Path.Combine(_folders.Root, "user"));
        _config = new JsonFileStore<AppConfig>(_paths.ConfigFile, NullLogger<JsonFileStore<AppConfig>>.Instance, TimeProvider.System, watch: false);
        _sut = new SkillCatalog(_paths, _config, Mock.Logger<SkillCatalog>(), _time, watch: false);
    }

    public void Dispose()
    {
        _sut.Dispose();
        _config.Dispose();
        _folders.Dispose();
    }

    [Test]
    public async Task Resolve_SkillsInEveryFolder_AppliesPrecedence()
    {
        // Arrange
        _folders.Add("user/.agents/skills", "review", "From the user folder.");
        _folders.Add("home/skills", "review", "From the app folder.");
        _folders.Add("user/.agents/skills", "only-user", "Just the user.");
        var project = Path.Combine(_folders.Root, "project");
        _folders.Add("project/.agents/skills", "review", "From the project.");
        _sut.Refresh();

        // Act
        var result = _sut.Resolve(project);

        // Assert
        await Assert.That(result.Skills.Select(s => (s.Name, s.Description))).IsEquivalentTo(new[] { ("only-user", "Just the user."), ("review", "From the project.") }, CollectionOrdering.Matching);
        await Assert.That(result.Shadowed).Count().IsEqualTo(2);
    }

    [Test]
#pragma warning disable IDISP016, IDISP017 // Using the catalog after disposal is the point of the test.
    public async Task Refresh_AfterDispose_DoesNothing()
    {
        // Arrange
        var sut = new SkillCatalog(_paths, _config, Mock.Logger<SkillCatalog>(), TimeProvider.System, watch: false);
        var raised = 0;
        sut.Changed += (_, _) => raised++;
        sut.Dispose();

        // Act
        sut.Refresh();

        // Assert
        await Assert.That(raised).IsEqualTo(0);
    }
#pragma warning restore IDISP016, IDISP017

    [Test]
    public async Task Resolve_NoFolder_UsesTheGlobalSkillsOnly()
    {
        // Arrange
        _folders.Add("home/skills", "global", "Everywhere.");
        _sut.Refresh();

        // Act
        var result = _sut.Resolve(null);

        // Assert
        await Assert.That(result.Skills).HasSingleItem();
        await Assert.That(result.Skills.Single().Name).IsEqualTo("global");
    }

    [Test]
    public async Task Resolve_ProjectSkillAddedLater_IsFoundAfterTheCacheExpires()
    {
        // Arrange
        var project = Path.Combine(_folders.Root, "project");
        Directory.CreateDirectory(project);
        await Assert.That(_sut.Resolve(project).Skills).IsEmpty();
        _folders.Add("project/.agents/skills", "late", "Added after the first look.");
        _time.Advance(TimeSpan.FromSeconds(6));

        // Act
        var result = _sut.Resolve(project);

        // Assert
        await Assert.That(result.Skills).HasSingleItem();
        await Assert.That(result.Skills.Single().Name).IsEqualTo("late");
    }

    [Test]
    public async Task Resolve_ProjectAskedAgainSoon_ReusesTheEarlierScan()
    {
        // Arrange
        var project = Path.Combine(_folders.Root, "project");
        Directory.CreateDirectory(project);
        _sut.Resolve(project);
        _folders.Add("project/.agents/skills", "late", "Added after the first look.");
        _time.Advance(TimeSpan.FromSeconds(1));

        // Act
        var result = _sut.Resolve(project);

        // Assert
        await Assert.That(result.Skills).IsEmpty();
    }

    [Test]
    public async Task Refresh_ProjectScanCached_IsDropped()
    {
        // Arrange
        var project = Path.Combine(_folders.Root, "project");
        Directory.CreateDirectory(project);
        _sut.Resolve(project);
        _folders.Add("project/.agents/skills", "late", "Added after the first look.");

        // Act
        _sut.Refresh();

        // Assert
        await Assert.That(_sut.Resolve(project).Skills).HasSingleItem();
    }

    [Test]
    public async Task Refresh_GlobalSkillAdded_IsFoundAndRaisesChanged()
    {
        // Arrange
        var raised = 0;
        _sut.Changed += (_, _) => raised++;
        _folders.Add("home/skills", "fresh", "New.");

        // Act
        _sut.Refresh();

        // Assert
        await Assert.That(raised).IsEqualTo(1);
        await Assert.That(_sut.Resolve(null).Skills).HasSingleItem();
    }

    [Test]
    public async Task SetDisabledAsync_Disable_RemovesTheSkillFromNewSetsAndPersists(CancellationToken cancellationToken)
    {
        // Arrange
        _folders.Add("home/skills", "noisy", "Too chatty.");
        _folders.Add("home/skills", "useful", "Handy.");
        _sut.Refresh();

        // Act
        await _sut.SetDisabledAsync("noisy", true, cancellationToken);

        // Assert
        await Assert.That(_sut.IsDisabledGlobally("noisy")).IsTrue();
        await Assert.That(_sut.For(null, null).Skills.Select(s => s.Name)).IsEquivalentTo(["useful"], CollectionOrdering.Matching);
        await Assert.That(_config.Current.DisabledSkills).IsEquivalentTo(["noisy"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task SetDisabledAsync_EnableAgain_RemovesItFromTheList(CancellationToken cancellationToken)
    {
        // Arrange
        await _sut.SetDisabledAsync("noisy", true, cancellationToken);

        // Act
        await _sut.SetDisabledAsync("noisy", false, cancellationToken);

        // Assert
        await Assert.That(_sut.IsDisabledGlobally("noisy")).IsFalse();
    }

    [Test]
    public async Task For_ChatOverrides_BeatTheGlobalChoice(CancellationToken cancellationToken)
    {
        // Arrange
        _folders.Add("home/skills", "off-globally", "Disabled for everyone.");
        _folders.Add("home/skills", "on-globally", "Enabled for everyone.");
        _sut.Refresh();
        await _sut.SetDisabledAsync("off-globally", true, cancellationToken);
        var overrides = new Dictionary<string, bool> { ["off-globally"] = true, ["on-globally"] = false };

        // Act
        var set = _sut.For(null, overrides);

        // Assert
        await Assert.That(set.Skills.Select(s => s.Name)).IsEquivalentTo(["off-globally"], CollectionOrdering.Matching);
    }

    [Test]
    [Arguments(false, null, true)]
    [Arguments(true, null, false)]
    [Arguments(true, true, true)]
    [Arguments(false, false, false)]
    public async Task IsEnabled_GlobalStateAndOverride_Combine(bool disabledEverywhere, bool? chosen, bool expected)
    {
        // Arrange
        IReadOnlyDictionary<string, bool>? overrides = chosen is { } value ? new Dictionary<string, bool> { ["a"] = value } : null;

        // Act
        var enabled = SkillCatalog.IsEnabled("a", disabledEverywhere, overrides);

        // Assert
        await Assert.That(enabled).IsEqualTo(expected);
    }
}
