using BlazeHarness.Core.Skills;

namespace BlazeHarness.Core.Tests.Unit.Skills;

internal sealed class SkillResolutionTests
{
    [Test]
    public async Task Of_SameNameInSeveralFolders_ProjectBeatsAppBeatsUserAgents()
    {
        // Arrange
        var user = Scan(Skill("review", SkillSource.UserAgents), Skill("only-user", SkillSource.UserAgents));
        var app = Scan(Skill("review", SkillSource.App));
        var project = Scan(Skill("review", SkillSource.Project));

        // Act
        var result = SkillResolution.Of(user, app, project);

        // Assert
        await Assert.That(result.Skills.Select(s => (s.Name, s.Source))).IsEquivalentTo(new[] { ("only-user", SkillSource.UserAgents), ("review", SkillSource.Project) }, CollectionOrdering.Matching);
        await Assert.That(result.Shadowed.Select(s => s.Source)).IsEquivalentTo(new[] { SkillSource.App, SkillSource.UserAgents }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task Of_AnyInputOrder_SortsByNameOrdinally()
    {
        // Arrange
        var scan = Scan(Skill("b", SkillSource.App), Skill("a-b", SkillSource.App), Skill("a", SkillSource.App));

        // Act
        var result = SkillResolution.Of(scan);

        // Assert
        await Assert.That(result.Skills.Select(s => s.Name)).IsEquivalentTo(["a", "a-b", "b"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task Of_Problems_AreCollectedFromEveryScan()
    {
        // Arrange
        var first = new SkillScan([], ["one: bad"]);
        var second = new SkillScan([], ["two: bad"]);

        // Act
        var result = SkillResolution.Of(first, second);

        // Assert
        await Assert.That(result.Problems).IsEquivalentTo(["one: bad", "two: bad"], CollectionOrdering.Matching);
    }

    private static SkillInfo Skill(string name, SkillSource source)
    {
        return new(name, "does " + name, "/skills/" + source + "/" + name, source);
    }

    private static SkillScan Scan(params SkillInfo[] skills)
    {
        return new(skills, []);
    }
}
