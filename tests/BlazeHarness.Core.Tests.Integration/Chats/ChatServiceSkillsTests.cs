using BlazeHarness.Core.Config;
using BlazeHarness.Core.Skills;
using BlazeHarness.Tests.Shared;
using BlazeHarness.Tests.Shared.Agent;
using Microsoft.Extensions.Logging.Abstractions;
using ChatService = BlazeHarness.Core.Chats.ChatService;

#pragma warning disable IDISP001 // The service disposes the chats it opens.

namespace BlazeHarness.Core.Tests.Integration.Chats;

internal sealed class ChatServiceSkillsTests : IDisposable
{
    private readonly ChatServiceRig _rig = new("bh-svc-skills-", "ok");
    private readonly JsonFileStore<AppConfig> _config;
    private readonly SkillCatalog _skills;

    public ChatServiceSkillsTests()
    {
        WriteSkill(Path.Combine(_rig.Paths.SkillsDirectory, "report"), "report", "Write reports.");
        WriteSkill(Path.Combine(_rig.Work, ".agents", "skills", "local"), "local", "Project only.");
        _config = new JsonFileStore<AppConfig>(_rig.Paths.ConfigFile, NullLogger<JsonFileStore<AppConfig>>.Instance, TimeProvider.System, watch: false);
        _skills = new SkillCatalog(_rig.Paths, _config, Mock.Logger<SkillCatalog>(), TimeProvider.System, watch: false);
        _rig.Build(skills: _skills);
    }

    private ChatService Sut => _rig.Service;

    public void Dispose()
    {
        _rig.Dispose();
        _skills.Dispose();
        _config.Dispose();
    }

    [Test]
    public async Task SendAsync_GlobalAndProjectSkills_AreListedAndTheToolIsOffered(CancellationToken cancellationToken)
    {
        // Arrange
        var info = await Sut.CreateAsync(_rig.Work, cancellationToken);

        // Act
        await Sut.SendAsync(info.Id, "hi", TestTargets.Create("p", "m"), cancellationToken: cancellationToken);

        // Assert
        var prompt = _rig.Client.Requests[0][0].Text;
        await Assert.That(prompt).Contains("- local: Project only.");
        await Assert.That(prompt).Contains("- report: Write reports.");
        await Assert.That(_rig.Client.Options[0]!.Tools!.Select(t => t.Name)).Contains("load_skill");
    }

    [Test]
    public async Task SendAsync_SkillTurnedOffForTheChat_IsNotListed(CancellationToken cancellationToken)
    {
        // Arrange
        var info = await Sut.CreateAsync(_rig.Work, cancellationToken);
        await Sut.SetSkillAsync(info.Id, "report", enabled: false, cancellationToken: cancellationToken);

        // Act
        await Sut.SendAsync(info.Id, "hi", TestTargets.Create("p", "m"), cancellationToken: cancellationToken);

        // Assert
        await Assert.That(_rig.Client.Requests[0][0].Text).Contains("- local:");
        await Assert.That(_rig.Client.Requests[0][0].Text).DoesNotContain("- report:");
    }

    [Test]
    public async Task SendAsync_SkillOffGloballyButOnForTheChat_IsListed(CancellationToken cancellationToken)
    {
        // Arrange
        await _skills.SetDisabledAsync("report", true, cancellationToken);
        var info = await Sut.CreateAsync(_rig.Work, cancellationToken);
        await Sut.SetSkillAsync(info.Id, "report", enabled: true, cancellationToken: cancellationToken);

        // Act
        await Sut.SendAsync(info.Id, "hi", TestTargets.Create("p", "m"), cancellationToken: cancellationToken);

        // Assert
        await Assert.That(_rig.Client.Requests[0][0].Text).Contains("- report:");
    }

    [Test]
    public async Task SendAsync_AllSkillsOff_AddsNothingToThePrompt(CancellationToken cancellationToken)
    {
        // Arrange
        var info = await Sut.CreateAsync(_rig.Work, cancellationToken);
        await Sut.SetSkillAsync(info.Id, "report", enabled: false, cancellationToken: cancellationToken);
        await Sut.SetSkillAsync(info.Id, "local", enabled: false, cancellationToken: cancellationToken);

        // Act
        await Sut.SendAsync(info.Id, "hi", TestTargets.Create("p", "m"), cancellationToken: cancellationToken);

        // Assert
        await Assert.That(_rig.Client.Requests[0][0].Text).DoesNotContain("load_skill");
        await Assert.That(_rig.Client.Options[0]!.Tools!.Select(t => t.Name)).DoesNotContain("load_skill");
    }

    [Test]
    public async Task SetSkillAsync_ChoiceThenNull_SavesAndClearsIt(CancellationToken cancellationToken)
    {
        // Arrange
        var info = await Sut.CreateAsync(_rig.Work, cancellationToken);

        // Act
        await Sut.SetSkillAsync(info.Id, "report", enabled: false, cancellationToken: cancellationToken);
        var enabledAfterChoice = Sut.IsSkillEnabled(info.Id, "report");
        var savedAfterChoice = _rig.Store.Find(info.Id)!.Skills;
        await Sut.SetSkillAsync(info.Id, "report", enabled: null, cancellationToken: cancellationToken);

        // Assert
        await Assert.That(enabledAfterChoice).IsFalse();
        await Assert.That(savedAfterChoice).ContainsKey("report");
        await Assert.That(savedAfterChoice!["report"]).IsFalse();
        await Assert.That(Sut.IsSkillEnabled(info.Id, "report")).IsTrue();
        await Assert.That(_rig.Store.Find(info.Id)!.Skills).IsNull();
    }

    private static void WriteSkill(string folder, string name, string description)
    {
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, SkillInfo.FileName), $"---\nname: {name}\ndescription: {description}\n---\nBody.\n");
    }
}
