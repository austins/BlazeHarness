using BlazeHarness.Core.Skills;

namespace BlazeHarness.Core.Tests.Unit.Skills;

internal sealed class SkillSetTests
{
    [Test]
    public async Task ToPrompt_NoSkills_IsNull()
    {
        // Arrange
        var sut = new SkillSet([]);

        // Act
        var prompt = sut.ToPrompt();

        // Assert
        await Assert.That(prompt).IsNull();
    }

    [Test]
    public async Task ToPrompt_Skills_ListsThemInNameOrderAndNamesTheTool()
    {
        // Arrange
        var sut = new SkillSet([Skill("zeta", "Last."), Skill("alpha", "First.")]);

        // Act
        var prompt = sut.ToPrompt();

        // Assert
        await Assert.That(prompt).Contains("load_skill");
        await Assert.That(prompt).Contains("/skill-name");
        await Assert.That(prompt!.IndexOf("- alpha: First.", StringComparison.Ordinal)).IsBetween(0, prompt.IndexOf("- zeta: Last.", StringComparison.Ordinal) - 1);
    }

    [Test]
    public async Task ToPrompt_SameSkillsInAnotherOrder_IsIdentical()
    {
        // Arrange
        var first = new SkillSet([Skill("a", "A."), Skill("b", "B.")]);
        var second = new SkillSet([Skill("b", "B."), Skill("a", "A.")]);

        // Act
        var same = first.ToPrompt() == second.ToPrompt();

        // Assert
        await Assert.That(same).IsTrue();
        await Assert.That(first.SameAs(second)).IsTrue();
    }

    [Test]
    public async Task ToPrompt_LongDescription_IsCutOnItsLine()
    {
        // Arrange
        var sut = new SkillSet([Skill("long", new string('x', 500))]);

        // Act
        var prompt = sut.ToPrompt();

        // Assert
        await Assert.That(prompt).Contains("- long: " + new string('x', 199) + "…");
    }

    [Test]
    public async Task ToPrompt_ManySkills_FallsBackToNamesThenNotesWhatIsLeft()
    {
        // Arrange
        var sut = new SkillSet(Enumerable.Range(0, 400).Select(i => Skill($"skill-{i:D3}", new string('d', 150))));

        // Act
        var prompt = sut.ToPrompt()!;

        // Assert
        await Assert.That(prompt.Length).IsLessThan(SkillSet.MaxListingCharacters + 1000);
        await Assert.That(prompt)
            .Contains("- skill-000: ddd")
            .And.Contains("- skill-100" + Environment.NewLine)
            .And.Contains("more skills are installed")
            .And.DoesNotContain("- skill-100:")
            .And.DoesNotContain("- skill-399");
    }

    [Test]
    public async Task ToPrompt_TooManyEvenForNames_SaysHowManyAreNotListed()
    {
        // Arrange
        var sut = new SkillSet(Enumerable.Range(0, 1000).Select(i => Skill($"a-long-skill-name-{i:D4}", "Does something useful.")));

        // Act
        var prompt = sut.ToPrompt()!;

        // Assert
        await Assert.That(prompt).Matches(@"\(\d+ more skills are installed but not listed here\.\)");
        await Assert.That(prompt.Length).IsLessThan(SkillSet.MaxListingCharacters + 1000);
    }

    [Test]
    public async Task SameAs_ChangedDescription_IsFalse()
    {
        // Arrange
        var first = new SkillSet([Skill("a", "One.")]);
        var second = new SkillSet([Skill("a", "Two.")]);

        // Act
        var same = first.SameAs(second);

        // Assert
        await Assert.That(same).IsFalse();
        await Assert.That(first.SameAs(null)).IsFalse();
    }

    [Test]
    public async Task ToPrompt_SkillThatDisablesModelInvocation_IsNotListed()
    {
        // Arrange
        var sut = new SkillSet([Skill("open", "Shown."), Hidden("secret")]);

        // Act
        var prompt = sut.ToPrompt();

        // Assert
        await Assert.That(prompt).Contains("- open: Shown.");
        await Assert.That(prompt).DoesNotContain("secret");
    }

    [Test]
    public async Task ToPrompt_OnlyHiddenSkills_StillExplainsSlashNames()
    {
        // Arrange
        var sut = new SkillSet([Hidden("secret")]);

        // Act
        var prompt = sut.ToPrompt();

        // Assert
        await Assert.That(prompt)
            .Contains("/skill-name")
            .And.Contains("No skills are listed")
            .And.DoesNotContain("secret")
            .And.DoesNotContain("Available skills");
    }

    [Test]
    [Arguments("/secret", true)]
    [Arguments("/secret do it", true)]
    [Arguments("/secret\nmore", true)]
    [Arguments("/secrets", false)]
    [Arguments("use /secret now", true)]
    [Arguments("hello, please use /secret.", true)]
    [Arguments("tab\t/secret", true)]
    [Arguments("see a/secret", false)]
    [Arguments("/secret/file", false)]
    [Arguments("/secret_x", false)]
    [Arguments("/secretÉ", false)]
    [Arguments("run `/secret` here", false)]
    [Arguments("```\n/secret\n```", false)]
    [Arguments("`` a ` /secret ``", false)]
    [Arguments("an ` unclosed /secret", true)]
    [Arguments("/nothing", false)]
    [Arguments("/", false)]
    public async Task StartedIn_Messages_FindsSkillsNamedAsAWord(string message, bool expected)
    {
        // Arrange
        var sut = new SkillSet([Hidden("secret")]);

        // Act
        var started = sut.StartedIn([message]);

        // Assert
        await Assert.That(started.Contains("secret")).IsEqualTo(expected);
    }

    [Test]
    public async Task MentionedIn_SeveralSkills_ListsEachOnceInOrder()
    {
        // Arrange
        var sut = new SkillSet([Skill("alpha", "A."), Skill("beta", "B.")]);

        // Act
        var mentioned = sut.MentionedIn("do /beta then /alpha and /beta again");

        // Assert
        await Assert.That(mentioned).IsEquivalentTo(["beta", "alpha"], CollectionOrdering.Matching);
    }

    private static SkillInfo Hidden(string name)
    {
        return new(name, "Hidden.", "/skills/" + name, SkillSource.App, ModelInvocable: false);
    }

    private static SkillInfo Skill(string name, string description)
    {
        return new(name, description, "/skills/" + name, SkillSource.App);
    }
}
